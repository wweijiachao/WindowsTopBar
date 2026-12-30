namespace WindowsTopBar;

// Position 0 is fully above the screen, 1 is the resting position.
internal sealed class NotchReveal
{
    private ClockSpring _start;
    private ClockSpring _current;
    private double _started;
    private double _duration;
    private double _bounce;

    public bool Shown { get; private set; }
    public bool Animating => _duration > 0;
    public double Position => Math.Clamp(_current.Position, 0, 1.125);

    public void Set(bool show, double now, double speed, double bounce)
    {
        if (speed == 0)
        {
            Shown = show;
            Finish();
            return;
        }
        if (Shown == show) return;

        Advance(now);
        Shown = show;
        _start = _current;
        _started = now;
        _duration = (show ? 0.32 : 0.15) / speed;
        _bounce = bounce;
    }

    public void Advance(double now)
    {
        if (!Animating) return;
        var elapsed = Math.Max(0, now - _started);
        if (elapsed >= _duration)
        {
            Finish();
            return;
        }
        if (Shown)
        {
            _current = _start.Sample(true, elapsed, _duration, _bounce);
            return;
        }

        // A short Hermite exit. Retain momentum when interrupted, then stop above the edge.
        var t = elapsed / _duration;
        var remaining = 1 - t;
        var slope = _start.Velocity * _duration;
        var position = remaining * remaining * (_start.Position * (1 + 2 * t) + slope * t);
        var velocity = remaining * (slope * (1 - 3 * t) - 6 * _start.Position * t) / _duration;
        _current = new ClockSpring(position, velocity);
    }

    public void Finish()
    {
        _duration = 0;
        _current = new ClockSpring(Shown ? 1 : 0, 0);
    }
}
