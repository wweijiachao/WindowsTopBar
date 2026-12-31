namespace WindowsTopBar;

// Physical pixels on the primary display. Keep the offset when battery content changes width.
internal sealed class ClockAvoidance
{
    private int? _offset;
    private bool _returning;
    public long? Deadline { get; private set; }
    public string Decision { get; private set; } = "home";

    public int Place(int screen, int width, int home, int gap, (int Left, int Right)? panel,
        IReadOnlyList<(int Left, int Right)> windows, long now)
    {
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
        var returning = current != home && !Blocked(home);
        if (!blocked && !returning)
        {
            Deadline = null;
            Decision = current == home ? "home" : "stay-home-blocked";
            if (current == home) _offset = null;
            return current;
        }
        var next = returning ? home : NearestFree(screen, width, gap, panel, windows);
        if (next is not int x)
        {
            // No room: wait for a window change rather than polling every 200 ms.
            Decision = "no-room";
            Deadline = null;
            return current;
        }

        // Confirm the condition, not a specific destination that changes on every drag frame.
        var restore = returning && !blocked;
        if (Deadline is null || restore != _returning)
        {
            _returning = restore;
            Deadline = now + (restore ? 500 : 200);
        }
        if (now < Deadline)
        {
            Decision = restore ? "wait-return" : "confirm-obstruction";
            return current;
        }
        Deadline = null;

        Decision = x == home ? "return" : "avoid";
        _offset = x == home ? null : x - center;
        return x;
    }

    private static int? NearestFree(int screen, int width, int gap, (int Left, int Right)? panel,
        IReadOnlyList<(int Left, int Right)> windows)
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
