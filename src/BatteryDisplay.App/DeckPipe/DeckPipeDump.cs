using System.IO.Pipes;
using System.Text;

namespace BatteryDisplay.App.DeckPipe;

/// <summary><c>--dump-pipe</c>: connects to the pipe like the deck would and prints every line it receives.</summary>
public static class DeckPipeDump
{
    public const string Argument = "--dump-pipe";

    public const string Hello = """{"type":"hello","client":"BatteryDisplay.App --dump-pipe","version":1}""";

    /// <summary>
    /// Prints each received line to <paramref name="output"/> until the server closes the pipe or <paramref name="ct"/>
    /// is canceled (both end normally). Throws <see cref="TimeoutException"/> when no server answers in
    /// <paramref name="connectTimeout"/>. CurrentUserOnly refuses a pipe owned by another account.
    /// </summary>
    public static async Task RunAsync(string pipeName, TextWriter output, TimeSpan connectTimeout, CancellationToken ct)
    {
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(connectTimeout, ct).ConfigureAwait(false);
        using var reader = new StreamReader(pipe, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        try
        {
            await pipe.WriteAsync(DeckFraming.Encode(Hello), ct).ConfigureAwait(false);
            while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                output.WriteLine(line);
                output.Flush();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (IOException)
        {
            // The server went away mid-read: same as a clean close.
        }
    }
}
