using System.Text.Json;
using BatteryDisplay.App.DeckPipe;
using BatteryDisplay.App.Polling;
using BatteryDisplay.App.Settings;
using BatteryDisplay.Core;

namespace BatteryDisplay.App.Tests.DeckPipe;

public class DeckSnapshotTests
{
    private static readonly DateTimeOffset ReadAt = new(2026, 11, 28, 15, 40, 12, TimeSpan.Zero);

    [Fact]
    public void Serialize_WritesTheSpecFormat_FieldByFieldInOrder()
    {
        var settings = AppSettings.Default.WithDevice("razer-1", DeviceSettings.Default with { DisplayName = "Mouse", LowBatteryThreshold = 20 });
        DeviceSnapshot[] devices =
        [
            new("razer-1", "Razer Viper", "Mouse", DeviceKind.Mouse, "Dongle Razer", new BatteryStatus(82, ChargeState.Discharging), ReadAt),
        ];

        var json = DeckSnapshot.Serialize(devices, settings);

        Assert.Equal(
            """{"type":"snapshot","version":1,"trayMode":"PerDevice","devices":[{"id":"razer-1","displayName":"Mouse","kind":"Mouse","percent":82,"charge":"Discharging","level":"High","litSegments":7,"lowThreshold":20,"pinned":false,"hidden":false,"lastReadAt":"2026-11-28T15:40:12Z"}]}""",
            json);
    }

    [Fact]
    public void Serialize_NoReading_WritesNulls_AndUnknownLevel()
    {
        DeviceSnapshot[] devices = [new("pad", "Control 1", "Control 1", DeviceKind.Gamepad, "XInput", null, null)];

        var json = DeckSnapshot.Serialize(devices, AppSettings.Default);

        Assert.Contains("\"percent\":null,\"charge\":null,\"level\":\"Unknown\",\"litSegments\":0,\"lowThreshold\":15", json);
        Assert.EndsWith("\"lastReadAt\":null}]}", json);
    }

    [Fact]
    public void Serialize_KeepsHiddenDevices_AndTheTrayMode()
    {
        var settings = (AppSettings.Default with { TrayIconMode = TrayIconMode.LowestWithPinned })
            .WithDevice("b", DeviceSettings.Default with { Hidden = true, Pinned = true });
        DeviceSnapshot[] devices =
        [
            new("a", "A", "A", DeviceKind.Keyboard, "Bluetooth", new BatteryStatus(40, ChargeState.Charging), ReadAt),
            new("b", "B", "B", DeviceKind.Headset, "Bluetooth", new BatteryStatus(90, ChargeState.Full), ReadAt),
        ];

        using var doc = JsonDocument.Parse(DeckSnapshot.Serialize(devices, settings));
        var root = doc.RootElement;

        Assert.Equal("LowestWithPinned", root.GetProperty("trayMode").GetString());
        var list = root.GetProperty("devices").EnumerateArray().ToArray();
        Assert.Equal(["a", "b"], list.Select(d => d.GetProperty("id").GetString()));
        Assert.Equal("Keyboard", list[0].GetProperty("kind").GetString());
        Assert.Equal("Charging", list[0].GetProperty("level").GetString());
        Assert.True(list[1].GetProperty("hidden").GetBoolean());
        Assert.True(list[1].GetProperty("pinned").GetBoolean());
        Assert.Equal("Full", list[1].GetProperty("charge").GetString());
    }

    [Fact]
    public void Serialize_ConvertsLastReadAtToUtc_WithoutFractions()
    {
        var local = new DateTimeOffset(2026, 11, 28, 12, 40, 12, 345, TimeSpan.FromHours(-3));
        DeviceSnapshot[] devices = [new("a", "A", "A", DeviceKind.Mouse, "Bluetooth", new BatteryStatus(60, ChargeState.Discharging), local)];

        var json = DeckSnapshot.Serialize(devices, AppSettings.Default);

        Assert.Contains("\"lastReadAt\":\"2026-11-28T15:40:12Z\"", json);
    }

    [Fact]
    public void Serialize_IsASingleLine_AndKeepsAccentsAsUtf8()
    {
        DeviceSnapshot[] devices = [new("a", "Teclado", "Teclado ñandú\nRaro", DeviceKind.Keyboard, "Bluetooth", null, null)];

        var json = DeckSnapshot.Serialize(devices, AppSettings.Default);

        Assert.DoesNotContain('\n', json);
        Assert.DoesNotContain('\r', json);
        Assert.Contains("Teclado ñandú", json);
        Assert.Equal("Teclado ñandú\nRaro", JsonDocument.Parse(json).RootElement.GetProperty("devices")[0].GetProperty("displayName").GetString());
    }

    [Fact]
    public void Serialize_SendsOnlyTheNameTheAppShows_AndNoSource()
    {
        var settings = AppSettings.Default.WithDevice("a", DeviceSettings.Default with { DisplayName = "Mi mouse" });
        DeviceSnapshot[] devices = [new("a", "Razer Viper", "Mi mouse", DeviceKind.Mouse, "Dongle Razer", new BatteryStatus(50, ChargeState.Discharging), ReadAt)];

        using var doc = JsonDocument.Parse(DeckSnapshot.Serialize(devices, settings));
        var device = doc.RootElement.GetProperty("devices")[0];

        Assert.Equal("Mi mouse", device.GetProperty("displayName").GetString());
        Assert.False(device.TryGetProperty("name", out _));
        Assert.False(device.TryGetProperty("source", out _));
    }

    [Fact]
    public void Serialize_NoDevices_IsAnEmptyList()
    {
        var json = DeckSnapshot.Serialize([], AppSettings.Default);

        Assert.Equal("""{"type":"snapshot","version":1,"trayMode":"PerDevice","devices":[]}""", json);
    }
}
