namespace WindowsTopBar;

// Physical pixels on the primary display. Keep the offset when battery content changes width.
internal sealed class ClockAvoidance
{
    private int? _offset;
    private int? _returnTarget;
    public long? Deadline { get; private set; }
    public string Decision { get; private set; } = "home";
    public ClockMove Move { get; private set; }

    public int Place(int screen, int width, int home, int gap, (int Left, int Right)? panel,
        IReadOnlyList<(int Left, int Right)> windows, long now)
    {
        Move = ClockMove.None;
        var center = (screen - width) / 2;
        var current = _offset is int offset ? center + offset : home;
        bool Fits(int x) => x >= 0 && x + width <= screen &&
            (panel is not { } p || x >= p.Right || x + width <= p.Left);
        bool Blocked(int x) => windows.Any(w => x < w.Right && x + width > w.Left);

        // The app's own panel has priority and must never wait for an external event.
        if (!Fits(current))
        {
            _offset = null;
            Deadline = null;
            current = home;
        }
        var blocked = Blocked(current);
        if (!blocked && current == home)
        {
            Deadline = null;
            Decision = "home";
            _offset = null;
            return current;
        }
        var next = current != home && !Blocked(home) ? home :
            NearestFree(screen, width, gap, panel, windows, blocked ? null : current);
        if (next is not int x)
        {
            Decision = blocked ? "no-room" : "stay-home-blocked";
            Deadline = null;
            return current;
        }

        // A moving obstruction still needs prompt avoidance. Only follow a retreating edge once stable.
        int? returnTarget = blocked ? null : x;
        if (Deadline is null || returnTarget != _returnTarget)
        {
            _returnTarget = returnTarget;
            Deadline = now + (blocked ? 200 : 500);
        }
        if (now < Deadline)
        {
            Decision = blocked ? "confirm-obstruction" : x == home ? "wait-return" : "wait-inward";
            return current;
        }
        Deadline = null;

        Decision = x == home ? "return" : blocked ? "avoid" : "inward";
        Move = x == home ? ClockMove.Return : blocked ? ClockMove.Avoid : ClockMove.Inward;
        _offset = x == home ? null : x - center;
        return x;
    }

    private static int? NearestFree(int screen, int width, int gap, (int Left, int Right)? panel,
        IReadOnlyList<(int Left, int Right)> windows, int? inwardFrom)
    {
        var center = (screen - width) / 2;
        var occupied = windows.Select(w => (Left: w.Left - gap, Right: w.Right + gap)).ToList();
        if (panel is { } p) occupied.Add(p);
        occupied.Sort((a, b) => a.Left.CompareTo(b.Left));
        int? best = null;
        var start = 0;
        void Consider(int end)
        {
            if (end - start < width) return;
            var x = Math.Clamp(center, start, end - width);
            // While safe, approach the center without crossing it or drifting farther away.
            if (inwardFrom is int from && (from < center
                ? x <= from || x > center
                : x >= from || x < center)) return;
            // Gaps are visited left to right, so an exact tie keeps the left one.
            if (best is null || Math.Abs(x - center) < Math.Abs(best.Value - center)) best = x;
        }
        foreach (var obstacle in occupied)
        {
            Consider(Math.Min(screen, obstacle.Left));
            start = Math.Max(start, obstacle.Right);
        }
        Consider(screen);
        return best;
    }
}
