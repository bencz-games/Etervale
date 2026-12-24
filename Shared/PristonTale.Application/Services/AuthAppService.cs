using PristonTale.Application.Sessions;
using PristonTale.Persistence.Abstractions.Accounts;
using PristonTale.Contracts.Sessions;

namespace PristonTale.Application.Services;

public sealed class AuthAppService
{
    private readonly ISessionRegistry _sessions;
    private readonly IAccountRepository _accounts;
    private readonly PasswordVerifier _passwords;

    public AuthAppService(ISessionRegistry sessions, IAccountRepository accounts, PasswordVerifier passwords)
    {
        _sessions = sessions;
        _accounts = accounts;
        _passwords = passwords;
    }

    public async Task<LoginOutcome> LoginAsync(string account, string password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrEmpty(password))
        {
            return LoginOutcome.Denied(LoginFailure.BadCredentials);
        }

        var record = await _accounts.FindByUserIdAsync(account, ct);

        if (record is null)
        {
            if (_passwords.TryVerifyUnknown(password) is not { } unknown)
            {
                return LoginOutcome.Denied(LoginFailure.Busy);
            }

            await unknown.WaitAsync(ct);
            return LoginOutcome.Denied(LoginFailure.BadCredentials);
        }

        if (record.IsBlocked)
        {
            return LoginOutcome.Denied(LoginFailure.LoginDenied);
        }

        if (_passwords.TryVerify(password, record.PasswordHash) is not { } verification)
        {
            return LoginOutcome.Denied(LoginFailure.Busy);
        }

        if (!await verification.WaitAsync(ct))
        {
            return LoginOutcome.Denied(LoginFailure.BadCredentials);
        }

        await _accounts.UpdateLastLoginAsync(record.Id, ct);
        var session = _sessions.Create(record.Id, record.UserId);
        session.GmLevel = Math.Clamp(record.GmLevel, 0, GameMasters.GameMasterLevel.Highest);

        return LoginOutcome.Success(session.SessionToken, $"welcome, {record.UserId}");
    }
}
