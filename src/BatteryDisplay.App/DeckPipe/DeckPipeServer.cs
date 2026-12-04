using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using BatteryDisplay.App.Logging;
using BatteryDisplay.App.Polling;
using BatteryDisplay.App.Settings;

namespace BatteryDisplay.App.DeckPipe;

/// <summary>
/// The named pipe LunaticDeck reads the devices from (\\.\pipe\lunatic-battery). Any number of clients at once; only
/// the user running the app can open it. Each client gets the full list when it connects and again on every
/// <see cref="IDeviceSnapshots.DevicesChanged"/> or settings change (see <see cref="DeckSnapshot"/>). While nobody
/// connects and nothing changes, it only waits: no polling, no timers. Disposing it closes every client.
/// </summary>
public sealed class DeckPipeServer : IDisposable
{
    public const string PipeName = "lunatic-battery";

    private readonly string _pipeName;
    private readonly IDeviceSnapshots _devices;
    private readonly ISettingsStore _settings;
    private readonly Action<string> _log;
    private readonly PipeSecurity _security;
    private readonly DeckBroadcaster _broadcaster;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _accepting;
    private bool _disposed;

    public DeckPipeServer(string pipeName, IDeviceSnapshots devices, ISettingsStore settings, Action<string>? log = null)
    {
        _pipeName = pipeName;
        _devices = devices;
        _settings = settings;
        _log = log ?? AppLog.For("deck-pipe");
        using var identity = WindowsIdentity.GetCurrent();
        _security = SecurityFor(
            identity.User ?? throw new InvalidOperationException("The current Windows user has no SID."),
            identity.Owner ?? throw new InvalidOperationException("The current Windows token has no default owner."));
        _broadcaster = new DeckBroadcaster(log: _log);

        _broadcaster.Publish(DeckSnapshot.Serialize(_devices.Devices, _settings.Current));
        _devices.DevicesChanged += OnDevicesChanged;
        _settings.Changed += OnSettingsChanged;
        _accepting = Task.Run(() => AcceptLoopAsync(_stop.Token));
    }

    /// <summary>Only <paramref name="user"/> may open the pipe: single allowed rule, nothing inherited, so no other account (not even an administrator) can open it.
    /// The owner is the token's default <paramref name="owner"/> (the user, or Administrators when elevated), because a CurrentUserOnly client compares the pipe owner with its own default owner.</summary>
    public static PipeSecurity SecurityFor(SecurityIdentifier user, SecurityIdentifier owner)
    {
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(owner);
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    // Both events arrive on the thread that raised them (the UI thread in the app); publishing only queues.
    private void OnDevicesChanged(object? sender, IReadOnlyList<DeviceSnapshot> devices) => Publish(devices, _settings.Current);

    private void OnSettingsChanged(object? sender, AppSettings settings) => Publish(_devices.Devices, settings);

    private void Publish(IReadOnlyList<DeviceSnapshot> devices, AppSettings settings)
    {
        try
        {
            _broadcaster.Publish(DeckSnapshot.Serialize(devices, settings));
        }
        catch (Exception ex)
        {
            _log($"Could not build the snapshot: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // One instance waits for the next client while the connected ones are served on their own. The first one must
    // create the name: if another process made it first (pipe squatting), clients would reach that process instead.
    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        var first = true;
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                var options = first ? PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance : PipeOptions.Asynchronous;
                pipe = NamedPipeServerStreamAcl.Create(_pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, options, 0, 0, _security);
            }
            catch (UnauthorizedAccessException ex) when (first)
            {
                _log($"The pipe {_pipeName} already exists and belongs to another process; not serving it, the deck will not see the devices: {ex.Message}");
                return;
            }
            catch (Exception ex)
            {
                _log($"Could not open the pipe {_pipeName}; the deck will not see the devices: {ex.GetType().Name}: {ex.Message}");
                return;
            }
            first = false;

            try
            {
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                return;
            }
            catch (Exception ex)
            {
                // A client that connected and left before the wait ended; the next instance takes over.
                await pipe.DisposeAsync().ConfigureAwait(false);
                _log($"A connection failed: {ex.GetType().Name}: {ex.Message}");
                continue;
            }

            _ = _broadcaster.ServeAsync(pipe);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _devices.DevicesChanged -= OnDevicesChanged;
        _settings.Changed -= OnSettingsChanged;
        _stop.Cancel();
        _broadcaster.Dispose();
        try
        {
            // The loop only awaits cancellable waits, so it ends at once; never hold up the app's exit for long.
            _accepting.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
    }
}
