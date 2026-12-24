using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using PristonTale.Gameplay.Audio;
using PristonTale.Gameplay.Screens.Framework;
using PristonTale.Gameplay.UI;
using PristonTale.Contracts.Sessions;
using PristonTale.Gameplay.Localization;

namespace PristonTale.Gameplay.Screens.Opening;

internal sealed class OpeningLoginController : IDisposable
{
    private enum Phase { Login, Authenticating }

    private readonly ScreenContext _context;
    private readonly LoginAudio _audio;
    private readonly LoginPanel _login;
    private Phase _phase = Phase.Login;
    private Task<LoginOutcome> _loginTask;
    private CancellationTokenSource _loginCts;

    public OpeningLoginController(ScreenContext context, LoginAudio audio)
    {
        _context = context;
        _audio = audio;
        _login = new LoginPanel(context.SpriteBatch, context.Font, context.UiAtlas);
    }

    public enum LoginResult { None, Succeeded }

    public LoginResult Update(in KeyboardState keyboard, in KeyboardState lastKeyboard, float dt)
    {
        var typed = _context.TypedText.Drain();
        var platformInput = _context.PlatformInput;
        if (_phase == Phase.Login && (platformInput is null || _context.IsWindowActive))
        {
#if DEBUG
            if (AndroidBenchmarkSession.LoginDrawn && AndroidBenchmarkSession.TakeLogin() is { } request)
            {
                AndroidBenchmarkSession.Mark("login_submitted");
                BeginLogin(request.Account, request.Password);
                return LoginResult.None;
            }
#endif
            var intent = _login.Update(keyboard, lastKeyboard, typed, dt, _context.GraphicsDevice.Viewport);
            if (_login.TextFieldPressed)
            {
                platformInput?.ShowTextInput();
            }
            else if (!_login.TextFieldFocused)
            {
                platformInput?.HideTextInput();
            }

            if (intent == LoginIntent.SubmitLogin)
            {
                BeginLogin(_login.Account.Text, _login.Password.Text);
            }
        }

        return _phase == Phase.Authenticating ? PollLogin() : LoginResult.None;
    }

    private void BeginLogin(string account, string password)
    {
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrEmpty(password))
        {
            _login.Status = "Enter your account and password.";
            return;
        }

        _context.PlatformInput?.HideTextInput();
        _audio.Play(LoginCue.Login);
        _login.Status = "Connecting…";
        _login.InputEnabled = false;
        _phase = Phase.Authenticating;
        _loginCts = new CancellationTokenSource();
        if (_context.Backend.RequiresNewConnection)
        {
            _context.RenewBackend();
        }

        _loginTask = _context.Backend.LoginAsync(account, password,
            _context.Presentation.Requested.Language, _loginCts.Token);
    }

    private LoginResult PollLogin()
    {
        if (_loginTask is not { IsCompleted: true })
        {
            return LoginResult.None;
        }

        var succeeded = _loginTask.IsCompletedSuccessfully && _loginTask.Result.Ok;
#if DEBUG
        AndroidBenchmarkSession.Mark(succeeded ? "login_succeeded" : "failed_login");
        if (!succeeded)
        {
            _ = AndroidBenchmarkSession.TakeCharacter();
        }
#endif
        if (!succeeded)
        {
            _login.Status = _loginTask.IsCompletedSuccessfully
                ? ClientText.Get("Login.Failure." + _loginTask.Result.Failure)
                : ClientText.Get("Login.Unreachable");
            _login.InputEnabled = true;
            _phase = Phase.Login;
        }

        _loginTask = null;
        _loginCts?.Dispose();
        _loginCts = null;
        return succeeded ? LoginResult.Succeeded : LoginResult.None;
    }

    public void Draw(Viewport viewport) => _login.Draw(viewport);

    public void Dispose()
    {
        _context.PlatformInput?.HideTextInput();
        _loginCts?.Cancel();
        _loginCts?.Dispose();
        if (_loginTask is not null)
        {
            _ = ObserveLoginAsync(_loginTask);
        }
    }

    private async Task ObserveLoginAsync(Task<LoginOutcome> login)
    {
        try
        {
            await login;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _context.Log.Error($"[Login] canceled request failed: {ex}");
        }
    }
}
