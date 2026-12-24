using System.Text;

namespace PristonTale.Persistence.Abstractions.Accounts;

public static class AccountRegistration
{
    // New registrations use a conservative alphabet; existing account login is unchanged.
    public static bool IsValid(string account, string password) =>
        account.Length is >= 3 and <= 32 &&
        account.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') &&
        password.Length >= 8 && Encoding.UTF8.GetByteCount(password) <= 128 &&
        !password.Any(char.IsControl);

    public static void Validate(string account, string password)
    {
        if (!IsValid(account, password))
            throw new ArgumentException("Account: 3–32 ASCII letters, digits, _ or -. Password: at least 8 characters, at most 128 UTF-8 bytes, no control characters.");
    }
}
