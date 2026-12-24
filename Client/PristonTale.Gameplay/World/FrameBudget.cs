namespace PristonTale.Gameplay.World;

// Per-frame time budgets written for 60 frames a second (the presence drain, the field streaming) scaled with the frame's
// interval, smoothed over about ten frames: the whole budget at 60 FPS or below, down to a quarter of it at 240 FPS, so a
// higher frame rate spends the same share of each second on them instead of the same milliseconds of every frame.
internal sealed class FrameBudget
{
    private const double ReferenceSeconds = 1d / 60d;
    private const double SmallestShare = 0.25;
    private const double Smoothing = 0.1;
    private double _smoothedSeconds = ReferenceSeconds;

    public void Observe(double frameSeconds)
    {
        if (frameSeconds > 0d && double.IsFinite(frameSeconds))
        {
            _smoothedSeconds += (frameSeconds - _smoothedSeconds) * Smoothing;
        }
    }

    // The share of a 60 FPS budget this frame takes, in [0.25, 1].
    public double Share => Math.Clamp(_smoothedSeconds / ReferenceSeconds, SmallestShare, 1d);

    public TimeSpan Of(TimeSpan budget) => budget * Share;

    public double Of(double milliseconds) => milliseconds * Share;
}
