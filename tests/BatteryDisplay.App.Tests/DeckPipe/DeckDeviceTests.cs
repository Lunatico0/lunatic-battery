using BatteryDisplay.App.DeckPipe;
using BatteryDisplay.App.Polling;
using BatteryDisplay.App.Presentation;
using BatteryDisplay.App.Settings;
using BatteryDisplay.Core;

namespace BatteryDisplay.App.Tests.DeckPipe;

public class DeckDeviceTests
{
    private static readonly DateTimeOffset ReadAt = new(2026, 11, 28, 15, 40, 12, TimeSpan.Zero);

    private static DeviceSnapshot Device(BatteryStatus? status, string displayName = "Mouse") =>
        new("razer-1", "Razer Viper", displayName, DeviceKind.Mouse, "Dongle Razer", status, status is null ? null : ReadAt);

    [Fact]
    public void From_CopiesEveryField_AndComputesTheRingLikeTheTray()
    {
        var settings = DeviceSettings.Default with { LowBatteryThreshold = 20, Pinned = true, Hidden = true };

        var device = DeckDevice.From(Device(new BatteryStatus(82, ChargeState.Discharging)), settings);

        Assert.Equal(new DeckDevice("razer-1", "Mouse", DeviceKind.Mouse, 82, ChargeState.Discharging,
            LevelColor.High, 7, 20, true, true, ReadAt), device);
    }

    [Theory]
    [InlineData(20, ChargeState.Discharging, 20, LevelColor.Low, 2)]
    [InlineData(21, ChargeState.Discharging, 20, LevelColor.Medium, 2)]
    [InlineData(50, ChargeState.Discharging, 15, LevelColor.Medium, 4)]
    [InlineData(51, ChargeState.Discharging, 15, LevelColor.High, 5)]
    [InlineData(10, ChargeState.Charging, 15, LevelColor.Charging, 1)]
    [InlineData(100, ChargeState.Full, 15, LevelColor.High, 8)]
    [InlineData(0, ChargeState.Discharging, 15, LevelColor.Low, 0)]
    public void From_LevelUsesTheDevicesOwnThreshold(int percent, ChargeState charge, int threshold, LevelColor level, int lit)
    {
        var device = DeckDevice.From(Device(new BatteryStatus(percent, charge)), DeviceSettings.Default with { LowBatteryThreshold = threshold });

        Assert.Equal(level, device.Level);
        Assert.Equal(lit, device.LitSegments);
        Assert.Equal(LevelColors.For(new BatteryStatus(percent, charge), threshold), device.Level);
        Assert.Equal(RingSegments.Lit(percent), device.LitSegments);
    }

    [Fact]
    public void From_ALevelTheDeviceDoesNotReport_IsUnknownWithNoSegments()
    {
        var device = DeckDevice.From(Device(new BatteryStatus(null, ChargeState.Discharging)), DeviceSettings.Default);

        Assert.Null(device.Percent);
        Assert.Equal(ChargeState.Discharging, device.Charge);
        Assert.Equal(LevelColor.Unknown, device.Level);
        Assert.Equal(0, device.LitSegments);
    }

    [Fact]
    public void From_NoReadingThisTime_HasNoPercentNoChargeAndUnknownLevel()
    {
        var device = DeckDevice.From(Device(null), DeviceSettings.Default);

        Assert.Null(device.Percent);
        Assert.Null(device.Charge);
        Assert.Equal(LevelColor.Unknown, device.Level);
        Assert.Equal(0, device.LitSegments);
        Assert.Null(device.LastReadAt);
        Assert.Equal(DeviceSettings.DefaultLowBatteryThreshold, device.LowThreshold);
        Assert.False(device.Pinned);
        Assert.False(device.Hidden);
    }
}
