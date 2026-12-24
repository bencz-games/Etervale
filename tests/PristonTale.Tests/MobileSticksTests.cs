using Microsoft.Xna.Framework;
using PristonTale.Gameplay.UI.Input;

namespace PristonTale.Tests;

internal static class MobileSticksTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("mobile sticks keep independent device and finger ownership", Independent);
        yield return ("mobile sticks only claim fresh contacts inside enabled controls", Routing);
        yield return ("mobile sticks clamp axes and apply a dead zone", Axes);
        yield return ("mobile sticks cancel contacts when disabled or reset", Cancel);
        yield return ("mobile sticks do not allocate after warmup", NoAllocations);
    }

    private static TouchContact At(TouchPhase phase, long device, long finger, int x, int y) => new(phase, device, finger, x / 1000f, y / 1000f);

    private static MobileSticks Enabled()
    {
        var sticks = new MobileSticks();
        sticks.SetEnabled(true);
        return sticks;
    }

    private static Task Independent()
    {
        var sticks = Enabled();
        var left = MobileSticks.Bounds(1000, 1000, false).Center;
        var right = MobileSticks.Bounds(1000, 1000, true).Center;
        Assert.True(sticks.Consume(At(TouchPhase.Down, 1, 2, left.X, left.Y - 80), 1000, 1000), "movement not claimed");
        Assert.True(sticks.Consume(At(TouchPhase.Down, 9, 2, right.X + 80, right.Y), 1000, 1000), "camera not claimed");
        Assert.True(sticks.Movement.Y > 0.7f && sticks.Orbit.X > 0.7f, "concurrent axes lost");
        Assert.True(sticks.Consume(At(TouchPhase.Up, 1, 2, right.X, right.Y), 1000, 1000), "owner lost across controls");
        Assert.True(sticks.Movement == Vector2.Zero && sticks.Orbit.X > 0.7f, "release affected other device");
        return Task.CompletedTask;
    }

    private static Task Routing()
    {
        var sticks = Enabled();
        var left = MobileSticks.Bounds(1000, 1000, false).Center;
        Assert.True(!sticks.Consume(At(TouchPhase.Down, 1, 2, 500, 300), 1000, 1000), "world tap captured");
        Assert.True(!sticks.Consume(At(TouchPhase.Move, 1, 2, left.X, left.Y), 1000, 1000), "world touch promoted");
        sticks.Consume(At(TouchPhase.Down, 1, 3, left.X + 80, left.Y), 1000, 1000);
        Assert.True(sticks.Consume(At(TouchPhase.Down, 1, 4, left.X, left.Y), 1000, 1000), "occupied control leaks a click");
        Assert.True(sticks.Movement.X > 0.7f, "secondary finger replaced owner");
        return Task.CompletedTask;
    }

    private static Task Axes()
    {
        var sticks = Enabled();
        var center = MobileSticks.Bounds(1000, 1000, false).Center;
        sticks.Consume(At(TouchPhase.Down, 1, 2, center.X, center.Y), 1000, 1000);
        Assert.True(sticks.Movement == Vector2.Zero, "dead zone ignored");
        sticks.Consume(At(TouchPhase.Move, 1, 2, 1000, 0), 1000, 1000);
        Assert.True(sticks.Movement.X > 0f && sticks.Movement.Y > 0f && sticks.Movement.Length() <= 1.0001f, "axis out of bounds");
        return Task.CompletedTask;
    }

    private static Task Cancel()
    {
        var sticks = Enabled();
        var center = MobileSticks.Bounds(1000, 1000, false).Center;
        var down = At(TouchPhase.Down, 1, 2, center.X + 80, center.Y);
        sticks.Consume(down, 1000, 1000);
        sticks.SetEnabled(false);
        Assert.True(sticks.Movement == Vector2.Zero && !sticks.Consume(down, 1000, 1000), "disabled contact accepted");
        sticks.SetEnabled(true);
        Assert.True(!sticks.Consume(down with { Phase = TouchPhase.Move }, 1000, 1000), "stale contact reclaimed");
        sticks.Consume(down, 1000, 1000);
        sticks.Reset();
        Assert.True(sticks.Movement == Vector2.Zero && sticks.Orbit == Vector2.Zero, "reset left axis");
        return Task.CompletedTask;
    }

    private static Task NoAllocations()
    {
        var sticks = Enabled();
        var center = MobileSticks.Bounds(1000, 1000, false).Center;
        var down = At(TouchPhase.Down, 1, 2, center.X + 60, center.Y);
        var up = down with { Phase = TouchPhase.Up };
        for (var i = 0; i < 2048; i++)
        {
            sticks.Consume(down, 1000, 1000);
            sticks.Consume(up, 1000, 1000);
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 4096; i++)
        {
            sticks.Consume(down, 1000, 1000);
            sticks.Consume(up, 1000, 1000);
        }
        Assert.True(GC.GetAllocatedBytesForCurrentThread() == before, "stick allocated after warmup");
        return Task.CompletedTask;
    }
}
