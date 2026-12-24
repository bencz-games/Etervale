using PristonTale.Engine3D.Rendering;

namespace PristonTale.Engine3D.Diagnostics;

public readonly record struct ClientRenderMetrics(int Width, int Height, int DrawCalls, int Triangles, int MsaaSamples);

public readonly record struct ClientPerformanceSample(FrameTimingSample Timing, ClientRenderMetrics? Render,
    int Width, int Height, int ScalePercent, int MaxFps, bool VSync, GraphicsQuality Quality, AntiAliasingMode AntiAliasing,
    bool Shadows, bool RealisticSky, int Gen0, int Gen1, int Gen2);

public interface IClientPerformanceSink
{
    void Publish(in ClientPerformanceSample sample);
}

// One game-thread producer and one background consumer. A full buffer drops the newest sample.
public sealed class ClientPerformanceBuffer
{
    private const int Capacity = 16;
    private readonly ClientPerformanceSample[] _items = new ClientPerformanceSample[Capacity];
    private int _read;
    private int _write;

    public bool TryPublish(in ClientPerformanceSample sample)
    {
        var write = _write;
        var next = (write + 1) % Capacity;
        if (next == Volatile.Read(ref _read))
        {
            return false;
        }
        _items[write] = sample;
        Volatile.Write(ref _write, next);
        return true;
    }

    public bool TryRead(out ClientPerformanceSample sample)
    {
        var read = _read;
        if (read == Volatile.Read(ref _write))
        {
            sample = default;
            return false;
        }
        sample = _items[read];
        Volatile.Write(ref _read, (read + 1) % Capacity);
        return true;
    }
}
