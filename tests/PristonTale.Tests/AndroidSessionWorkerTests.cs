using EtervaleAndroidGame;

namespace PristonTale.Tests;

internal static class AndroidSessionWorkerTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("android game sessions reuse the graphics worker and recover after a refused session", ReuseAsync);
    }

    private static async Task ReuseAsync()
    {
        using var worker = new GameSessionWorker();
        var caller = Environment.CurrentManagedThreadId;
        var first = 0;
        await worker.RunAsync(() => first = Environment.CurrentManagedThreadId);
        Assert.True(first != caller, "the graphics worker ran on the caller thread");

        var failed = false;
        try
        {
            await worker.RunAsync(() => throw new InvalidOperationException("test session failure"));
        }
        catch (InvalidOperationException exception) when (exception.Message == "test session failure")
        {
            failed = true;
        }
        Assert.True(failed, "a session exception did not reach the caller");

        var next = 0;
        await worker.RunAsync(() => next = Environment.CurrentManagedThreadId);
        Assert.True(first == next, "the next session changed the graphics thread");
    }
}
