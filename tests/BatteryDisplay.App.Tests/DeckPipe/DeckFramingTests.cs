using System.Text;
using BatteryDisplay.App.DeckPipe;

namespace BatteryDisplay.App.Tests.DeckPipe;

public class DeckFramingTests
{
    [Fact]
    public void Encode_IsUtf8WithoutBom_EndingInOneNewline()
    {
        var bytes = DeckFraming.Encode("""{"name":"ñandú"}""");

        Assert.Equal(Encoding.UTF8.GetBytes("""{"name":"ñandú"}""" + "\n"), bytes);
        Assert.NotEqual(0xEF, bytes[0]);
    }

    [Fact]
    public void Encode_RejectsAMessageThatWouldSpanTwoLines()
    {
        Assert.Throws<ArgumentException>(() => DeckFraming.Encode("a\nb"));
    }
}
