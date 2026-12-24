using Microsoft.Xna.Framework;
using PristonTale.Gameplay.UI.Input;

namespace PristonTale.Tests;

internal static class MobileShortcutTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("mobile context actions have no hidden touch targets", ContextMenu);
        yield return ("mobile HUD shortcuts stay inside the viewport and away from the sticks", Layout);
        yield return ("mobile HUD shortcuts claim one contact and emit one press", Ownership);
        yield return ("mobile HUD shortcuts coexist with independent movement", Concurrent);
        yield return ("mobile HUD shortcuts discard stale and disabled input", Reset);
        yield return ("mobile HUD shortcuts bound contacts and allocate nothing after warmup", NoAllocations);
    }

    private static TouchContact At(TouchPhase phase, long device, long finger, Point point) => new(phase, device, finger, point.X / 1000f, point.Y / 1000f);

    private static MobileSticks Enabled()
    {
        var sticks = new MobileSticks();
        sticks.SetEnabled(true);
        return sticks;
    }

    private static Task Layout()
    {
        foreach (var size in new[] { new Point(800, 600), new Point(1920, 1080), new Point(720, 1280), new Point(320, 320) })
        {
            var viewport = new Rectangle(0, 0, size.X, size.Y);
            for (var i = 0; i < MobileShortcutBar.Count; i++)
            {
                var box = MobileShortcutBar.Bounds(size.X, size.Y, i);
                Assert.True(viewport.Contains(box) && box.Width > 0, "button outside viewport");
                Assert.True(!box.Intersects(MobileSticks.Bounds(size.X, size.Y, false)), "movement overlap");
                Assert.True(!box.Intersects(MobileSticks.Bounds(size.X, size.Y, true)), "camera overlap");
                for (var j = 0; j < i; j++)
                {
                    Assert.True(!box.Intersects(MobileShortcutBar.Bounds(size.X, size.Y, j)), "button overlap");
                }
            }
        }
        return Task.CompletedTask;
    }

    private static Task ContextMenu()
    {
        var sticks = Enabled();
        for (var index = 0; index < MobileShortcutBar.Count; index++)
        {
            var point = MobileShortcutBar.Bounds(1000, 1000, index).Center;
            var down = At(TouchPhase.Down, 1, index, point);
            var direct = MobileShortcutBar.IsDirect(index);
            Assert.True(sticks.Consume(down, 1000, 1000) == direct, "hidden shortcut captured a touch");
            Assert.True(sticks.TakeShortcuts() == (direct ? MobileShortcutBar.Action(index) : MobileShortcutAction.None), "shortcut visibility mismatch");
            sticks.Consume(down with { Phase = TouchPhase.Up }, 1000, 1000);
        }
        var wanted = MobileShortcutAction.Run | MobileShortcutAction.Edit | MobileShortcutAction.Graphics | MobileShortcutAction.Map
            | MobileShortcutAction.Inventory | MobileShortcutAction.Skills | MobileShortcutAction.Status | MobileShortcutAction.Quest
            | MobileShortcutAction.Party | MobileShortcutAction.System | MobileShortcutAction.Item;
        var actual = MobileShortcutAction.None;
        for (var index = 0; index < MobileMenuLayout.Count; index++)
        {
            actual |= MobileMenuLayout.Action(index);
        }
        Assert.True(actual == wanted, "context menu lost a command");
        return Task.CompletedTask;
    }

    private static Task Ownership()
    {
        var sticks = Enabled();
        var down = At(TouchPhase.Down, 1, 2, MobileShortcutBar.Bounds(1000, 1000, 0).Center);
        Assert.True(sticks.Consume(down, 1000, 1000), "shortcut leaked to pointer");
        Assert.True(sticks.TakeShortcuts() == MobileShortcutAction.Potion1, "missing potion");
        Assert.True(sticks.Consume(down, 1000, 1000) && sticks.TakeShortcuts() == MobileShortcutAction.None, "repeated Down");
        var move = At(TouchPhase.Move, 1, 2, MobileShortcutBar.Bounds(1000, 1000, 14).Center);
        Assert.True(sticks.Consume(move, 1000, 1000) && sticks.TakeShortcuts() == MobileShortcutAction.None, "drag changed action");
        Assert.True(sticks.Consume(move with { Phase = TouchPhase.Up }, 1000, 1000), "release leaked to pointer");
        Assert.True(sticks.Consume(move with { Phase = TouchPhase.Down }, 1000, 1000) && sticks.TakeShortcuts() == MobileShortcutAction.Attack, "fresh contact not routed");
        return Task.CompletedTask;
    }

    private static Task Concurrent()
    {
        var sticks = Enabled();
        var center = MobileSticks.Bounds(1000, 1000, false).Center;
        sticks.Consume(At(TouchPhase.Down, 1, 2, new Point(center.X + 80, center.Y)), 1000, 1000);
        var potion = At(TouchPhase.Down, 3, 2, MobileShortcutBar.Bounds(1000, 1000, 1).Center);
        Assert.True(sticks.Consume(potion, 1000, 1000), "potion not captured during movement");
        Assert.True(sticks.TakeShortcuts() == MobileShortcutAction.Potion2 && sticks.Movement.X > 0.7f, "shortcut disturbed stick");
        sticks.Consume(potion with { Phase = TouchPhase.Up }, 1000, 1000);
        Assert.True(sticks.Movement.X > 0.7f, "shortcut release disturbed stick");
        return Task.CompletedTask;
    }

    private static Task Reset()
    {
        var sticks = Enabled();
        var down = At(TouchPhase.Down, 1, 2, MobileShortcutBar.Bounds(1000, 1000, 14).Center);
        sticks.Consume(down, 1000, 1000);
        sticks.SetEnabled(false);
        Assert.True(sticks.TakeShortcuts() == MobileShortcutAction.None && !sticks.Consume(down, 1000, 1000), "disabled shortcut fired");
        sticks.SetEnabled(true);
        Assert.True(!sticks.Consume(down with { Phase = TouchPhase.Move }, 1000, 1000), "stale contact reclaimed");
        sticks.Consume(down, 1000, 1000);
        sticks.Reset();
        Assert.True(sticks.TakeShortcuts() == MobileShortcutAction.None, "pending shortcut survived reset");
        return Task.CompletedTask;
    }

    private static Task NoAllocations()
    {
        var sticks = Enabled();
        var down = At(TouchPhase.Down, 1, 2, MobileShortcutBar.Bounds(1000, 1000, 0).Center);
        for (var i = 0; i < 32; i++)
        {
            Assert.True(sticks.Consume(down with { Finger = i }, 1000, 1000), "excess contact leaked to world");
        }
        Assert.True(sticks.TakeShortcuts() == MobileShortcutAction.Potion1, "duplicate potion not coalesced");
        sticks.Reset();
        var up = down with { Phase = TouchPhase.Up };
        for (var i = 0; i < 2048; i++)
        {
            sticks.Consume(down, 1000, 1000);
            sticks.Consume(up, 1000, 1000);
            sticks.TakeShortcuts();
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 4096; i++)
        {
            sticks.Consume(down, 1000, 1000);
            sticks.Consume(up, 1000, 1000);
            sticks.TakeShortcuts();
        }
        Assert.True(GC.GetAllocatedBytesForCurrentThread() == before, "shortcut routing allocated after warmup");
        return Task.CompletedTask;
    }
}
