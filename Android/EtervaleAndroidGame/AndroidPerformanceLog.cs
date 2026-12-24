using PristonTale.Engine3D.Diagnostics;

namespace EtervaleAndroidGame;

// The game thread publishes only fixed-size values. Formatting and logcat I/O belong to this worker.
internal sealed class AndroidPerformanceLog : IDisposable
{
    private readonly ClientPerformanceBuffer _buffer = new();
    private readonly Task _worker;
    private int _complete;

    public AndroidPerformanceLog() => _worker = Task.Run(RunAsync);

    public void Publish(in ClientPerformanceSample sample) => _buffer.TryPublish(sample);

    private async Task RunAsync()
    {
        do
        {
            while (_buffer.TryRead(out var sample))
            {
                var t = sample.Timing;
                var r = sample.Render;
                // Versioned and numeric-only apart from named enums. No screen text, coordinates, names or credentials.
                var line = FormattableString.Invariant($"v1 fps={t.FramesPerSecond:F3} frame_p50={t.FrameP50Ms:F3} frame_p95={t.FrameP95Ms:F3} frame_p99={t.FrameP99Ms:F3}")
                    + FormattableString.Invariant($" work_p95={t.WorkP95Ms:F3} work_p99={t.WorkP99Ms:F3} present_p95={t.PresentP95Ms:F3} present_p99={t.PresentP99Ms:F3}")
                    + FormattableString.Invariant($" pacing_p95={t.PacingP95Ms:F3} alloc={t.AllocatedBytesPerFrame:F3} over60={t.FramesOver60HzBudget} frames={t.FrameCount}")
                    + FormattableString.Invariant($" width={sample.Width} height={sample.Height} scale={sample.ScalePercent} scene_w={r?.Width ?? -1} scene_h={r?.Height ?? -1}")
                    + FormattableString.Invariant($" draws={r?.DrawCalls ?? -1} tris={r?.Triangles ?? -1} msaa={r?.MsaaSamples ?? -1}")
                    + FormattableString.Invariant($" quality={sample.Quality} aa={sample.AntiAliasing} cap={sample.MaxFps} vsync={(sample.VSync ? 1 : 0)}")
                    + FormattableString.Invariant($" shadows={(sample.Shadows ? 1 : 0)} sky={(sample.RealisticSky ? 1 : 0)} gc0={sample.Gen0} gc1={sample.Gen1} gc2={sample.Gen2}");
                Android.Util.Log.Info("ETERVALE_PERF", line);
            }
            if (Volatile.Read(ref _complete) != 0)
            {
                return;
            }
            await Task.Delay(250).ConfigureAwait(false);
        } while (true);
    }

    public void Dispose()
    {
        // The host disposes after RunHosted returns, never in the game update or draw loop.
        Volatile.Write(ref _complete, 1);
        try
        {
            _worker.GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            ConsoleClientLog.Instance.Error("[Performance] Telemetry worker stopped.", exception);
        }
    }
}
