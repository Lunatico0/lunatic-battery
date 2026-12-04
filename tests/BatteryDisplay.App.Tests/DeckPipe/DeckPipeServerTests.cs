using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using BatteryDisplay.App.DeckPipe;
using BatteryDisplay.App.Settings;
using BatteryDisplay.App.Tests.Settings;
using BatteryDisplay.App.Tests.Ui;
using BatteryDisplay.Core;

namespace BatteryDisplay.App.Tests.DeckPipe;

/// <summary>Real named pipes, each test on its own name: never the production pipe, which the running tray may own.</summary>
public class DeckPipeServerTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private readonly string _name = $"lunatic-battery-test-{Guid.NewGuid():N}";
    private readonly FakeSettingsStore _settings = new();
    private readonly FakeDeviceSnapshots _devices = new(Snapshots.Device("mouse", 82));

    private sealed class Client : IDisposable
    {
        private readonly NamedPipeClientStream _pipe;
        private readonly StreamReader _reader;

        private Client(NamedPipeClientStream pipe)
        {
            _pipe = pipe;
            _reader = new StreamReader(pipe, new UTF8Encoding(false));
        }

        public NamedPipeClientStream Pipe => _pipe;

        public static async Task<Client> ConnectAsync(string name)
        {
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(5000);
            return new Client(pipe);
        }

        public async Task<JsonElement> NextAsync()
        {
            var line = await _reader.ReadLineAsync().WaitAsync(Wait);
            Assert.NotNull(line);
            return JsonDocument.Parse(line).RootElement.Clone();
        }

        public async Task<string?> NextLineAsync() => await _reader.ReadLineAsync().WaitAsync(Wait);

        public async Task SendAsync(string text)
        {
            await _pipe.WriteAsync(Encoding.UTF8.GetBytes(text));
            await _pipe.FlushAsync();
        }

        public void Dispose()
        {
            _reader.Dispose();
            _pipe.Dispose();
        }
    }

    private DeckPipeServer Server() => new(_name, _devices, _settings);

    private static int? PercentOf(JsonElement snapshot, string id) =>
        snapshot.GetProperty("devices").EnumerateArray().First(d => d.GetProperty("id").GetString() == id).GetProperty("percent").GetInt32();

    [Fact]
    public async Task TwoClients_GetTheSnapshotOnConnect_AndEveryChange_AndOneDroppingDoesNotCutTheOther()
    {
        using var server = Server();
        using var a = await Client.ConnectAsync(_name);
        var b = await Client.ConnectAsync(_name);

        var first = await a.NextAsync();
        Assert.Equal("snapshot", first.GetProperty("type").GetString());
        Assert.Equal(1, first.GetProperty("version").GetInt32());
        Assert.Equal(82, PercentOf(first, "mouse"));
        Assert.Equal(82, PercentOf(await b.NextAsync(), "mouse"));

        await a.SendAsync("""{"type":"hello","client":"LunaticDeck","version":1}""" + "\ngarbage\n");
        _devices.Publish(Snapshots.Device("mouse", 70));
        Assert.Equal(70, PercentOf(await a.NextAsync(), "mouse"));
        Assert.Equal(70, PercentOf(await b.NextAsync(), "mouse"));

        b.Dispose();
        _devices.Publish(Snapshots.Device("mouse", 60));
        Assert.Equal(60, PercentOf(await a.NextAsync(), "mouse"));
        _devices.Publish(Snapshots.Device("mouse", 50));
        Assert.Equal(50, PercentOf(await a.NextAsync(), "mouse"));
    }

    [Fact]
    public async Task ASettingsChange_ResendsTheList()
    {
        using var server = Server();
        using var client = await Client.ConnectAsync(_name);
        await client.NextAsync();

        _settings.Save((AppSettings.Default with { TrayIconMode = TrayIconMode.Lowest })
            .WithDevice("mouse", DeviceSettings.Default with { Hidden = true, LowBatteryThreshold = 90 }));

        var snapshot = await client.NextAsync();
        Assert.Equal("Lowest", snapshot.GetProperty("trayMode").GetString());
        var mouse = snapshot.GetProperty("devices")[0];
        Assert.True(mouse.GetProperty("hidden").GetBoolean());
        Assert.Equal("Low", mouse.GetProperty("level").GetString());
    }

    [Fact]
    public async Task ALateClient_GetsTheCurrentList()
    {
        using var server = Server();
        _devices.Publish(Snapshots.Device("mouse", 33), Snapshots.Device("pad", 90, kind: DeviceKind.Gamepad));

        using var client = await Client.ConnectAsync(_name);

        var snapshot = await client.NextAsync();
        Assert.Equal(33, PercentOf(snapshot, "mouse"));
        Assert.Equal(90, PercentOf(snapshot, "pad"));
    }

    [Fact]
    public async Task Dispose_ClosesConnectedClients_AndUnsubscribes()
    {
        var server = Server();
        using var client = await Client.ConnectAsync(_name);
        await client.NextAsync();

        server.Dispose();

        Assert.Null(await client.NextLineAsync());
        Assert.Equal(0, _devices.Subscribers);
        Assert.Equal(0, _settings.Subscribers);
    }

    [Fact]
    public async Task ThePipeAllowsOnlyTheCurrentUser()
    {
        using var server = Server();
        using var client = await Client.ConnectAsync(_name);

        var security = client.Pipe.GetAccessControl();

        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!;
        // The owner is the token's default owner: the user, or Administrators when elevated (as on CI).
        Assert.Equal(identity.Owner, security.GetOwner(typeof(SecurityIdentifier)));
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToArray();
        var rule = Assert.Single(rules);
        Assert.Equal(user, rule.IdentityReference);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
        Assert.True(security.AreAccessRulesProtected);
    }

    // Another process that creates the name first (pipe squatting) keeps it alone: the server never adds its
    // instances next to it, says so in the log, and the app goes on without the pipe.
    [Fact]
    public async Task ANameTakenFirstByAnotherServer_IsNotShared_ItLogs_AndTheAppGoesOn()
    {
        await using var squatter = new NamedPipeServerStream(_name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var log = Channel.CreateUnbounded<string>();

        using var server = new DeckPipeServer(_name, _devices, _settings, line => log.Writer.TryWrite(line));

        var line = await log.Reader.ReadAsync().AsTask().WaitAsync(Wait);
        Assert.Contains(_name, line);
        Assert.Contains("already exists", line);
        _devices.Publish(Snapshots.Device("mouse", 40));

        // Only the squatter's one instance is there: the first client takes it and a second finds nothing.
        using var first = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await first.ConnectAsync(5000);
        using var second = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Assert.ThrowsAsync<TimeoutException>(() => second.ConnectAsync(300));
    }

    [Fact]
    public void SecurityFor_GrantsOnlyThatUser()
    {
        var user = WindowsIdentity.GetCurrent().User!;

        var owner = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        var security = DeckPipeServer.SecurityFor(user, owner);

        // An elevated token's default owner is Administrators, and a CurrentUserOnly client checks the pipe
        // owner against that default owner, not against the user.
        Assert.Equal(owner, security.GetOwner(typeof(SecurityIdentifier)));
        var rule = Assert.Single(security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>());
        Assert.Equal(user, rule.IdentityReference);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
        Assert.Equal(PipeAccessRights.FullControl, rule.PipeAccessRights);
        Assert.True(security.AreAccessRulesProtected);
    }

    private sealed class LineWriter : TextWriter
    {
        public Channel<string> Lines { get; } = Channel.CreateUnbounded<string>();
        public override Encoding Encoding => Encoding.UTF8;
        public override void WriteLine(string? value) => Lines.Writer.TryWrite(value ?? "");
        public override void Write(char value) => throw new NotSupportedException("the dump writes whole lines");
    }

    [Fact]
    public async Task Dump_PrintsEveryLine_UntilCanceled()
    {
        using var server = Server();
        var output = new LineWriter();
        using var cancel = new CancellationTokenSource();

        var dump = DeckPipeDump.RunAsync(_name, output, TimeSpan.FromSeconds(5), cancel.Token);
        var first = await output.Lines.Reader.ReadAsync().AsTask().WaitAsync(Wait);
        _devices.Publish(Snapshots.Device("mouse", 12));
        var second = await output.Lines.Reader.ReadAsync().AsTask().WaitAsync(Wait);
        cancel.Cancel();
        await dump.WaitAsync(Wait);

        Assert.Equal(82, PercentOf(JsonDocument.Parse(first).RootElement, "mouse"));
        Assert.Equal(12, PercentOf(JsonDocument.Parse(second).RootElement, "mouse"));
    }

    [Fact]
    public async Task Dump_EndsWhenTheServerCloses()
    {
        var server = Server();
        var output = new LineWriter();

        var dump = DeckPipeDump.RunAsync(_name, output, TimeSpan.FromSeconds(5), CancellationToken.None);
        await output.Lines.Reader.ReadAsync().AsTask().WaitAsync(Wait);
        server.Dispose();

        await dump.WaitAsync(Wait);
    }

    [Fact]
    public async Task Dump_WithNoServer_FailsAfterTheConnectTimeout()
    {
        await Assert.ThrowsAsync<TimeoutException>(() =>
            DeckPipeDump.RunAsync(_name, new LineWriter(), TimeSpan.FromMilliseconds(200), CancellationToken.None).WaitAsync(Wait));
    }
}
