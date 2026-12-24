using PristonTale.Engine3D.Rendering;
using PristonTale.Gameplay.UI.Widgets;

namespace PristonTale.Tests;

internal static class SurfaceDisplayTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("surface display skips desktop mode confirmation but desktop preserves it", ConfirmationAsync);
        yield return ("surface display settings route the first visible row to VSync", RowsAsync);
    }

    private static Task ConfirmationAsync()
    {
        var initial = new ClientSettings();
        var changed = initial with { WindowWidth = 1920, WindowMode = WindowMode.Fullscreen };
        var mobile = new PresentationSettings { SurfaceOwnedDisplay = true };
        var desktop = new PresentationSettings();
        Assert.True(!mobile.NeedsDisplayConfirmation(initial, changed), "mobile previewed a desktop display change");
        Assert.True(desktop.NeedsDisplayConfirmation(initial, changed), "desktop lost display confirmation");
        Assert.True(!desktop.NeedsDisplayConfirmation(initial, initial with { VerticalSync = !initial.VerticalSync }), "VSync unexpectedly requires confirmation");
        return Task.CompletedTask;
    }

    private static Task RowsAsync()
    {
        var original = new ClientSettings { WindowWidth = 1280, WindowHeight = 720, WindowMode = WindowMode.Windowed, VerticalSync = false };
        var mobile = new PresentationSettings { SurfaceOwnedDisplay = true, Requested = original };
        var desktop = new PresentationSettings { Requested = original };
        var mobilePanel = new HudSettingsPanel(mobile);
        var desktopPanel = new HudSettingsPanel(desktop);
        var pointer = HudSettingsPanel.Row(0).Center;
        mobilePanel.Click(pointer, false);
        desktopPanel.Click(pointer, false);
        Assert.True(mobile.Requested == (original with { VerticalSync = true }), "mobile row did not exclusively change VSync");
        Assert.True(desktop.Requested.WindowMode == WindowMode.Borderless && !desktop.Requested.VerticalSync, "desktop row routing changed");
        mobilePanel.Click(HudSettingsPanel.Row(1).Center, false);
        Assert.True(mobile.Requested == (original with { VerticalSync = true, MusicEnabled = !original.MusicEnabled }), "mobile audio row was shifted incorrectly");
        return Task.CompletedTask;
    }
}
