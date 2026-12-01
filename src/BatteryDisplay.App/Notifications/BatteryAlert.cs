namespace BatteryDisplay.App.Notifications;

/// <summary>What a battery notice is about: the level fell low, or the device finished charging.</summary>
public enum BatteryAlertKind { Low, Charged }

/// <summary>One battery notice: "Batería baja" or "Carga completa", with "Razer Cobra: 12%" as its text.</summary>
public sealed record BatteryAlert(string DeviceId, string DisplayName, int Percent, BatteryAlertKind Kind)
{
    public string Title => Kind == BatteryAlertKind.Low ? "Batería baja" : "Carga completa";

    public string Text => $"{DisplayName}: {Percent}%";

    public NoticeKind NoticeKind => Kind == BatteryAlertKind.Low ? NoticeKind.Warning : NoticeKind.Info;
}

/// <summary>Shows a notice. False when it could not be shown (no tray icon is visible), so the device stays armed.</summary>
public interface IBatteryNotifier
{
    bool Notify(BatteryAlert alert);
}
