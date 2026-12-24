using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using PristonTale.Gameplay.UI;
using PristonTale.Gameplay.UI.Chat;
using PristonTale.Gameplay.UI.Input;
using PristonTale.Gameplay.UI.Inventory;
using PristonTale.Gameplay.UI.Widgets;

namespace PristonTale.Tests;

internal static class MobileUsabilityTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("mobile HUD fractional scale and centered panels share physical touch coordinates", Geometry);
        yield return ("mobile chat sends and releases focus without changing desktop chat", Chat);
    }

    private static Task Geometry()
    {
        foreach (var size in new[] { new Point(720, 1280), new Point(2400, 1080), new Point(1080, 2400), new Point(320, 320) })
        {
            var layout = HudLayout.Create(size.X, size.Y, mobile: true);
            var viewport = new Rectangle(0, 0, layout.Width, layout.Height);
            Assert.True(layout.Mobile && layout.Width >= 800 && layout.Height >= 600, "mobile logical canvas too small");
            var window = HudInventoryLayout.Window(HudInventoryLayout.PanelOrigin(layout));
            Assert.True(viewport.Contains(window) && Math.Abs(window.Center.X - viewport.Center.X) <= 1
                && Math.Abs(window.Center.Y - viewport.Center.Y) <= 1, "inventory not centered");
            var bag = HudInventoryLayout.Bag(HudInventoryLayout.PanelOrigin(layout));
            Assert.True(bag.Contains(layout.ToLogical(layout.ToPhysical(bag).Center)), "inventory touch transform mismatch");
            var side = HudSidePanel.Bounds(HudSidePanel.Origin(layout));
            Assert.True(viewport.Contains(side) && Math.Abs(side.Center.X - viewport.Center.X) <= 1
                && Math.Abs(side.Center.Y - viewport.Center.Y) <= 1, "party or quest not centered");
            for (var index = 0; index < MobileMenuLayout.Count; index++)
            {
                var box = MobileMenuLayout.Entry(layout, index, MobileMenuLayout.Count);
                Assert.True(viewport.Contains(box) && box.Height >= 50, "context control too small or clipped");
                Assert.True(MobileMenuLayout.Hit(layout, layout.ToLogical(layout.ToPhysical(box).Center), MobileMenuLayout.Count) == index, "context touch mismatch");
                Assert.True(!box.Intersects(MobileMenuLayout.TopButton(layout, 0)), "context overlaps Back");
            }
            Assert.True(viewport.Contains(MobileMenuLayout.TopButton(layout, 0)), "Back outside screen");
            Assert.True(!MobileCompactLayout.Slot(layout, 0, true).Intersects(window), "assignment overlaps centered skill panel");
        }
        var desktop = HudLayout.Create(1920, 1080);
        Assert.True(!desktop.Mobile && HudInventoryLayout.PanelOrigin(desktop) == HudInventoryLayout.Origin(desktop), "desktop layout changed");
        return Task.CompletedTask;
    }

    private static Task Chat()
    {
        var chat = new HudChat { PlayerName = "Test" };
        var sent = 0;
        chat.Send = (_, _) => { sent++; return Task.CompletedTask; };
        chat.Window.OpenInput();
        chat.Update(new KeyboardState(Keys.Enter), default, "hello", 1000, HudChatTab.All, unfocusAfterSubmit: true);
        Assert.True(sent == 1 && chat.Window.Open && !chat.KeyboardCaptured, "mobile send retained keyboard focus");
        chat.Window.OpenInput();
        chat.Update(new KeyboardState(Keys.Enter), default, "again", 7000, HudChatTab.All);
        Assert.True(sent == 2 && chat.KeyboardCaptured, "desktop send lost focus");
        return Task.CompletedTask;
    }
}
