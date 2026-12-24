namespace PristonTale.Engine3D.Diagnostics;

// The garbage collections of each generation and their total pause: Now() is a reading, Since() the activity between two.
public readonly record struct GcActivity(int Gen0, int Gen1, int Gen2, double PauseMs)
{
    public static GcActivity Now() =>
        new(GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalPauseDuration().TotalMilliseconds);

    public GcActivity Since(GcActivity start) => new(Gen0 - start.Gen0, Gen1 - start.Gen1, Gen2 - start.Gen2, PauseMs - start.PauseMs);

    public override string ToString() => $"GC {Gen0}/{Gen1}/{Gen2}, pause {PauseMs:F1} ms";
}
