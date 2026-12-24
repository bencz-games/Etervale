namespace PristonTale.Engine3D.Rendering;

// Refreshes at most `rate` times a second of the render clock (milliseconds; a uint that wraps). A refresh may come up to
// half an interval early, so frames on a millisecond clock at the rate itself (16 and 17 ms at 60) refresh every frame;
// the schedule keeps its phase, so the long-run count stays at the rate, and a stall longer than an interval drops the
// refreshes it missed instead of bursting.
internal sealed class FixedRateRefreshScheduler
{
    private const ulong Interval = 1000;

    private uint _lastTimestamp;
    private ulong _elapsedMilliseconds;
    private ulong _nextRefreshUnits;
    private int _rate;
    private bool _clockInitialized;
    private bool _hasRenderedContent;

    public void Invalidate()
    {
        _hasRenderedContent = false;
    }

    public bool ShouldRefresh(uint timestamp, int rate, bool enabled)
    {
        if (rate < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rate));
        }

        AdvanceClock(timestamp);
        if (!enabled)
        {
            _hasRenderedContent = false;
            return false;
        }

        if (rate == 0)
        {
            _rate = 0;
            _hasRenderedContent = true;
            return true;
        }

        if (_rate != rate)
        {
            _rate = rate;
            _hasRenderedContent = false;
        }

        var currentUnits = _elapsedMilliseconds * (ulong)rate;
        if (!_hasRenderedContent)
        {
            _hasRenderedContent = true;
            _nextRefreshUnits = currentUnits + Interval;
            return true;
        }

        if (currentUnits + Interval / 2 < _nextRefreshUnits)
        {
            return false;
        }

        if (currentUnits >= _nextRefreshUnits + Interval)
        {
            _nextRefreshUnits = currentUnits;
        }

        _nextRefreshUnits += Interval;
        return true;
    }

    private void AdvanceClock(uint timestamp)
    {
        if (!_clockInitialized)
        {
            _lastTimestamp = timestamp;
            _clockInitialized = true;
            return;
        }

        _elapsedMilliseconds += unchecked(timestamp - _lastTimestamp);
        _lastTimestamp = timestamp;
    }
}
