using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using BatteryDisplay.App.Polling;
using BatteryDisplay.App.Settings;

namespace BatteryDisplay.App.DeckPipe;

/// <summary>The "snapshot" message: the tray mode and every device, hidden ones included (the deck filters them).</summary>
public static class DeckSnapshot
{
    public const int Version = 1;

    // Not indented, so the whole message is one line (the writer escapes any line break inside a value). Relaxed
    // escaping keeps accents as plain UTF-8; the message is never embedded in HTML.
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = false };

    /// <summary>One JSON object on a single line (no line breaks), enums by name, lastReadAt in UTC.</summary>
    public static string Serialize(IReadOnlyList<DeviceSnapshot> devices, AppSettings settings)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, Options))
        {
            json.WriteStartObject();
            json.WriteString("type", "snapshot");
            json.WriteNumber("version", Version);
            json.WriteString("trayMode", settings.TrayIconMode.ToString());
            json.WriteStartArray("devices");
            foreach (var snapshot in devices)
                Write(json, DeckDevice.From(snapshot, settings.For(snapshot.Id)));
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void Write(Utf8JsonWriter json, DeckDevice device)
    {
        json.WriteStartObject();
        json.WriteString("id", device.Id);
        json.WriteString("displayName", device.DisplayName);
        json.WriteString("kind", device.Kind.ToString());
        if (device.Percent is { } percent)
            json.WriteNumber("percent", percent);
        else
            json.WriteNull("percent");
        if (device.Charge is { } charge)
            json.WriteString("charge", charge.ToString());
        else
            json.WriteNull("charge");
        json.WriteString("level", device.Level.ToString());
        json.WriteNumber("litSegments", device.LitSegments);
        json.WriteNumber("lowThreshold", device.LowThreshold);
        json.WriteBoolean("pinned", device.Pinned);
        json.WriteBoolean("hidden", device.Hidden);
        if (device.LastReadAt is { } readAt)
            json.WriteString("lastReadAt", readAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        else
            json.WriteNull("lastReadAt");
        json.WriteEndObject();
    }
}
