using System.Text;

namespace BatteryDisplay.App.DeckPipe;

/// <summary>One message per line: the message in UTF-8 (no BOM) followed by a single '\n'.</summary>
public static class DeckFraming
{
    public static byte[] Encode(string message)
    {
        if (message.AsSpan().IndexOfAny('\n', '\r') >= 0)
            throw new ArgumentException("A message must fit on one line.", nameof(message));
        var bytes = new byte[Encoding.UTF8.GetByteCount(message) + 1];
        var written = Encoding.UTF8.GetBytes(message, bytes);
        bytes[written] = (byte)'\n';
        return bytes;
    }
}
