using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using PristonTale.Client.Net;
using PristonTale.Engine3D.Diagnostics;
using PristonTale.Engine3D.Rendering;
using PristonTale.Gameplay.Screens.Opening;
using PristonTale.Gameplay.UI.Rendering;
using PristonTale.Gameplay.UI;
using PristonTale.Gameplay.Audio;
using PristonTale.Gameplay.Localization;
using PristonTale.Gameplay.UI.Input;

namespace PristonTale.Gameplay.Screens.Framework;

public sealed class GameClient : IDisposable
{
    private readonly GraphicsDevice _graphicsDevice;
    private readonly ContentManager _content;
    private readonly string _assetRoot;
    private readonly string _serverAddress;

    private SpriteBatch _spriteBatch;
    private IGameBackend _backend;
    private ScreenContext _context;
    private GameScreen _screen;
    private GameScreen _pendingScreen;
    private Task _shutdown;
    private SpriteFont _font;
    private HudAtlas _uiAtlas;
    private HudCursor _cursor;
    private PristonSkyLibrary _sky;
    private PristonTale.Gameplay.Effects.EffectLibrary _effects;
    private PristonAudioLibrary _audio;
    private readonly PresentationSettings _presentation;
    private readonly IClientPlatformInput _platformInput;
    private readonly PristonTale.Gameplay.UI.Widgets.MobileSkillShortcutStore _mobileSkills;
    private DisplayConfirmation _displayConfirmation;

    public GameClient(GraphicsDevice graphicsDevice, ContentManager content, string assetRoot, string serverAddress, PresentationSettings presentation = null,
        IClientPlatformInput platformInput = null, PristonTale.Gameplay.UI.Widgets.MobileSkillShortcutStore mobileSkills = null)
    {
        _platformInput = platformInput;
        _mobileSkills = mobileSkills;
        _graphicsDevice = graphicsDevice;
        _content = content;
        _assetRoot = assetRoot;
        _serverAddress = serverAddress;
        _presentation = presentation ?? new PresentationSettings();
        ClientText.Use(_presentation.Requested.Language);
    }

    public string StatusText
    {
        get
        {
            if (_shutdown is not null)
            {
                return ClientText.Get("Status.SavingAndDisconnecting");
            }

            return _screen?.StatusText ?? ClientText.Get("Status.Loading");
        }
    }

    public void LoadContent()
    {
        var started = Stopwatch.GetTimestamp();
        PristonTale.Engine3D.Rendering.Atmosphere.PristonCloudNoise.Prepare();
        _spriteBatch = new SpriteBatch(_graphicsDevice);
        var font = _content.Load<SpriteFont>("Fonts/UI");
        _font = font;
        _uiAtlas = HudAtlas.LoadBootstrap(_graphicsDevice, _assetRoot, ConsoleClientLog.Instance);
        _cursor = HudCursor.Load(_graphicsDevice, _assetRoot, ConsoleClientLog.Instance);
        _cursor.Show(HudCursorKind.Default);
        var uiReady = Stopwatch.GetTimestamp();
        _sky = PristonSkyLibrary.LoadBootstrap(_graphicsDevice, _assetRoot, ConsoleClientLog.Instance);
        var skyReady = Stopwatch.GetTimestamp();
        _effects = PristonTale.Gameplay.Effects.EffectLibrary.LoadBootstrap(_graphicsDevice, _content, _assetRoot, ConsoleClientLog.Instance);
        var effectsStarted = Stopwatch.GetTimestamp();
        _audio = PristonAudioLibrary.LoadBootstrap(_assetRoot, ConsoleClientLog.Instance);
        _audio.ApplySettings(_presentation.Requested);
        var audioReady = Stopwatch.GetTimestamp();
        _backend = new GameServerConnection(_serverAddress);
        _context = new ScreenContext(
            _graphicsDevice,
            _content,
            _spriteBatch,
            font,
            _assetRoot,
            _backend,
            ConsoleClientLog.Instance,
            RequestScreen,
            _presentation,
            _uiAtlas,
            _sky,
            _effects,
            _audio,
            RenewBackend) { PlatformInput = _platformInput, MobileSkills = _mobileSkills };
        _displayConfirmation = new DisplayConfirmation(_context);
        // First screen: the opening / authentication scene (the login form overlays it next).
        SetScreen(new OpeningScreen(_context));
        var ready = Stopwatch.GetTimestamp();
        ConsoleClientLog.Instance.Info($"[Bootstrap] ui_ms={Stopwatch.GetElapsedTime(started, uiReady).TotalMilliseconds:F1}"
            + $" sky_ms={Stopwatch.GetElapsedTime(uiReady, skyReady).TotalMilliseconds:F1}"
            + $" effects_init_ms={Stopwatch.GetElapsedTime(skyReady, effectsStarted).TotalMilliseconds:F1}"
            + $" audio_ms={Stopwatch.GetElapsedTime(effectsStarted, audioReady).TotalMilliseconds:F1}"
            + $" opening_ms={Stopwatch.GetElapsedTime(audioReady, ready).TotalMilliseconds:F1}"
            + $" total_ms={Stopwatch.GetElapsedTime(started, ready).TotalMilliseconds:F1}"
            + $" atlas_bytes={_uiAtlas.TextureBytes} sky_texture_bytes={_sky.TextureBytes}");
    }

