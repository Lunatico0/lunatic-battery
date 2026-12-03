using System.Threading.Channels;
using BatteryDisplay.App.Logging;

namespace BatteryDisplay.App.DeckPipe;

/// <summary>
/// Sends the latest message to every connected client without ever blocking the publisher. Each client has a queue
/// of one that keeps only the newest message (every message is the full list, so an older one is worth nothing once a
/// newer one exists): a slow client skips stale lists instead of piling them up, and nobody waits on it. A write that
/// fails, or that does not finish within the write timeout, closes that client only. What a client sends is read and
/// dropped, which is also how a client that hangs up is noticed. No timers or loops run while nothing changes.
/// </summary>
public sealed class DeckBroadcaster : IDisposable
{
    public static readonly TimeSpan DefaultWriteTimeout = TimeSpan.FromSeconds(10);

    private sealed class Client(Stream stream)
    {
        public Stream Stream { get; } = stream;

        public Channel<string> Pending { get; } = Channel.CreateBounded<string>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    }

    private readonly Lock _gate = new();
    private readonly List<Client> _clients = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly TimeSpan _writeTimeout;
    private readonly Action<string> _log;
    private string? _latest;
    private bool _disposed;

    public DeckBroadcaster(TimeSpan? writeTimeout = null, Action<string>? log = null)
    {
        _writeTimeout = writeTimeout ?? DefaultWriteTimeout;
        _log = log ?? AppLog.For("deck-pipe");
    }

    public int ClientCount
    {
        get
        {
            lock (_gate)
                return _clients.Count;
        }
    }

    /// <summary>Queues <paramref name="message"/> for every client and keeps it for the next ones. A repeat of the last message is skipped.</summary>
    public void Publish(string message)
    {
        lock (_gate)
        {
            if (_disposed || message == _latest)
                return;
            _latest = message;
            foreach (var client in _clients)
                client.Pending.Writer.TryWrite(message);
        }
    }

    /// <summary>
    /// Serves one connected client: the latest message first, then every new one, until the client hangs up, a write
    /// fails or times out, or the broadcaster is disposed. Never throws; always disposes <paramref name="stream"/>.
    /// </summary>
    public async Task ServeAsync(Stream stream)
    {
        var client = new Client(stream);
        CancellationTokenSource session;
        lock (_gate)
        {
            if (_disposed)
            {
                stream.Dispose();
                return;
            }
            session = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            _clients.Add(client);
            if (_latest is not null)
                client.Pending.Writer.TryWrite(_latest);
        }

        var writing = WriteLoopAsync(client, session.Token);
        var reading = DrainAsync(stream, session.Token);
        try
        {
            await Task.WhenAny(writing, reading).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
                _clients.Remove(client);
            session.Cancel();
            await stream.DisposeAsync().ConfigureAwait(false);
            await Task.WhenAll(writing, reading).ConfigureAwait(false);
            session.Dispose();
        }
    }

    private async Task WriteLoopAsync(Client client, CancellationToken ct)
    {
        try
        {
            await foreach (var message in client.Pending.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                var bytes = DeckFraming.Encode(message);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (_writeTimeout != Timeout.InfiniteTimeSpan)
                    timeout.CancelAfter(_writeTimeout);
                try
                {
                    await client.Stream.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
                    await client.Stream.FlushAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    _log("A client did not take a message in time; closing it");
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
                _log($"A client write failed, closing it: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Everything a client sends (its hello, or anything unknown) is ignored; the read only ends when it hangs up.
    private static async Task DrainAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[256];
        try
        {
            while (await stream.ReadAsync(buffer, ct).ConfigureAwait(false) > 0)
            {
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }
        _stop.Cancel();
    }
}
