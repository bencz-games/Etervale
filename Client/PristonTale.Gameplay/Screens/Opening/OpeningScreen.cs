using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using PristonTale.Gameplay.Audio;
using PristonTale.Gameplay.Screens.CharacterSelect;
using PristonTale.Gameplay.Screens.Framework;
using PristonTale.Gameplay.Localization;

namespace PristonTale.Gameplay.Screens.Opening;

public sealed class OpeningScreen : GameScreen
{
    private OpeningCinematic _cinematic;
    private OpeningLoginController _loginController;

    private LoginAudio _audio;
    private KeyboardState _lastKeyboard;
    private string _status;

    private bool _loginRevealed;

    public OpeningScreen(ScreenContext context) : base(context)
    {
    }

    public override string StatusText => _status;

    public override void Enter()
    {
        if (Context.PlatformInput is not null)
        {
            _audio = LoginAudio.Opening(Context.Audio);
            _loginController = new OpeningLoginController(Context, _audio);
            _loginRevealed = true;
            _status = ClientText.Get("Status.Loading");
            return;
        }
        _cinematic = new OpeningCinematic(
            Context.GraphicsDevice,
            Context.Content,
            Context.Log,
            AssetPath,
            Context.AssetRoot,
            Context.Sky,
            Context.Presentation,
            Context.Effects);
        _cinematic.Load();
        _audio = LoginAudio.Opening(Context.Audio);
        _loginController = new OpeningLoginController(Context, _audio);
        _status = ClientText.Format("Status.Opening", _cinematic.StatusSuffix);
    }

    public override void Update(GameTime gameTime)
    {
        var dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
        _audio.Update(dt);

        _cinematic?.Update(gameTime);

        var keyboard = Keyboard.GetState();
        if (Context.Presentation.AwaitingConfirmation)
        {
            _lastKeyboard = keyboard;
            return;
        }

        if (!_loginRevealed)
        {
            var platformInput = Context.PlatformInput;
            var tapped = platformInput is not null && Context.IsWindowActive && Mouse.GetState().LeftButton == ButtonState.Pressed;
            if (AnyKeyPressed(keyboard, _lastKeyboard) || _cinematic?.IsOver == true || tapped)
            {
                _loginRevealed = true;
                if (platformInput is not null)
                {
                    platformInput.Reset();
                    Context.TypedText.Clear();
                }
            }
        }
        else if (_loginController.Update(keyboard, _lastKeyboard, dt) == OpeningLoginController.LoginResult.Succeeded)
        {
            Context.RequestScreen(new CharacterSelectScreen(Context));
        }

        _lastKeyboard = keyboard;
    }

    private static bool AnyKeyPressed(in KeyboardState current, in KeyboardState previous)
    {
        foreach (var key in current.GetPressedKeys())
            if (!previous.IsKeyDown(key))
                return true;
        return false;
    }

    public override void Draw()
    {
        if (_cinematic is null)
        {
            Context.GraphicsDevice.Clear(new Color(16, 36, 70));
        }
        else
        {
            _cinematic.Draw();
        }

        var viewport = Context.GraphicsDevice.Viewport;
        if (!_loginRevealed)
        {
            Context.SpriteBatch.Begin();
            Context.SpriteBatch.End();
        }
        else
        {
            _loginController.Draw(viewport);
        }
    }

    public override void Dispose()
    {
        _loginController?.Dispose();
        _audio?.Dispose();
        _cinematic?.Dispose();
    }
}
