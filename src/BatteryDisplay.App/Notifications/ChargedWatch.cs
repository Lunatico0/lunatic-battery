using BatteryDisplay.App.Polling;
using BatteryDisplay.App.Settings;
using BatteryDisplay.Core;

namespace BatteryDisplay.App.Notifications;

/// <summary>
/// One "Carga completa" notice per charge. Every device starts armed; a shown device with the notice switched on that
/// reports Full, or Charging at or over its own charged threshold, notifies once and disarms, the first reading after
/// start included. Discharging arms it again, whatever the switch says. An unknown charge state neither notifies nor
/// rearms. The state is kept per device Id for the session, also while the device is gone.
/// Runs on every published device list, never on a settings change: switching the notice on waits for the next reading.
/// Runs on the thread that raises the events (the UI thread in the app).
/// </summary>
public sealed class ChargedWatch : IDisposable
{
    private readonly IDeviceSnapshots _devices;
    private readonly ISettingsStore _settings;
    private readonly IBatteryNotifier _notifier;
    private readonly HashSet<string> _disarmed = new(StringComparer.Ordinal);
    private bool _disposed;

    public ChargedWatch(IDeviceSnapshots devices, ISettingsStore settings, IBatteryNotifier notifier)
    {
        _devices = devices;
        _settings = settings;
        _notifier = notifier;
        _devices.DevicesChanged += OnDevicesChanged;
    }

    private void OnDevicesChanged(object? sender, IReadOnlyList<DeviceSnapshot> devices)
    {
        if (_disposed)
            return;
        var settings = _settings.Current;
        foreach (var device in devices)
        {
            if (device.Status is not { Percent: { } percent } status)
                continue;
            var options = settings.For(device.Id);

            // Rearming does not depend on the switch, so a device that discharged while it was off is ready again.
            if (status.Charge == ChargeState.Discharging)
            {
                _disarmed.Remove(device.Id);
                continue;
            }

            var charged = status.Charge == ChargeState.Full
                || (status.Charge == ChargeState.Charging && percent >= options.ChargedThreshold);
            if (!options.NotifyWhenCharged || options.Hidden || !charged || _disarmed.Contains(device.Id))
                continue;
            if (_notifier.Notify(new BatteryAlert(device.Id, device.DisplayName, percent, BatteryAlertKind.Charged)))
                _disarmed.Add(device.Id);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _devices.DevicesChanged -= OnDevicesChanged;
    }
}
