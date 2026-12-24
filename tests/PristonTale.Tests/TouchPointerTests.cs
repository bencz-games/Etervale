using Microsoft.Xna.Framework.Input;
using PristonTale.Gameplay.UI.Input;

namespace PristonTale.Tests;

internal static class TouchPointerTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("mobile touch pointer preserves quick taps and normalized drawable positions", QuickTap);
        yield return ("mobile touch pointer never promotes an already held secondary finger", SecondaryFinger);
        yield return ("mobile touch pointer reset releases the owner and discards queued input", Reset);
        yield return ("mobile touch pointer bounds its queue and rejects invalid positions", Overflow);
        yield return ("mobile touch pointer does not allocate after warmup", NoAllocations);
    }

    private static TouchContact Contact(TouchPhase phase, long device = 1, long finger = 2, float x = 0.25f, float y = 0.5f)
        => new(phase, device, finger, x, y);

    private static Task QuickTap()
    {
        var pointer = new TouchPointer();
        pointer.Push(Contact(TouchPhase.Down));
        pointer.Push(Contact(TouchPhase.Up));
        var down = pointer.ReadFrame(1200, 800);
        Assert.True(down is { LeftButton: ButtonState.Pressed, X: 300, Y: 400 }, "down not visible");
        var up = pointer.ReadFrame(1200, 800);
        Assert.True(up is { LeftButton: ButtonState.Released, X: 300, Y: 400 }, "up not visible");
        Assert.True(pointer.ReadFrame(1200, 800) is null, "idle did not restore hardware pointer");
        pointer.Push(Contact(TouchPhase.Down, x: 1.1f, y: -0.5f));
        Assert.True(pointer.ReadFrame(800, 1200) is { X: 799, Y: 0 }, "edge outside drawable");
        return Task.CompletedTask;
    }

    private static Task SecondaryFinger()
    {
        var pointer = new TouchPointer();
        pointer.Push(Contact(TouchPhase.Down));
        pointer.ReadFrame(1000, 1000);
        pointer.Push(Contact(TouchPhase.Down, device: 9));
        pointer.Push(Contact(TouchPhase.Move, device: 9, x: 0.9f));
        pointer.Push(Contact(TouchPhase.Move, x: 0.4f));
        Assert.True(pointer.ReadFrame(1000, 1000) is { LeftButton: ButtonState.Pressed, X: 400 }, "owner changed");
        pointer.Push(Contact(TouchPhase.Up));
        pointer.ReadFrame(1000, 1000);
        pointer.Push(Contact(TouchPhase.Move, device: 9));
        pointer.Push(Contact(TouchPhase.Up, device: 9));
        Assert.True(pointer.ReadFrame(1000, 1000) is null, "secondary finger promoted");
        return Task.CompletedTask;
    }

    private static Task Reset()
    {
        var pointer = new TouchPointer();
        pointer.Push(Contact(TouchPhase.Down));
        pointer.ReadFrame(100, 100);
        pointer.Push(Contact(TouchPhase.Up));
        pointer.Push(Contact(TouchPhase.Down, finger: 3));
        pointer.Push(Contact(TouchPhase.Reset));
        Assert.True(pointer.ReadFrame(100, 100) is { LeftButton: ButtonState.Released }, "missing cancellation release");
        Assert.True(pointer.ReadFrame(100, 100) is null, "stale event escaped reset");
        pointer.Push(Contact(TouchPhase.Down, finger: 4));
        Assert.True(pointer.ReadFrame(100, 100) is { LeftButton: ButtonState.Pressed }, "fresh input ignored");
        return Task.CompletedTask;
    }

    private static Task Overflow()
    {
        var pointer = new TouchPointer();
        pointer.Push(Contact(TouchPhase.Down));
        pointer.ReadFrame(100, 100);
        for (var index = 0; index <= TouchPointer.Capacity; index++)
        {
            pointer.Push(Contact(TouchPhase.Move));
        }

        Assert.True(pointer.ReadFrame(100, 100) is { LeftButton: ButtonState.Released }, "overflow left a stuck press");
        pointer.Push(Contact(TouchPhase.Down, x: float.NaN));
        Assert.True(pointer.ReadFrame(100, 100) is null, "invalid coordinate accepted");
        return Task.CompletedTask;
    }

    private static Task NoAllocations()
    {
        var pointer = new TouchPointer();
        static void Step(TouchPointer value)
        {
            value.Push(Contact(TouchPhase.Down));
            value.ReadFrame(800, 600);
            value.Push(Contact(TouchPhase.Up));
            value.ReadFrame(800, 600);
        }

        for (var index = 0; index < 2048; index++)
        {
            Step(pointer);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 4096; index++)
        {
            Step(pointer);
        }

        Assert.True(GC.GetAllocatedBytesForCurrentThread() == before, "touch pointer allocated after warmup");
        return Task.CompletedTask;
    }
}