    public bool HandleEscape() => _screen?.HandleEscape() == true;
    public ClientRenderMetrics? RenderMetrics => _screen?.RenderMetrics;

    // The diagnostics overlay (F9, as the original's debug display): the frame timing and the screen's status, drawn at
    // the top left over everything.
    public bool DiagnosticsShown { get; set; }
    public string Diagnostics { get; set; } = string.Empty;

    // A character from the window's text input (the chat line reads it).
    public void TypeCharacter(char value) => _context?.TypedText.Push(value);

    // The server asked the client to save and quit.
    public bool ExitRequested => _context?.ExitRequested == true;

    public void Update(GameTime gameTime, bool isWindowActive = true)
    {
        ClientText.Use(_presentation.Requested.Language);
        _audio?.ApplySettings(_presentation.Requested);
        if (_context is not null)
        {
            _context.IsWindowActive = isWindowActive;
            if (!isWindowActive && _platformInput is not null)
            {
                _context.TypedText.Clear();
            }
        }

        _displayConfirmation?.Update();
        _screen?.Update(gameTime);
        _cursor?.Show(_screen?.Cursor ?? HudCursorKind.Default);
        if (_pendingScreen != null)
        {
            var next = _pendingScreen;
            _pendingScreen = null;
            SetScreen(next);
        }
    }

    public void Draw()
    {
        if (_shutdown is null)
        {
            _screen?.Draw();
#if DEBUG
            if (AndroidBenchmarkSession.Active)
            {
                if (_screen is OpeningScreen)
                {
                    AndroidBenchmarkSession.MarkLoginDraw();
                }
                else if (!AndroidBenchmarkSession.WorldDrawn && _screen is PristonTale.Gameplay.Screens.Gameplay.GameplayScreen && RenderMetrics is not null)
                {
                    AndroidBenchmarkSession.MarkWorldDraw();
                }
            }
#endif
            _displayConfirmation?.Draw();
            DrawDiagnostics();
            return;
        }

        _graphicsDevice.Clear(Color.Black);
        _spriteBatch.Begin();
        _spriteBatch.DrawString(_font, StatusText, new Vector2(24f, 24f), Color.White);
        _spriteBatch.End();
    }

    private void DrawDiagnostics()
    {
        if ((!DiagnosticsShown && !(_presentation.Requested.PerformanceTelemetry && _platformInput is IClientPerformanceSink)) || Diagnostics.Length == 0)
        {
            return;
        }

        var position = new Vector2(8f, 8f);
        var scale = 1f;
        if (_platformInput is not null)
        {
            var viewport = _graphicsDevice.Viewport;
            (position, scale) = MobileDiagnosticsPlacement(viewport.Width, viewport.Height, _font.MeasureString(Diagnostics));
        }
        _spriteBatch.Begin();
        _spriteBatch.DrawString(_font, Diagnostics, position + Vector2.One, Color.Black, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        _spriteBatch.DrawString(_font, Diagnostics, position, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        _spriteBatch.End();
    }

    internal static (Vector2 Position, float Scale) MobileDiagnosticsPlacement(int width, int height, Vector2 textSize)
    {
        var preferredScale = Math.Max(1f, Math.Min(width, height) / 600f);
        var scale = Math.Min(preferredScale, Math.Min(width * 0.8f / Math.Max(1f, textSize.X), height * 0.7f / Math.Max(1f, textSize.Y)));
        return (new Vector2((width - textSize.X * scale) / 2f, height * 0.15f), scale);
    }

    private void RequestScreen(GameScreen next) => _pendingScreen = next;

    private void SetScreen(GameScreen next)
    {
        if (_platformInput is not null)
        {
            _platformInput.Reset();
            _context.TypedText.Clear();
        }

        _screen?.Dispose();
        _screen = next;
        _screen.Enter();
    }

    private void RenewBackend()
    {
        var previous = _backend;
        _backend = new GameServerConnection(_serverAddress);
        _context.ReplaceBackend(_backend);
        _ = Task.Run(() => DisposeBackendAsync(previous));
    }

    private static async Task DisposeBackendAsync(IGameBackend backend)
    {
        try
        {
            await backend.DisposeAsync();
        }
        catch (Exception ex)
        {
            ConsoleClientLog.Instance.Error($"[Client] backend shutdown failed: {ex}");
        }
    }

    public Task BeginShutdown()
    {
        if (_shutdown is not null)
        {
            return _shutdown;
        }

        // GPU resources are released on the game thread. Network/database cleanup runs asynchronously, after the screen's
        // closing work (leaving the world, so the server stores the character) has used the connection.
        _platformInput?.Reset();
        var screen = _screen;
        screen?.Dispose();
        var closing = screen?.Closing ?? Task.CompletedTask;
        _screen = null;
        _pendingScreen = null;
        var backend = _backend;
        _shutdown = backend is null ? closing : Task.Run(async () =>
        {
            try
            {
                await closing;
            }
            finally
            {
                await DisposeBackendAsync(backend);
            }
        });
        if (_mobileSkills is not null)
        {
            _shutdown = Task.WhenAll(_shutdown, _mobileSkills.CompleteAsync());
        }
        return _shutdown;
    }

    public void Dispose()
    {
        _ = BeginShutdown();
        _uiAtlas?.Dispose();
        _cursor?.Dispose();
        _sky?.Dispose();
        _effects?.Dispose();
        _audio?.Dispose();
        _spriteBatch?.Dispose();
    }
}
