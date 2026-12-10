using PristonTale.Application.Services;
using PristonTale.Application.Sessions;
using PristonTale.Persistence.Abstractions.Accounts;
using PristonTale.Persistence.Abstractions.Security;

namespace PristonTale.Tests;

internal static class AuthTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("server login requires an existing account and a valid password", LoginAsync);
        yield return ("passwords are verified off the thread pool, and a full verification queue answers busy", VerifierAsync);
    }

    private static async Task LoginAsync()
    {
        var accounts = new AccountRepository();
        using var passwords = new PasswordVerifier(1);
        var auth = new AuthAppService(new SessionRegistry(), accounts, passwords);
        var unknown = await auth.LoginAsync("missing", "password");
        Assert.True(!unknown.Ok && accounts.CreateCalls == 0 && accounts.LoginUpdates == 0,
            "unknown login created an account or session");

        accounts.Record = new AccountRecord(1, "player", PasswordHasher.Hash("correct"), false, false);
        var wrong = await auth.LoginAsync("player", "wrong");
        Assert.True(!wrong.Ok && accounts.LoginUpdates == 0, "wrong password updated the account login");

        accounts.Record = accounts.Record with { IsBlocked = true };
        var blocked = await auth.LoginAsync("player", "correct");
        Assert.True(!blocked.Ok && accounts.LoginUpdates == 0, "blocked account logged in");

        accounts.Record = accounts.Record with { IsBlocked = false };
        var valid = await auth.LoginAsync("player", "correct");
        Assert.True(valid.Ok && valid.SessionToken.Length > 0 && accounts.LoginUpdates == 1,
            "valid account did not receive a session");
    }

    private static async Task VerifierAsync()
    {
        var encoded = PasswordHasher.Hash("correct");
        using (var passwords = new PasswordVerifier(1))
        {
            Assert.True(await passwords.TryVerify("correct", encoded)! && !await passwords.TryVerify("wrong", encoded)!,
                "the verifier did not tell the right password from a wrong one");
        }

        // A verification of millions of iterations holds the only worker for about a second, while one waits behind it: a
        // third finds the queue full.
        var parts = encoded.Split('$');
        var slow = $"{parts[0]}$3000000${parts[2]}${parts[3]}";
        using var busy = new PasswordVerifier(1, capacity: 1);
        var first = busy.TryVerify("correct", slow);
        SpinWait.SpinUntil(() => busy.Waiting == 0);
        var second = busy.TryVerify("correct", encoded);
        var third = busy.TryVerify("correct", encoded);
        Assert.True(first is not null && second is not null && third is null, "a full verification queue took another login");
        Assert.True(!await first! && await second!, "the queued verifications were lost");

        // Behind a full queue an existing and an unknown account are both answered busy, and neither touches the account.
        var accounts = new AccountRepository { Record = new AccountRecord(1, "player", encoded, false, false) };
        using var saturated = new PasswordVerifier(1, capacity: 1);
        var auth = new AuthAppService(new SessionRegistry(), accounts, saturated);
        var pending = saturated.TryVerify("correct", slow);
        SpinWait.SpinUntil(() => saturated.Waiting == 0);
        var queued = saturated.TryVerify("correct", encoded);
        var refused = await auth.LoginAsync("player", "correct");
        var unknown = await auth.LoginAsync("missing", "correct");
        Assert.True(!refused.Ok && refused.Failure == PristonTale.Contracts.Sessions.LoginFailure.Busy
            && !unknown.Ok && unknown.Failure == PristonTale.Contracts.Sessions.LoginFailure.Busy && accounts.LoginUpdates == 0,
            "a login behind a full verification queue was not answered busy, or an unknown account answered otherwise");
        await pending!;
        await queued!;
        var unknownFree = await auth.LoginAsync("missing", "correct");
        Assert.True(unknownFree.Failure == PristonTale.Contracts.Sessions.LoginFailure.BadCredentials, "an unknown account was not a bad password");
    }

    private sealed class AccountRepository : IAccountRepository
    {
        public AccountRecord? Record { get; set; }
        public int CreateCalls { get; private set; }
        public int LoginUpdates { get; private set; }

        public Task<AccountRecord?> FindByUserIdAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult(Record?.UserId == userId ? Record : null);

        public Task<AccountRecord> CreateAsync(string userId, string passwordHash, CancellationToken ct = default)
        {
            CreateCalls++;
            throw new InvalidOperationException("Login attempted to create an account.");
        }

        public Task UpdateLastLoginAsync(long accountId, CancellationToken ct = default)
        {
            LoginUpdates++;
            return Task.CompletedTask;
        }
    }
}
