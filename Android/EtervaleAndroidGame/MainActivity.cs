#nullable enable
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using Android.Widget;
using Microsoft.Xna.Framework;
using PristonTale;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace EtervaleAndroidGame;

[Activity(Label = "Etervale", MainLauncher = true, Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden |
        ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.UiMode)]
public sealed partial class MainActivity : Activity
{
    private const string SdlActivity = "org.libsdl.app.EtervaleSDLActivity";
    private static readonly TimeSpan ActivityTimeout = TimeSpan.FromSeconds(15);
    private static int _gameRunning;
    // MonoGame keeps its graphics thread identity for the life of the process.
    private static readonly Lazy<GameSessionWorker> GameWorker = new(() => new GameSessionWorker());

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LauncherTrace($"launcher.create internetGranted={CheckSelfPermission(Android.Manifest.Permission.Internet) == Android.Content.PM.Permission.Granted}");
        AppContext.SetSwitch("Etervale.Content.ReflectionReaders", false);

        RequestWindowFeature(Android.Views.WindowFeatures.NoTitle);
        ActionBar?.Hide();


        var scroll = new ScrollView(this) { FillViewport = true };

        var column = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical
        };

        int Dp(float value) =>
            (int)(value * Resources!.DisplayMetrics!.Density + .5f);

        var background = Android.Graphics.Color.ParseColor("#10141B");
        var foreground = Android.Graphics.Color.ParseColor("#F1EEE5");
        var gold = Android.Graphics.Color.ParseColor("#D6B477");

        scroll.SetBackgroundColor(background);
        column.SetPadding(Dp(20), Dp(28), Dp(20), Dp(20));

        var title = new TextView(this)
        {
            Text = "ETERVALE",
            TextSize = 32,
            Gravity = Android.Views.GravityFlags.Center
        };

        title.SetTextColor(gold);
        title.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);

        var subtitle = new TextView(this)
        {
            Text = "O teu mundo, a tua aventura.",
            TextSize = 15,
            Gravity = Android.Views.GravityFlags.Center
        };

        subtitle.SetTextColor(foreground);
        subtitle.SetPadding(0, 0, 0, Dp(24));

        column.AddView(title);
        column.AddView(subtitle);

        Button Choice(string name, string description)
        {
            var button = new Button(this)
            {
                Text = name + "\n" + description,
                TextSize = 16,
                Gravity = Android.Views.GravityFlags.CenterVertical
                    | Android.Views.GravityFlags.Start
            };

            button.SetAllCaps(false);
            button.SetTextColor(foreground);
            button.SetPadding(Dp(16), Dp(12), Dp(16), Dp(12));

            var frame = new Android.Graphics.Drawables.GradientDrawable();
            frame.SetColor(Android.Graphics.Color.ParseColor("#202731"));
            frame.SetCornerRadius(Dp(10));
            frame.SetStroke(Dp(1), Android.Graphics.Color.ParseColor("#46505C"));

            button.Background = frame;

            var layout = new LinearLayout.LayoutParams(-1, -2);
            layout.BottomMargin = Dp(10);
            column.AddView(button, layout);

            return button;
        }

        var offline = Choice("Jogar offline",
            "Continuar a aventura no teu próprio mundo.");

        var shareLan = new CheckBox(this)
        {
            Text = "Permitir amigos na rede local"
        };

        shareLan.SetTextColor(foreground);
        shareLan.SetPadding(Dp(8), 0, 0, Dp(12));
        column.AddView(shareLan);

        var multiplayer = Choice("Multijogador local",
            "Entrar no mundo de um amigo por IP.");

        var online = Choice("Jogar online",
            "Conectar a um servidor Etervale.");

        var characters = Choice("Gerir personagens",
            "Importar e exportar — Criar, importar e exportar.");

#if ETERVALE_LOCAL_SERVER
        characters.Click += async (_, _) =>
        {
            LauncherTrace("mode.manage.characters");
            await ManageLocalAccountsAsync();
        };
