using BatteryDisplay.App.Notifications;

namespace BatteryDisplay.App.Tests.Notifications;

internal sealed class FakeNoticeIcon(string key, bool isShown = true) : INoticeIcon
{
    public string Key => key;
    public bool IsShown { get; set; } = isShown;
    public List<(string Title, string Text)> Notices { get; } = [];
    public List<NoticeKind> Kinds { get; } = [];

    public void ShowNotice(string title, string text, NoticeKind kind)
    {
        Notices.Add((title, text));
        Kinds.Add(kind);
    }
}

public class TrayIconNotifierTests
{
    private static readonly BatteryAlert Alert = new("mouse", "Razer Cobra", 12, BatteryAlertKind.Low);

    private static bool Notify(params FakeNoticeIcon[] icons) => new TrayIconNotifier(() => icons).Notify(Alert);

    [Fact]
    public void ChargedAlert_ShowsCargaCompleta_AsInfo()
    {
        var mouse = new FakeNoticeIcon("mouse");

        Assert.True(new TrayIconNotifier(() => [mouse]).Notify(new BatteryAlert("mouse", "Razer Cobra", 100, BatteryAlertKind.Charged)));

        Assert.Equal([("Carga completa", "Razer Cobra: 100%")], mouse.Notices);
        Assert.Equal([NoticeKind.Info], mouse.Kinds);
    }

    [Fact]
    public void ShowsTheNotice_OnTheDevicesOwnIcon()
    {
        var combined = new FakeNoticeIcon("*combined");
        var mouse = new FakeNoticeIcon("mouse");

        Assert.True(Notify(combined, mouse));

        Assert.Equal([("Batería baja", "Razer Cobra: 12%")], mouse.Notices);
        Assert.Equal([NoticeKind.Warning], mouse.Kinds);
        Assert.Empty(combined.Notices);
    }

    [Fact]
    public void WithoutAnIconOfItsOwn_UsesTheFirstVisibleOne()
    {
        var hidden = new FakeNoticeIcon("pad", isShown: false);
        var combined = new FakeNoticeIcon("*combined");
        var mouse = new FakeNoticeIcon("mouse", isShown: false);

        Assert.True(Notify(hidden, combined, mouse));

        Assert.Single(combined.Notices);
        Assert.Empty(hidden.Notices);
        Assert.Empty(mouse.Notices);
    }

    [Fact]
    public void LogsEveryNotice_ShownOrNot()
    {
        var log = new List<string>();
        var mouse = new FakeNoticeIcon("mouse");

        new TrayIconNotifier(() => [mouse], log.Add).Notify(Alert);
        mouse.IsShown = false;
        new TrayIconNotifier(() => [mouse], log.Add).Notify(Alert);

        Assert.Equal(
            ["shown \"Batería baja\" Razer Cobra: 12% on icon mouse", "not shown \"Batería baja\" Razer Cobra: 12%: no visible tray icon"],
            log);
    }

    [Fact]
    public void NoVisibleIcon_ShowsNothing_AndReportsIt()
    {
        var mouse = new FakeNoticeIcon("mouse", isShown: false);

        Assert.False(Notify(mouse));
        Assert.False(Notify());

        Assert.Empty(mouse.Notices);
    }
}
