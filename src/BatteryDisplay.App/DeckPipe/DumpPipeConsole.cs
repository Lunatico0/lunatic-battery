using System.Runtime.InteropServices;

namespace BatteryDisplay.App.DeckPipe;

/// <summary>
/// The console side of <c>--dump-pipe</c>. The app is a WinExe with no console of its own, so it borrows the one it
/// was started from, or opens a new one when started from Explorer. Ctrl+C ends it.
/// </summary>
internal static class DumpPipeConsole
{
    private const int AttachParentProcess = -1;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllocConsole();

    /// <summary>The process exit code: 0 when the pipe closed or Ctrl+C was pressed, 1 when it could not connect.</summary>
    public static int Run()
    {
        if (!AttachConsole(AttachParentProcess))
            AllocConsole();

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };

        try
        {
            DeckPipeDump.RunAsync(DeckPipeServer.PipeName, Console.Out, ConnectTimeout, stop.Token).GetAwaiter().GetResult();
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (TimeoutException)
        {
            Console.Error.WriteLine($"No se encontró el pipe {DeckPipeServer.PipeName}. Abrí Lunatic Battery y probá de nuevo.");
            return 1;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Console.Error.WriteLine($"No se pudo abrir el pipe {DeckPipeServer.PipeName}: {ex.Message}");
            return 1;
        }
    }
}
