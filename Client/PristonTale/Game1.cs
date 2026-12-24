using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using PristonTale.Display;
using PristonTale.Engine3D.IO;
using PristonTale.Engine3D.Diagnostics;
using PristonTale.Engine3D.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using PristonTale.Gameplay.Screens;
using PristonTale.Gameplay.Screens.Framework;
using PristonTale.Gameplay.UI.Input;
using PristonTale.Gameplay.UI.Widgets;
using PristonTale.Assets;
using PristonTale.Protocol.Transport;
using PristonTale.Engine3D.Numerics;

namespace PristonTale;

public class Game1 : Game
{
    private readonly GraphicsDeviceManager _graphics;
    private GameClient _client;

    private KeyboardState _lastKeyboardState;
    private readonly FrameTiming _timing = new();
    private readonly PresentationSettings _presentation;
    private readonly ClientSettingsStore _settingsStore;
    private readonly string _assetRoot;
    private readonly string _serverAddressOverride;
    private PresentationController _presentationController;
    private Task _shutdown;
    private readonly CancellationToken _shutdownRequested;
    private readonly IClientPlatformInput _platformInput;
    private readonly string _mobileSkillsPath;

    public Game1(string settingsPath = null, string assetRoot = null, bool surfaceOwnedDisplay = false, CancellationToken shutdownRequested = default,
        IClientPlatformInput platformInput = null, string serverAddressOverride = null)
    {
        _platformInput = platformInput;
        _shutdownRequested = shutdownRequested;
        _assetRoot = assetRoot;
        _serverAddressOverride = serverAddressOverride;
        var path = Path.GetFullPath(settingsPath ?? ClientSettingsStore.DefaultPath);
        _settingsStore = new ClientSettingsStore(path, ConsoleClientLog.Instance);
        _mobileSkillsPath = Path.Combine(Path.GetDirectoryName(path)!, "mobile-skill-shortcuts.json");
        _presentation = new PresentationSettings { SurfaceOwnedDisplay = surfaceOwnedDisplay, Requested = _settingsStore.Load() };
        // Native SDL supplies the initial window size. The host, not the saved desktop mode, owns the mobile surface.
        var bounds = surfaceOwnedDisplay ? Window.ClientBounds : default;
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = surfaceOwnedDisplay && bounds.Width > 0 ? bounds.Width : _presentation.Requested.WindowWidth,
            PreferredBackBufferHeight = surfaceOwnedDisplay && bounds.Height > 0 ? bounds.Height : _presentation.Requested.WindowHeight,
            GraphicsProfile = GraphicsProfile.HiDef,
            HardwareModeSwitch = !surfaceOwnedDisplay,
            SynchronizeWithVerticalRetrace = _presentation.VerticalSync,
            // The scene renders into the renderer's multisampled HDR target; the back buffer receives the display
            // transform and the UI only.
            PreferMultiSampling = false
        };
        // A variable presentation step avoids repeating client work before Draw; authority remains at 20 Hz.
        IsFixedTimeStep = false;
        InactiveSleepTime = TimeSpan.Zero;
        TargetElapsedTime = TimeSpan.FromSeconds(1d / FrameTiming.TargetHz);
        Window.AllowUserResizing = true;
        Window.Title = "Etervale";
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
    }

    protected override void LoadContent()
    {
        _presentationController = new PresentationController(_presentation, _settingsStore, _graphics, Window);
        _client = new GameClient(GraphicsDevice, Content, _assetRoot ?? ResolveAssetRoot(), ResolveServerAddress(_serverAddressOverride ?? _presentation.Requested.ServerAddress),
            _presentation, _platformInput,
            _platformInput is null ? null : new MobileSkillShortcutStore(_mobileSkillsPath, ConsoleClientLog.Instance));
        _client.LoadContent();
        Window.TextInput += (_, args) => _client.TypeCharacter(args.Character);
        ConsoleClientLog.Instance.Info($"[Presentation] GPU={GraphicsDevice.Adapter.DeviceName}; CPU vectors {PristonSimd.Width}; "
            + $"variable timestep; VSync={_presentation.VerticalSync}; maxFps={_presentation.Requested.MaxFps} (0=unlimited).");
    }

    // The assets beside the game or in an ancestor folder (AssetFiles.FindAssetsRoot); the game's own folder otherwise, so
    // a missing asset is reported where the files are expected.
    private static string ResolveAssetRoot() => AssetFiles.FindAssetsRoot() ?? Path.Combine(AppContext.BaseDirectory, "assets");

    // The settings' server; an address that does not parse is logged and the client uses the server on this machine.
    private static string ResolveServerAddress(string configured)
    {
        try
        {
            var address = TlsTransport.ParseAddress(configured);
            ConsoleClientLog.Instance.Info($"[Network] Server {address.Host}:{address.Port}.");
            return address.AbsoluteUri;
        }
        catch (ArgumentException exception)
        {
            ConsoleClientLog.Instance.Error($"[Settings] serverAddress: {exception.Message} Using {TlsTransport.LocalAddress}.");
            return TlsTransport.LocalAddress;
        }
    }

    protected override void Update(GameTime gameTime)
    {
        var started = Stopwatch.GetTimestamp();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        if (_shutdownRequested.IsCancellationRequested)
        {
            SuppressDraw();
            if (_shutdown is null)
            {
                Exit();
                return;
            }
        }

        if (_shutdown is not null)
        {
            if (_shutdown.IsCompleted)
            {
                Exit();
            }

            UpdateDiagnostics();
            base.Update(gameTime);
            _timing.RecordUpdate(Stopwatch.GetTimestamp() - started, GC.GetAllocatedBytesForCurrentThread() - allocated);
            return;
        }

        if (_platformInput is not null)
        {
            var parameters = GraphicsDevice.PresentationParameters;
            _platformInput.Advance(IsActive, parameters.BackBufferWidth, parameters.BackBufferHeight);
        }

        var keyboard = Keyboard.GetState();
        var escapePressed = keyboard.IsKeyDown(Keys.Escape) && !_lastKeyboardState.IsKeyDown(Keys.Escape);
        if (_presentation.AwaitingConfirmation)
        {
            _presentation.RevertRequested |= escapePressed;
            _presentation.ConfirmRequested |= keyboard.IsKeyDown(Keys.Enter) && !_lastKeyboardState.IsKeyDown(Keys.Enter);
            escapePressed = false;
        }
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed || escapePressed && !_client.HandleEscape() || _client.ExitRequested)
        {
            Exit();
        }

        if (keyboard.IsKeyDown(Keys.F9) && !_lastKeyboardState.IsKeyDown(Keys.F9))
        {
            _client.DiagnosticsShown = !_client.DiagnosticsShown;
        }

        _client.Update(gameTime, IsActive);
        UpdateDiagnostics();
        _lastKeyboardState = keyboard;
        base.Update(gameTime);
        _timing.RecordUpdate(Stopwatch.GetTimestamp() - started, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }

    // The collections at the last diagnostics sample.
    private GcActivity _gcSampled = GcActivity.Now();

    // The frame timing, the collections since the last sample and the screen's status for the diagnostics F9 shows (the
    // original's debug display); the window title stays the game's name. Sampled only while shown.
    private void UpdateDiagnostics()
    {
        var settings = _presentation.Requested;
        var sink = _platformInput as IClientPerformanceSink;
        var capture = settings.PerformanceTelemetry && sink is not null;
#if DEBUG
        capture |= AndroidBenchmarkSession.Active && sink is not null;
#endif
        if ((!_client.DiagnosticsShown && !capture) || !_timing.TrySample(Stopwatch.GetTimestamp(), out var sample))
        {
            return;
        }
        var gc = GcActivity.Now();
        var collections = gc.Since(_gcSampled);
        _gcSampled = gc;

        if (capture)
        {
            var parameters = GraphicsDevice.PresentationParameters;
            var rendering = _presentation.Rendering;

            sink.Publish(new ClientPerformanceSample(
                sample,
                _client.RenderMetrics,
                parameters.BackBufferWidth,
                parameters.BackBufferHeight,
                rendering.SceneScalePercent,
                settings.FrameLimit(IsActive),
                settings.VerticalSync,
                settings.Quality,
                rendering.AntiAliasing,
                rendering.ShadowsEnabled,
                rendering.RealisticSky,
                GC.CollectionCount(0),
                GC.CollectionCount(1),
                GC.CollectionCount(2)));
        }

        if (!_client.DiagnosticsShown)
        {
            if (capture)
            {
                _client.Diagnostics = FormattableString.Invariant(
                    $"FPS {sample.FramesPerSecond:F0} | frame p95 {sample.FrameP95Ms:F1} ms")
                    + FormattableString.Invariant(
                        $"\nwork {sample.WorkP95Ms:F1} ms | present {sample.PresentP95Ms:F1} ms");
            }

            return;
        }

        var limit = _presentation.Requested.FrameLimit(IsActive);
        var ceiling = limit == 0 ? "unlimited" : limit.ToString();
        _client.Diagnostics = $"FPS {sample.FramesPerSecond:F0} (cap {ceiling}, VSync {(_presentation.VerticalSync ? "on" : "off")})"
            + $"\nframe p95/p99 {sample.FrameP95Ms:F1}/{sample.FrameP99Ms:F1} ms, work {sample.WorkP95Ms:F1} ms, present {sample.PresentP95Ms:F1} ms"
            + $" (frame wait {sample.FrameWaitP95Ms:F1}, image {sample.AcquireP95Ms:F1}, queue {sample.QueuePresentP95Ms:F1}),"
            + $" pacing {sample.PacingP95Ms:F1} ms, {sample.AllocatedBytesPerFrame / 1024:F1} KB/frame, {collections}"
            + $"\n{GraphicsDevice.Viewport.Width}x{GraphicsDevice.Viewport.Height} | {_client.StatusText.Replace(" | ", "\n")}";
    }

    protected override void Draw(GameTime gameTime)
    {
        var started = Stopwatch.GetTimestamp();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        _client.Draw();
        base.Draw(gameTime);
        _timing.RecordDraw(started, Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread() - allocated);
    }

    protected override void OnExiting(object sender, ExitingEventArgs args)
    {
        if (_client is not null)
        {
            if (_shutdown is null)
            {
                _presentationController.CaptureWindowPlacement();
            }

            _shutdown ??= Task.WhenAll(_client.BeginShutdown(), _presentationController.CompleteAsync());
            args.Cancel = !_shutdown.IsCompleted;
        }

        base.OnExiting(sender, args);
    }

    protected override void EndDraw()
    {
        var started = Stopwatch.GetTimestamp();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        base.EndDraw();
        var present = GraphicsDevice.PresentTimings;
        _timing.RecordPresentation(Stopwatch.GetTimestamp() - started, GC.GetAllocatedBytesForCurrentThread() - allocated,
            new PresentParts(present.FenceWait, present.Acquire, present.QueuePresent));
        if (_shutdown is null)
        {
            _presentationController.CaptureWindowSize(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
            _presentationController.UpdateBoundary();
        }

        _timing.RecordPacing(_presentationController.Pace(IsActive));
    }

    // The host's worker also owns cleanup when a graphics failure interrupts Run before normal UnloadContent.
    public void RunHosted()
    {
        try
        {
            Run();
        }
        finally
        {
            if (_client is not null)
            {
                _shutdown ??= Task.WhenAll(_client.BeginShutdown(), _presentationController.CompleteAsync());
                UnloadContent();
            }

            // Outside the game loop and the Android UI thread: finish the pending session work before releasing SDL.
            _shutdown?.GetAwaiter().GetResult();
        }
    }

    protected override void UnloadContent()
    {
        _client?.Dispose();
        _client = null;
        base.UnloadContent();
    }
}
