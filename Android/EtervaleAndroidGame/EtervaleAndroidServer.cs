#nullable enable
#if ETERVALE_LOCAL_SERVER
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PristonTale.Server.Hosting;
using PristonTale.Server.Net;

namespace EtervaleAndroidGame;

internal static class EtervaleAndroidServer
{
    public static async Task<IHost> StartAsync(string privateRoot, string assetsRoot, bool shareLan = false)
    {
        var root = Path.Combine(privateRoot, "local-server");
        Directory.CreateDirectory(root);

        var db = Path.Combine(root, "pristontale.db");

        if (!File.Exists(db))
        {
            throw new FileNotFoundException("Local world database missing", db);
        }

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = root,
            DisableDefaults = true
        });

        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["Database:SqlitePath"] = db,
                ["Database:SaveJournalPath"] = Path.Combine(root, "save-journal"),
                ["Assets:Root"] = assetsRoot,
                ["Assets:AllowMissingTerrain"] = "false",
                ["Assets:RequireImportedCatalog"] = "true",
                ["Network:BindAddress"] = shareLan ? "0.0.0.0" : "127.0.0.1",
                ["Network:Port"] = "10009",
                ["Network:Certificate:Path"] = Path.Combine(root, "server-certificate.pfx")
            });

        var costumes = Path.Combine(assetsRoot, "summit", "costumes.json");
        if (File.Exists(costumes))
            builder.Configuration["Summit:CostumesManifest"] = costumes;

        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new AndroidLoggerProvider());
        builder.Logging.SetMinimumLevel(LogLevel.Information);

        builder.Services.AddSingleton<IHostLifetime, AndroidLifetime>();

        builder.AddPristonServer();

        var host = builder.Build();

        try
        {
            Android.Util.Log.Info("ETERVALE_SERVER", "Starting full server: " + db);

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            await host.StartAsync(timeout.Token);

            var server = host.Services.GetServices<IHostedService>()
                .OfType<GameTcpServer>().Single();

            var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();

            var port = await server.BoundPort.WaitAsync(
                TimeSpan.FromSeconds(20), lifetime.ApplicationStopping);

            Android.Util.Log.Info("ETERVALE_SERVER",
                $"LOCAL_SERVER_READY {(shareLan ? "0.0.0.0" : "127.0.0.1")}:{port}");

            return host;
        }
        catch
        {
            await StopAsync(host);
            throw;
        }
    }

    public static async Task StopAsync(IHost host)
    {
        try
        {
            await host.StopAsync();
            Android.Util.Log.Info("ETERVALE_SERVER", "LOCAL_SERVER_STOPPED");
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("ETERVALE_SERVER", ex.ToString());
        }
        finally
        {
            try
            {
                if (host is IAsyncDisposable asyncDisposable)
                {
                    await asyncDisposable.DisposeAsync();
                }
                else
                {
                    host.Dispose();
                }
            }
            catch (Exception ex)
            {
                Android.Util.Log.Error("ETERVALE_SERVER", ex.ToString());
            }
        }
    }

    private sealed class AndroidLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken token)
            => Task.CompletedTask;

        public Task StopAsync(CancellationToken token)
            => Task.CompletedTask;
    }

    private sealed class AndroidLoggerProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName)
            => new AndroidLogger(categoryName);

        public void Dispose() { }
    }

    private sealed class AndroidLogger(string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel level)
            => level >= LogLevel.Information && level != LogLevel.None;

        public void Log<TState>(LogLevel level, EventId eventId,
            TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level))
            {
                return;
            }

            var message = category + ": " + formatter(state, exception);

            if (exception is not null)
            {
                message += "\\n" + exception;
            }

            if (level >= LogLevel.Error)
            {
                Android.Util.Log.Error("ETERVALE_SERVER", message);
            }
            else
            {
                Android.Util.Log.Info("ETERVALE_SERVER", message);
            }
        }
    }
}
#endif
