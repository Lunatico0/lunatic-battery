using BatteryDisplay.App.Notifications;
using BatteryDisplay.App.Settings;
using BatteryDisplay.App.Tests.Settings;
using BatteryDisplay.App.Tests.Ui;
using BatteryDisplay.Core;
using static BatteryDisplay.App.Tests.Ui.Snapshots;

namespace BatteryDisplay.App.Tests.Notifications;

public sealed class ChargedWatchTests : IDisposable
{
    private const int Threshold = 95;

    private readonly FakeDeviceSnapshots _devices = new();
    private readonly FakeSettingsStore _settings = new();
    private readonly FakeBatteryNotifier _notifier = new();
    private readonly ChargedWatch _watch;

    public ChargedWatchTests()
    {
        Configure(options => options with { NotifyWhenCharged = true, ChargedThreshold = Threshold });
        _watch = new ChargedWatch(_devices, _settings, _notifier);
    }

    public void Dispose() => _watch.Dispose();

    private IEnumerable<(string, int)> Shown => _notifier.Shown.Select(a => (a.DeviceId, a.Percent));

    private void Configure(Func<DeviceSettings, DeviceSettings> change) =>
        _settings.Save(_settings.Current.WithDevice("mouse", change(_settings.Current.For("mouse"))));

    private void Read(int percent, ChargeState charge) => _devices.Publish(Device("mouse", percent, charge));

    [Fact]
    public void Full_Notifies()
    {
        Read(100, ChargeState.Full);

        Assert.Equal([("mouse", 100)], Shown);
    }

    [Fact]
    public void UntouchedDevice_NotifiesWhenFull_ByDefault()
    {
        _devices.Publish(Device("pad", 100, ChargeState.Full));

        Assert.Equal([("pad", 100)], Shown);
    }

    [Fact]
    public void ChargingAtTheThreshold_Notifies()
    {
        Read(Threshold, ChargeState.Charging);

        Assert.Equal([("mouse", Threshold)], Shown);
    }

    [Fact]
    public void ChargingOverTheThreshold_Notifies()
    {
        Read(97, ChargeState.Charging);

        Assert.Equal([("mouse", 97)], Shown);
    }

    [Fact]
    public void ChargingBelowTheThreshold_DoesNotNotify()
    {
        Read(Threshold - 1, ChargeState.Charging);

        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public void DischargingOverTheThreshold_DoesNotNotify()
    {
        Read(99, ChargeState.Discharging);

        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public void ToggleOff_DoesNotNotify()
    {
        Configure(options => options with { NotifyWhenCharged = false });

        Read(100, ChargeState.Full);

        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public void HiddenDevice_DoesNotNotify()
    {
        Configure(options => options with { Hidden = true });

        Read(100, ChargeState.Full);

        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public void NotifiesOnlyOnce_UntilItDischarges()
    {
        Read(95, ChargeState.Charging);
        Read(98, ChargeState.Charging);
        Read(100, ChargeState.Full);
        Read(100, ChargeState.Full);

        Assert.Equal([("mouse", 95)], Shown);
    }

    [Fact]
    public void Discharging_Rearms()
    {
        Read(100, ChargeState.Full);
        Read(90, ChargeState.Discharging);
        Read(100, ChargeState.Full);

        Assert.Equal([("mouse", 100), ("mouse", 100)], Shown);
    }

    [Fact]
    public void Discharging_RearmsEvenWhileTheToggleIsOff()
    {
        Read(100, ChargeState.Full);
        Configure(options => options with { NotifyWhenCharged = false });
        Read(90, ChargeState.Discharging);
        Configure(options => options with { NotifyWhenCharged = true });

        Read(100, ChargeState.Full);

        Assert.Equal([("mouse", 100), ("mouse", 100)], Shown);
    }

    [Fact]
    public void UnknownCharge_NeverNotifies_AndNeverRearms()
    {
        Read(100, ChargeState.Unknown);
        Assert.Empty(_notifier.Shown);

        Read(100, ChargeState.Full);
        Read(100, ChargeState.Unknown);
        Read(100, ChargeState.Full);

        Assert.Equal([("mouse", 100)], Shown);
    }

    [Fact]
    public void UnknownLevel_OrNoReading_DoesNotNotify()
    {
        _devices.Publish(Device("mouse", null, ChargeState.Full), Unread("pad"));

        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public void NoVisibleIcon_KeepsTheDeviceArmed()
    {
        _notifier.CanShow = false;
        Read(100, ChargeState.Full);
        Assert.Empty(_notifier.Shown);

        _notifier.CanShow = true;
        Read(100, ChargeState.Full);

        Assert.Equal([("mouse", 100)], Shown);
    }

    [Fact]
    public void Alert_IsOfKindCharged_WithTheDisplayNameAndLevel()
    {
        _devices.Publish(Device("mouse", 100, ChargeState.Full, name: "Razer Cobra"));

        var alert = Assert.Single(_notifier.Shown);
        Assert.Equal(BatteryAlertKind.Charged, alert.Kind);
        Assert.Equal("Carga completa", alert.Title);
        Assert.Equal("Razer Cobra: 100%", alert.Text);
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        _watch.Dispose();

        Read(100, ChargeState.Full);

        Assert.Empty(_notifier.Shown);
        Assert.Equal(0, _devices.Subscribers);
    }
}
