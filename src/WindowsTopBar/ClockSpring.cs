namespace WindowsTopBar;

// Position is measured in units of the full expansion, velocity in units per second.
internal readonly record struct ClockSpring(double Position, double Velocity)
{
    public static double Duration(bool expand, double speed) =>
        speed == 0 ? 0 : (expand ? 0.38 : 0.30) / speed;

    public static double Opacity(bool expand, double initial, double position, double time)
    {
        var delay = expand && initial == 0 ? 0.18 : 0;
        var t = Math.Clamp((time - delay) / 0.36, 0, 1);
        var fade = initial + ((expand ? 1 : 0) - initial) * t * t * (3 - 2 * t);
        // Keep the label out of the rounded edge even during an interrupted transition.
        return Math.Min(fade, Math.Clamp((position - 0.82) / 0.14, 0, 1));
    }

    public ClockSpring Sample(bool expand, double seconds, double duration, double bounce)
    {
        var target = expand ? 1d : 0d;
        if (seconds >= duration) return new(target, 0);
        if (seconds <= 0) return this;

        // Damped harmonic oscillator with a gentler return on collapse.
        var frequency = 10 / duration;
        var decay = frequency * (1 - bounce * (expand ? 1.5 : 1));
        var angular = Math.Sqrt(Math.Max(0, frequency * frequency - decay * decay));
        var distance = Position - target;
        var impulse = Velocity + decay * distance;
        var cosine = Math.Cos(angular * seconds);
        // The limit as angular frequency approaches zero gives critical damping.
        var sine = angular < 1e-6 ? seconds : Math.Sin(angular * seconds) / angular;
        var scale = Math.Exp(-decay * seconds);
        var offset = distance * cosine + impulse * sine;
        var derivative = impulse * cosine - distance * angular * angular * sine;
        return new(target + scale * offset, scale * (derivative - decay * offset));
    }
}
