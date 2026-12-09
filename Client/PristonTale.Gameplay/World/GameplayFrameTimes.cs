using System.Diagnostics;

namespace PristonTale.Gameplay.World;

public enum GameplaySection
{
    Scene,
    Presence,
    Skills,
    Hud,
    SceneDraw,
    HudDraw,
    Portrait
}

// The gameplay screen's CPU milliseconds per step, smoothed over about twenty frames, for the render statistics
// (Ctrl+F3). Timing allocates nothing.
public sealed class GameplayFrameTimes
{
    private const double Smoothing = 0.05;
    private readonly double[] _milliseconds = new double[Enum.GetValues<GameplaySection>().Length];

    public static long Begin() => Stopwatch.GetTimestamp();

    public void End(GameplaySection section, long started)
    {
        ref var smoothed = ref _milliseconds[(int)section];
        smoothed += (Stopwatch.GetElapsedTime(started).TotalMilliseconds - smoothed) * Smoothing;
    }

    public double this[GameplaySection section] => _milliseconds[(int)section];
}
