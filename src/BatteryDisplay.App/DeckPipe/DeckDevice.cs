using BatteryDisplay.App.Polling;
using BatteryDisplay.App.Presentation;
using BatteryDisplay.App.Settings;
using BatteryDisplay.Core;

namespace BatteryDisplay.App.DeckPipe;

/// <summary>
/// One device as LunaticDeck receives it. Level and LitSegments come from <see cref="LevelColors"/> and
/// <see cref="RingSegments"/>, the same rules as the tray ring, so the deck never draws a different ring.
/// Percent and Charge are null when the device gave no reading this time (Level is then Unknown).
/// </summary>
public sealed record DeckDevice(
    string Id,
    string DisplayName,
    DeviceKind Kind,
    int? Percent,
    ChargeState? Charge,
    LevelColor Level,
    int LitSegments,
    int LowThreshold,
    bool Pinned,
    bool Hidden,
    DateTimeOffset? LastReadAt)
{
    public static DeckDevice From(DeviceSnapshot device, DeviceSettings settings)
    {
        var status = device.Status;
        return new DeckDevice(
            device.Id,
            device.DisplayName,
            device.Kind,
            status?.Percent,
            status?.Charge,
            // Same as the flyout row: no reading at all is Unknown.
            status is null ? LevelColor.Unknown : LevelColors.For(status, settings.LowBatteryThreshold),
            RingSegments.Lit(status?.Percent),
            settings.LowBatteryThreshold,
            settings.Pinned,
            settings.Hidden,
            device.LastReadAt);
    }
}