#endif

        var status = new TextView(this)
        {
            Text = "ETERVALE 1.1 — experimental",
            TextSize = 14
        };

        status.SetTextColor(gold);
        column.AddView(status);

        scroll.AddView(column);
        SetContentView(scroll);
        LauncherTrace("launcher.view.ready");

#if !ETERVALE_LOCAL_SERVER
        offline.Enabled = shareLan.Enabled = characters.Enabled = false;
        status.Text += " — Mundo local e gestão de contas não incluídos nesta compilação.";
#endif

        async Task LaunchAsync(bool local, bool lan, string? endpoint = null)
        {
            LauncherTrace($"launch.request local={local} shareLan={lan} explicitEndpoint={endpoint is not null}");
            if (_accountOperation || Volatile.Read(ref _gameRunning) != 0)
            {
                return;
            }
#if ETERVALE_LOCAL_SERVER
            if (local && !await ChooseLocalAccountAsync())
            {
                return;
            }
#else
            if (local)
            {
                status.Text = "O servidor local não está incluído nesta compilação.";
                return;
            }
#endif
            if (IsFinishing || IsDestroyed || Interlocked.CompareExchange(ref _gameRunning, 1, 0) != 0)
            {
                return;
            }
            offline.Enabled = shareLan.Enabled = false;
            multiplayer.Enabled = online.Enabled = characters.Enabled = false;
#if ETERVALE_LOCAL_SERVER
            Microsoft.Extensions.Hosting.IHost? localHost = null;
#endif
            try
            {
                var privateRoot = FilesDir?.AbsolutePath ?? throw new IOException("Application storage is unavailable.");
                var root = GetExternalFilesDir(null)?.AbsolutePath ?? privateRoot;
                var settingsPath = Path.Combine(root, "client-settings.json");
                var assetRoot = Path.Combine(root, "assets");
                LauncherTrace($"launch.storage assets={Directory.Exists(assetRoot)} settings={File.Exists(settingsPath)} external={root != privateRoot}");
                if (!Directory.Exists(assetRoot))
                {
                    throw new DirectoryNotFoundException(assetRoot);
                }
                var provider = new ApkContentProvider(ApplicationContext?.Assets ?? throw new IOException("APK assets are unavailable."));
#if ETERVALE_LOCAL_SERVER
                if (local)
                {
                    status.Text = "A iniciar servidor local...";
                    LauncherTrace("local.host.start");
                    localHost = await Task.Run(() => EtervaleAndroidServer.StartAsync(privateRoot, assetRoot, lan));
                    LauncherTrace("local.host.ready");
                    if (IsFinishing || IsDestroyed)
                    {
                        throw new System.OperationCanceledException("The launcher closed during local server startup.");
                    }
                    if (lan && !await ShowLanAddressAsync(privateRoot))
                    {
                        status.Text = "Mundo local cancelado.";
                        return;
                    }
                    using var certificate = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(
                        Path.Combine(privateRoot, "local-server", "server-certificate.pfx"), null);
                    var pin = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(certificate.RawData));
                    endpoint = "tcp://127.0.0.1:10009?cert=" + pin;
                }
#endif
                // The selected endpoint is session-only. The ordinary settings and skill profiles remain shared.
                if (endpoint is not null)
                {
                    endpoint = PristonTale.Protocol.Transport.TlsTransport.ParseAddress(endpoint).AbsoluteUri;
                }
                status.Text = "A iniciar Etervale...";
                LauncherTrace("launch.session.start");
                await RunSessionAsync(settingsPath, assetRoot, provider, endpoint);
                LauncherTrace("launch.session.end");
                if (!IsDestroyed)
                {
                    status.Text = "Jogo terminado.";
                }
            }
            catch (Exception exception)
            {
                LauncherFailure("launch.session", exception);
                Log.Error("Etervale", exception.ToString());
                if (!IsDestroyed)
                {
                    status.Text = exception.GetBaseException().Message;
                }
            }
            finally
            {
#if ETERVALE_LOCAL_SERVER
                if (localHost is not null)
                {
                    await EtervaleAndroidServer.StopAsync(localHost);
                }
#endif
                Interlocked.Exchange(ref _gameRunning, 0);
                if (!IsDestroyed)
                {
                    multiplayer.Enabled = online.Enabled = true;
#if ETERVALE_LOCAL_SERVER
                    offline.Enabled = shareLan.Enabled = characters.Enabled = true;
#endif
                }
            }
        }

        void Connect(bool lan)
        {
            LauncherTrace(lan ? "mode.join.lan" : "mode.join.online");
            if (_accountOperation || Volatile.Read(ref _gameRunning) != 0)
            {
                return;
            }
            var root = FilesDir!.AbsolutePath;
            var saved = Path.Combine(root, lan ? "lan-address.txt" : "online-address.txt");
            var previous = File.Exists(saved) ? File.ReadAllText(saved) : "";

            if (!lan && string.IsNullOrWhiteSpace(previous))
            {
                var original = Path.Combine(
                    GetExternalFilesDir(null)?.AbsolutePath ?? root,
                    "client-settings.json");

                if (File.Exists(original))
                {
                    try
                    {
                        using var json = System.Text.Json.JsonDocument.Parse(
                            File.ReadAllBytes(original));

                        if (json.RootElement.TryGetProperty("serverAddress", out var value))
                            previous = value.GetString() ?? "";
                    }
                    catch (System.Text.Json.JsonException) { }
                }
            }

            var form = new LinearLayout(this)
            {
                Orientation = Orientation.Vertical
            };

            form.SetPadding(Dp(20), Dp(12), Dp(20), Dp(12));

            var addressInput = new EditText(this)
            {
                Hint = "IP ou domínio:porta"
            };

            addressInput.SetSingleLine(true);

            var pinInput = new EditText(this)
            {
                Hint = "SHA-256 (64 caracteres)"
            };

            pinInput.SetSingleLine(true);

            var addressLabel = new TextView(this)
            {
                Text = "Endereço do servidor"
            };

            var pinLabel = new TextView(this)
            {
                Text = lan
                    ? "Pin TLS do anfitrião (obrigatório)"
                    : "Pin TLS (se necessário)"
            };

            var message = new TextView(this)
            {
                Text = "Podes colar a ligação completa enviada pelo anfitrião."
            };

            void FillConnection(string value)
            {
                var uri = PristonTale.Protocol.Transport.TlsTransport
                    .ParseAddress(value);

                var policy = PristonTale.Protocol.Transport
                    .ServerCertificatePolicy.FromAddress(uri);

                addressInput.Text = uri.GetLeftPart(UriPartial.Authority);

                pinInput.Text = policy.PinnedSha256 is { } pin
                    ? Convert.ToHexString(pin)
                    : "";
            }

            string ConnectionAddress()
            {
                var uri = PristonTale.Protocol.Transport.TlsTransport
                    .ParseAddress(addressInput.Text ?? "");

                var pin = (pinInput.Text ?? "")
                    .Replace(":", "")
                    .Replace(" ", "")
                    .Trim();

                var original = PristonTale.Protocol.Transport
                    .ServerCertificatePolicy.FromAddress(uri);

                if (pin.Length > 0)
                {
                    if (pin.Length != 64 || !pin.All(char.IsAsciiHexDigit))
                        throw new ArgumentException(
                            "O pin TLS deve ter 64 caracteres hexadecimais.");

                    if (original.PinnedSha256 is { } existing
                        && !Convert.ToHexString(existing)
                            .Equals(pin, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException(
                            "Os dois pins TLS são diferentes.");

                    uri = new UriBuilder(uri)
                    {
                        Query = "cert=" + pin
                    }.Uri;
                }

                var policy = PristonTale.Protocol.Transport
                    .ServerCertificatePolicy.FromAddress(uri);

                if (lan && policy.PinnedSha256 is null)
                    throw new ArgumentException(
                        "Introduz o pin TLS ou cola a ligação do anfitrião.");

                return uri.AbsoluteUri;
            }

            if (!string.IsNullOrWhiteSpace(previous))
            {
                try
                {
                    FillConnection(previous);
                }
                catch (ArgumentException)
                {
                    addressInput.Text = previous;
                }
            }

            var paste = new Button(this)
            {
                Text = "Colar ligação completa"
            };

            paste.SetAllCaps(false);

            paste.Click += (_, _) =>
            {
                try
                {
                    var clipboard = GetSystemService(ClipboardService)
                        as Android.Content.ClipboardManager;

                    var clip = clipboard?.PrimaryClip;

                    var value = clip is not null && clip.ItemCount > 0
                        ? clip.GetItemAt(0)?.CoerceToText(this)?.ToString()
                        : null;

                    if (string.IsNullOrWhiteSpace(value))
                        throw new ArgumentException(
                            "Não existe uma ligação copiada.");

                    FillConnection(value);
                    message.Text = "Ligação importada.";
                }
                catch (Exception ex)
                {
                    message.Text = ex.Message;
                }
            };

            var copy = new Button(this)
            {
                Text = "Copiar ligação"
            };

            copy.SetAllCaps(false);

            copy.Click += (_, _) =>
            {
                try
                {
                    CopyConnection(ConnectionAddress());
                    message.Text = "Ligação copiada.";
                }
                catch (Exception ex)
                {
                    message.Text = ex.Message;
                }
            };

            var play = new Button(this)
            {
                Text = "Jogar"
            };

            play.SetAllCaps(false);

            form.AddView(addressLabel);
            form.AddView(addressInput);
            form.AddView(pinLabel);
            form.AddView(pinInput);
            form.AddView(paste);
            form.AddView(copy);
            form.AddView(message);
            form.AddView(play);

            var formScroll = new ScrollView(this);
            formScroll.AddView(form);

            var builder = new AlertDialog.Builder(this);
            builder.SetTitle(lan ? "Mundo de um amigo" : "Servidor Etervale");
            builder.SetView(formScroll);
            builder.SetNegativeButton("Cancelar", (_, _) => { });

            var dialog = builder.Show();

            play.Click += async (_, _) =>
            {
                try
                {
                    LauncherTrace("remote.address.validate");
                    var endpoint = ConnectionAddress();
                    LauncherTrace("remote.address.valid");



                    play.Enabled = false;
                    dialog?.Dismiss();

                    if (await ChooseRemoteAccountAsync(endpoint))
                    {
                        LauncherTrace("remote.account.accepted");
                        File.WriteAllText(saved, endpoint);
                        LauncherTrace("remote.address.saved");
                        await LaunchAsync(false, false, endpoint);
                    }
                }
                catch (Exception ex)
                {
                    LauncherFailure("remote.connect", ex);
                    message.Text = ex.Message;
                    status.Text = ex.Message;
                }
            };
        }

        offline.Click += async (_, _) =>
            await LaunchAsync(true, shareLan.Checked);

        void OpenConnection(bool lan)
        {
            try { Connect(lan); }
            catch (Exception ex)
            {
                LauncherFailure("remote.dialog", ex);
                status.Text = ex.GetBaseException().Message;
            }
        }

        multiplayer.Click += (_, _) => OpenConnection(true);
        online.Click += (_, _) => OpenConnection(false);
#if DEBUG
        if (Volatile.Read(ref _gameRunning) == 0)
        {
            _ = RunBenchmarkAsync();
        }

        async Task RunBenchmarkAsync()
        {
            var root = FilesDir?.AbsolutePath;
            if (root is null || !PristonTale.Gameplay.Screens.Framework.AndroidBenchmarkSession.LoadOnce(root))
            {
                return;
            }

            try
            {
                var saved = Path.Combine(root, "online-address.txt");
                if (!File.Exists(saved))
                {
                    PristonTale.Gameplay.Screens.Framework.AndroidBenchmarkSession.Mark("failed_endpoint_missing");
                    return;
                }

                await LaunchAsync(false, false, File.ReadAllText(saved));
                PristonTale.Gameplay.Screens.Framework.AndroidBenchmarkSession.Mark("session_ended");
            }
            catch (Exception)
            {
                PristonTale.Gameplay.Screens.Framework.AndroidBenchmarkSession.Mark("failed_launcher");
            }
            finally
            {
                PristonTale.Gameplay.Screens.Framework.AndroidBenchmarkSession.Reset();
            }
        }
#endif

    }

    // Debug-only launcher diagnostics. Do not write credentials, addresses, pins or packet contents.
    [System.Diagnostics.Conditional("DEBUG")]
    private static void LauncherTrace(string stage) => Log.Info("ETERVALE_LAUNCHER", stage);

    [System.Diagnostics.Conditional("DEBUG")]
    private static void LauncherFailure(string stage, Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            var code = current is System.Net.Sockets.SocketException socket
                ? $" socketError={socket.SocketErrorCode} nativeError={socket.NativeErrorCode}"
                : string.Empty;
            Log.Error("ETERVALE_LAUNCHER", $"{stage}: {current.GetType().FullName} hresult=0x{current.HResult:X8}{code}\n{current.StackTrace}");
        }
    }

    private void CopyConnection(string address)
    {
        var clipboard = GetSystemService(ClipboardService)
            as Android.Content.ClipboardManager;

        if (clipboard is null)
            throw new InvalidOperationException(
                "Área de transferência indisponível.");

        clipboard.PrimaryClip =
            ClipData.NewPlainText("Etervale", address);

        Toast.MakeText(this, "Ligação copiada.",
            ToastLength.Short)?.Show();
    }

    private void ShareConnection(string address)
    {
        var intent = new Intent(Intent.ActionSend);
        intent.SetType("text/plain");
        intent.PutExtra(Intent.ExtraText, address);

        var chooser = Intent.CreateChooser(
            intent, "Partilhar mundo Etervale");

        if (chooser is not null)
            StartActivity(chooser);
    }

