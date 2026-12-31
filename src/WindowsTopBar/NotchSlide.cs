namespace WindowsTopBar;

internal enum ClockMove { None, Avoid, Inward, Return }

// Host coordinates in physical pixels. Layout always works with Target, never an intermediate frame.
internal sealed class NotchSlide
{
    private ClockSpring _start;
    private ClockSpring _current;
    private double _started;
    private double _duration;
    private double _bounce;
    private double _limit;
    public int Target { get; private set; }
    public bool Animating => _duration > 0;
    public double Position => _current.Position;

    public void Set(int target, ClockMove move, double now, double speed, double bounce, double clearance)
    {
        if (speed == 0)
        {
            Target = target;
            Finish();
            return;
        }
        if (target == Target)
        {
            // A rescan can tighten the available space without restarting the trajectory.
            _limit = Math.Min(_limit, clearance);
            return;
        }
        Advance(now);
        Target = target;
        if (move == ClockMove.None || Math.Abs(target - Position) < 0.5)
        {
            Finish();
            return;
        }
        _start = new ClockSpring(Position - target, _current.Velocity);
        _started = now;
        _duration = (move switch { ClockMove.Avoid => 0.25, ClockMove.Inward => 0.32, _ => 0.38 }) / speed;
        _bounce = bounce * (move switch { ClockMove.Avoid => 0, ClockMove.Inward => 0.65, _ => 0.9 });
        _limit = clearance;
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

        var (offset, velocity) = _start.Sample(false, elapsed, _duration, _bounce);
        // Ease the residual to zero even for a multi-thousand pixel traverse.
        var t = Math.Clamp(4 * (1 - elapsed / _duration), 0, 1);
        var weight = t * t * (3 - 2 * t);
        velocity = velocity * weight - offset * 24 * t * (1 - t) / _duration;
        offset *= weight;

        // Soften overshoot at the destination and braking distance on a mid-flight reversal.
        var pastTarget = offset * _start.Position < 0;
        var edge = pastTarget ? 0 : _start.Position;
        if (pastTarget || Math.Abs(offset) > Math.Abs(_start.Position))
        {
            var limit = pastTarget ? _limit : Math.Min(12, Math.Abs(_start.Position));
            var fraction = limit > 0 ? Math.Tanh((offset - edge) / limit) : 0;
            offset = edge + limit * fraction;
            velocity = limit > 0 ? velocity * (1 - fraction * fraction) : 0;
        }
        _current = new ClockSpring(Target + offset, velocity);
    }

    public void Finish()
    {
        _duration = 0;
        _current = new ClockSpring(Target, 0);
    }
}
