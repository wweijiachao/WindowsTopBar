namespace WindowsTopBar;

internal enum NotchSide { Left = -1, Right = 1 }

// Width is the additional space this component reserves, including its gap.
internal class NotchComponent(string id, NotchSide side, int order, double width, string templateKey)
{
    public string Id { get; } = id;
    public bool PreviewOnly { get; init; }
    protected bool MonotonicFadeIn { get; init; }
    public bool ReserveOnDemand { get; init; }
    public NotchSide Side { get; } = side;
    public int Order { get; } = order;
    public double MaxWidth { get; } = width;
    public virtual double TargetWidth => MaxWidth;
    protected virtual double RevealWidth => TargetWidth;
    public double Width { get; private set; } = width;
    public string TemplateKey { get; } = templateKey;
    public object? Content { get; private set; }
    public bool Visible { get; private set; }
    public bool Animating => _duration > 0;
    public double Opacity { get; private set; }
    public double Offset { get; internal set; }
    public double Expansion => Math.Clamp(_current.Position, -0.12, 1.24);
    public virtual double CenterShift => Width / 2;
    public virtual double EntryOffset => 24 + 6 * (1 - Opacity);
    public double Displacement => CenterShift * Math.Clamp(Expansion * (1.45 - 0.45 * Expansion), -0.04, 1.04);

    private ClockSpring _current;
    private ClockSpring _start;
    private double _started;
    private double _duration;
    private double _delay;
    private double _initialOpacity;
    private double _startWidth;

    internal bool Set(object? content, double now, double speed, double bounce)
    {
        var show = content is not null;
        if (Visible == show && (!show || Equals(Content, content))) return false;

        Advance(now, bounce);
        var previousWidth = TargetWidth;
        // Hold the previous payload during exit, including interrupted exits.
        if (show) Content = content;
        if (Visible == show && TargetWidth == previousWidth) return true;

        // A fresh entry starts at its own size. Retarget a visible label from its current size.
        _startWidth = !Visible && !Animating ? TargetWidth : Width;
        Visible = show;
        _start = _current;
        _initialOpacity = Opacity;
        _started = now;
        _duration = ClockSpring.Duration(show, speed);
        _delay = !show && _start == new ClockSpring(1, 0) ? _duration * 0.23 : 0;
        if (!Animating) Finish();
        return true;
    }

    internal void Advance(double now, double bounce)
    {
        if (!Animating) return;
        var elapsed = Math.Max(0, now - _started);
        if (elapsed >= _duration)
        {
            Finish();
            return;
        }
        _current = _start.Sample(Visible, Math.Max(0, elapsed - _delay), _duration - _delay, bounce);
        var t = elapsed / _duration;
        Width = _startWidth + (TargetWidth - _startWidth) * t * t * (3 - 2 * t);
        // During a resize the previous slot may still be too narrow for the incoming label.
        var revealed = Width < RevealWidth ? _current.Position * Width / RevealWidth : _current.Position;
        var fade = ClockSpring.Opacity(Visible, _initialOpacity, revealed, t);
        // A spring can recoil after the slot is fully visible. Keep the width guard for resizes.
        Opacity = MonotonicFadeIn && Visible && _initialOpacity == 0 ? Math.Max(Opacity, fade) : fade;
    }

    internal void Finish()
    {
        _duration = 0;
        Width = TargetWidth;
        _current = new ClockSpring(Visible ? 1 : 0, 0);
        Opacity = _current.Position;
        if (!Visible) Content = null;
    }
}

internal sealed class NotchLayout
{
    private const double BaseWidth = 88;
    public IReadOnlyList<NotchComponent> Items { get; }
    public int HostWidth { get; }
    public int ReservedWidth { get; private set; }
    public double Width { get; private set; } = BaseWidth;
    public double TargetWidth { get; private set; } = BaseWidth;
    public double TimeOffset { get; private set; }
    public bool Animating => Items.Any(item => item.Animating);

    public NotchLayout(params NotchComponent[] components)
    {
        Items = components.OrderBy(item => item.Order).ToArray();
        // Round each side up so the clock can stay centered on whole pixels at 100% DPI.
        HostWidth = ReserveWidth(components);
        ReservedWidth = CurrentReservation();
    }

    private int CurrentReservation() => Items.Any(item => item.PreviewOnly && item.Visible) ? HostWidth :
        ReserveWidth(Items.Where(item => !item.PreviewOnly && (!item.ReserveOnDemand || item.Visible)));

    private static int ReserveWidth(IEnumerable<NotchComponent> items)
    {
        var expansion = items.Sum(item => item.MaxWidth) * 1.24;
        return (int)BaseWidth + 2 * ((int)Math.Ceiling(expansion / 2) + 1);
    }

    public bool Set(string id, object? content, double now, double speed, double bounce)
    {
        var item = Items.Single(component => component.Id == id);
        var visible = item.Visible;
        if (!item.Set(content, now, speed, bounce)) return false;
        if (visible != item.Visible && (item.PreviewOnly || item.ReserveOnDemand)) ReservedWidth = CurrentReservation();
        Advance(now, bounce);
        return true;
    }

    public void Advance(double now, double bounce)
    {
        foreach (var item in Items) item.Advance(now, bounce);
        Arrange();
    }

    public void Finish()
    {
        foreach (var item in Items) item.Finish();
        Arrange();
    }

    private void Arrange()
    {
        Width = BaseWidth;
        TargetWidth = BaseWidth;
        TimeOffset = 0;
        foreach (var item in Items)
        {
            Width += item.Width * item.Expansion;
            if (item.Visible) TargetWidth += item.TargetWidth;
            TimeOffset -= (int)item.Side * item.Displacement;
        }

        // Order runs from the clock outwards on each side. Cancel the component's
        // own shift so a lone item slides in from its edge as the time moves away.
        double left = 0, right = 0;
        foreach (var item in Items)
        {
            var previous = item.Side == NotchSide.Left ? left : right;
            item.Offset = TimeOffset + (int)item.Side * (item.Displacement + previous + item.EntryOffset);
            var space = item.Width * Math.Clamp(item.Expansion, 0, 1);
            if (item.Side == NotchSide.Left) left += space;
            else right += space;
        }
    }
}
