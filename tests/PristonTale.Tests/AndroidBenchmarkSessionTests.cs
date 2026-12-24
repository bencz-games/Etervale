#if DEBUG
using PristonTale.Gameplay.Screens.Framework;

namespace PristonTale.Tests;

internal static class AndroidBenchmarkSessionTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("android benchmark request is private, validated and consumed once", OneShotAsync);
    }

    private static Task OneShotAsync()
    {
        const string id = "0123456789abcdef0123456789abcdef";
        try
        {
            Assert.True(!AndroidBenchmarkSession.Configure([id, "account", "invalid secret", "Hero"]), "invalid credential accepted");
            Assert.True(!AndroidBenchmarkSession.Configure(["bad-id", "account", "secret", "Hero"]), "invalid request identifier accepted");
            Assert.True(AndroidBenchmarkSession.Configure([id, "account", "secret", "Hero"]), "valid request rejected");
            Assert.True(AndroidBenchmarkSession.TakeLogin()?.Account == "account", "login absent");
            Assert.True(AndroidBenchmarkSession.TakeLogin() is null, "login reused");
            Assert.True(AndroidBenchmarkSession.TakeCharacter() == "Hero", "character absent");
            Assert.True(AndroidBenchmarkSession.TakeCharacter() is null, "character reused");
            AndroidBenchmarkSession.Reset();
            Assert.True(!AndroidBenchmarkSession.Active, "request leaked across sessions");
        }
        finally
        {
            AndroidBenchmarkSession.Reset();
        }

        return Task.CompletedTask;
    }
}
#endif
