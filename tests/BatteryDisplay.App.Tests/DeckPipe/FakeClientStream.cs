using System.Text;
using System.Threading.Channels;

namespace BatteryDisplay.App.Tests.DeckPipe;

/// <summary>
/// One connected client as the broadcaster sees it. Reads wait until the test sends bytes or disconnects; every
/// complete line written is queued in <see cref="Lines"/>. A write can be made to fail or to hang until canceled.
/// </summary>
internal sealed class FakeClientStream : Stream
{
    private readonly Channel<byte[]?> _incoming = Channel.CreateUnbounded<byte[]?>();
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    private readonly StringBuilder _partial = new();
    private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool FailWrites { get; set; }
    public bool HangWrites { get; set; }
    /// <summary>While set and not completed, every write waits for it.</summary>
    public TaskCompletionSource? Gate { get; set; }
    public int WritesStarted => _writesStarted;
    private int _writesStarted;
    public Task Disposed => _disposed.Task;

    public void Send(string text) => _incoming.Writer.TryWrite(Encoding.UTF8.GetBytes(text));

    public void Disconnect() => _incoming.Writer.TryWrite(null);

    public async Task<string> NextLineAsync() => await _lines.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

    public bool TryNextLine(out string line) => _lines.Reader.TryRead(out line!);

    private ReadOnlyMemory<byte> _leftover;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (_leftover.IsEmpty)
        {
            var chunk = await _incoming.Reader.ReadAsync(ct);
            if (chunk is null)
                return 0;
            _leftover = chunk;
        }
        var count = Math.Min(buffer.Length, _leftover.Length);
        _leftover[..count].CopyTo(buffer);
        _leftover = _leftover[count..];
        return count;
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _writesStarted);
        if (HangWrites)
            await Task.Delay(Timeout.Infinite, ct);
        if (Gate is { } gate)
            await gate.Task.WaitAsync(ct);
        if (FailWrites)
            throw new IOException("Pipe is broken.");
        _partial.Append(Encoding.UTF8.GetString(buffer.Span));
        var text = _partial.ToString();
        int end;
        while ((end = text.IndexOf('\n')) >= 0)
        {
            _lines.Writer.TryWrite(text[..end]);
            text = text[(end + 1)..];
        }
        _partial.Clear().Append(text);
    }

    public override Task FlushAsync(CancellationToken ct) => Task.CompletedTask;

    protected override void Dispose(bool disposing)
    {
        _incoming.Writer.TryWrite(null);
        _disposed.TrySetResult();
        base.Dispose(disposing);
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