#if ETERVALE_LOCAL_SERVER
    private Task<bool> ShowLanAddressAsync(string privateRoot)
    {
        using var certificate =
            System.Security.Cryptography.X509Certificates.X509CertificateLoader
                .LoadPkcs12FromFile(
                    Path.Combine(privateRoot, "local-server", "server-certificate.pfx"),
                    null);

        var pin = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(certificate.RawData));

        var addresses = new List<string>();

        try
        {
            foreach (var adapter in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                foreach (var address in adapter.GetIPProperties().UnicastAddresses)
                {
                    var ip = address.Address;

                    if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                        && !System.Net.IPAddress.IsLoopback(ip))
                    {
                        addresses.Add($"tcp://{ip}:10009?cert={pin}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("ETERVALE_SERVER", ex.Message);
        }

        var panel = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical
        };

        panel.SetPadding(24, 16, 24, 16);

        foreach (var address in addresses.Distinct())
        {
            var endpoint = new TextView(this)
            {
                Text = address,
                TextSize = 14
            };

            endpoint.SetTextIsSelectable(true);
            panel.AddView(endpoint);

            var copy = new Button(this)
            {
                Text = "Copiar ligação"
            };

            copy.SetAllCaps(false);
            copy.Click += (_, _) => CopyConnection(address);

            var share = new Button(this)
            {
                Text = "Partilhar ligação"
            };

            share.SetAllCaps(false);
            share.Click += (_, _) => ShareConnection(address);

            panel.AddView(copy);
            panel.AddView(share);
        }

        if (addresses.Count == 0)
        {
            panel.AddView(new TextView(this)
            {
                Text = "Nenhum endereço IPv4 disponível. Liga-te à rede local."
            });
        }

        var scroll = new ScrollView(this);
        scroll.AddView(panel);

        var result = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("Partilhar mundo");
        builder.SetMessage(
            "Escolhe o endereço da tua rede local e partilha a ligação completa.");
        builder.SetView(scroll);
        builder.SetCancelable(false);
        builder.SetNegativeButton("Cancelar",
            (_, _) => result.TrySetResult(false));
        builder.SetPositiveButton("Entrar no mundo",
            (_, _) => result.TrySetResult(true));
        builder.Show();

        return result.Task;
    }
#endif

#nullable restore
    private async Task RunSessionAsync(string settingsPath, string assetRoot, ApkContentProvider provider, string endpoint)
    {
        // Java session operations run on the Android main looper. Only the game runs on the worker.
        if (IsFinishing || IsDestroyed)
        {
            throw new System.OperationCanceledException("The launcher closed before SDL startup.");
        }

        using var activityClass = Java.Lang.Class.ForName(SdlActivity)
            ?? throw new InvalidOperationException("SDL activity class is unavailable.");
        using var stringClass = Java.Lang.Class.ForName("java.lang.String")!;
        using var runnableClass = Java.Lang.Class.ForName("java.lang.Runnable")!;
        using var token = new Java.Lang.String(Guid.NewGuid().ToString("N"));
        using var reserve = activityClass.GetMethod("reserveSession", new[] { stringClass })!;
        using var open = activityClass.GetMethod("sessionOpen", new[] { stringClass })!;
        using var ready = activityClass.GetMethod("surfaceReady", new[] { stringClass })!;
        using var begin = activityClass.GetMethod("beginManagedSession", new[] { stringClass, runnableClass })!;
        using var complete = activityClass.GetMethod("completeSession", new[] { stringClass })!;
        using var shutdown = new CancellationTokenSource();
        using var stop = new Java.Lang.Runnable(shutdown.Cancel);
        if (!CallFlag(reserve, token))
        {
            throw new InvalidOperationException("The previous SDL session has not finished.");
        }

        try
        {
            using var intent = new Intent().SetClassName(PackageName!, SdlActivity);
            intent.PutExtra("etervale.session", token.ToString());
            LauncherTrace("sdl.activity.start");
            StartActivity(intent);
            await WaitForSurfaceAsync(open, ready, token);
            LauncherTrace("sdl.surface.ready");
            if (!CallFlag(begin, token, stop))
            {
                throw new InvalidOperationException("SDL surface is no longer ready.");
            }

            await GameWorker.Value.RunAsync(() =>
            {
                if (shutdown.IsCancellationRequested)
                {
                    return;
                }

                TitleContainer.ContentProvider = provider;
                try
                {
                    LauncherTrace($"game.worker.start managedThread={System.Environment.CurrentManagedThreadId}");
                    using var input = new AndroidClientInput();
                    using var game = new Game1(settingsPath, assetRoot, surfaceOwnedDisplay: true,
                        shutdownRequested: shutdown.Token, platformInput: input, serverAddressOverride: endpoint);
                    LauncherTrace("game.run.start");
                    game.RunHosted();
                    LauncherTrace("game.run.end");
                }
                finally
                {
                    TitleContainer.ContentProvider = null;
                }
            });
        }
        finally
        {
            // No call to nativeQuit or release of the Java reservation before the worker has disposed Game1.
            using var ignored = complete.Invoke(null, new Java.Lang.Object[] { token });
            var started = Stopwatch.GetTimestamp();
            while (CallFlag(open, token))
            {
                if (Stopwatch.GetElapsedTime(started) >= ActivityTimeout)
                {
                    throw new InvalidOperationException("SDL activity has not completed teardown; a new game cannot start yet.");
                }

                await Task.Delay(25);
            }
        }
    }

    private async Task WaitForSurfaceAsync(Java.Lang.Reflect.Method open, Java.Lang.Reflect.Method ready, Java.Lang.String token)
    {
        var started = Stopwatch.GetTimestamp();
        while (!IsFinishing && !IsDestroyed && Stopwatch.GetElapsedTime(started) < ActivityTimeout && CallFlag(open, token))
        {
            if (CallFlag(ready, token))
            {
                return;
            }

            await Task.Delay(25);
        }

        LauncherTrace($"sdl.surface.unavailable finishing={IsFinishing} destroyed={IsDestroyed} reservation={CallFlag(open, token)}");
        throw new InvalidOperationException("SDL activity closed or its surface did not become ready.");
    }

    private static bool CallFlag(Java.Lang.Reflect.Method method, params Java.Lang.Object[] arguments)
    {
        using var result = method.Invoke(null, arguments);
        return result is Java.Lang.Boolean value && value.BooleanValue();
    }
}
