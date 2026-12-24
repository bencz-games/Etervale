#if DEBUG
#nullable enable
using PristonTale.Engine3D.Diagnostics;

namespace PristonTale.Gameplay.Screens.Framework;

// A private, one-shot request from the Android host. State is handed to the graphics worker before its session starts.
public static class AndroidBenchmarkSession
{
    private const string RequestName = ".etervale-benchmark-request";
    private static string? _id;
    private static (string Account, string Password)? _login;
    private static string? _character;
    private static bool _loginDrawn;
    private static bool _worldDrawn;

    public static bool Active => _id is not null;
    internal static bool LoginDrawn => _loginDrawn;
    internal static bool WorldDrawn => _worldDrawn;

    public static bool LoadOnce(string privateDirectory)
    {
        Reset();
        var path = Path.Combine(privateDirectory, RequestName);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            string[] lines;
            try
            {
                lines = new FileInfo(path).Length <= 4096 ? File.ReadAllLines(path) : [];
            }
            finally
            {
                File.Delete(path);
            }

            if (!Configure(lines))
            {
                return false;
            }

            Mark("request_loaded");
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Reset();
            return false;
        }
    }

    internal static bool Configure(string[] lines)
    {
        Reset();
        if (lines.Length != 4 || lines[0].Length != 32 || !lines[0].All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f')
            || !ValidCredential(lines[1]) || !ValidCredential(lines[2]) || string.IsNullOrWhiteSpace(lines[3])
            || lines[3].Length > 128 || lines[3].Any(char.IsControl))
        {
            return false;
        }

        _id = lines[0];
        _login = (lines[1], lines[2]);
        _character = lines[3];
        return true;
    }

    private static bool ValidCredential(string value) => value.Length is >= 1 and <= 20
        && value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_');

    internal static (string Account, string Password)? TakeLogin()
    {
        var login = _login;
        _login = null;
        return login;
    }

    internal static string? TakeCharacter()
    {
        var character = _character;
        _character = null;
        return character;
    }

    internal static void MarkLoginDraw()
    {
        if (Active && !_loginDrawn)
        {
            _loginDrawn = true;
            Mark("login_first_draw");
        }
    }

    internal static void MarkWorldDraw()
    {
        if (Active && !_worldDrawn)
        {
            _worldDrawn = true;
            Mark("gameplay_first_draw");
        }
    }

    public static void Mark(string stage)
    {
        if (_id is { } id)
        {
            ConsoleClientLog.Instance.Info($"[E2E] {id} {stage}");
        }
    }

    public static void Reset()
    {
        _id = null;
        _login = null;
        _character = null;
        _loginDrawn = false;
        _worldDrawn = false;
    }
}
#endif
