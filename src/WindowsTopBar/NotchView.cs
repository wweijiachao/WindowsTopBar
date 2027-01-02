using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace WindowsTopBar;

// A single template instance keeps the visuals and their bindings stable between frames.
internal sealed class NotchView
{
    private readonly Grid _surface;
    private readonly Path _shape;
    private readonly TextBlock _time;
    private readonly TranslateTransform _timeShift = new();
    private readonly TranslateTransform _slide = new();
    private readonly ScaleTransform _stretch = new();
    private readonly NotchCodexMotion _codex = new();
    private long? _pulseStart;
    private readonly List<(NotchComponent Item, ContentPresenter View, TranslateTransform Shift)> _views = [];
    public ContentPresenter Root { get; }

    public NotchView(DataTemplate template, NotchLayout layout)
    {
        Root = new ContentPresenter { ContentTemplate = template, Content = layout };
        Root.ApplyTemplate();
        _surface = (Grid)template.FindName("NotchSurface", Root);
        _surface.RenderTransform = _slide;
        _shape = (Path)template.FindName("NotchShape", Root);
        _shape.RenderTransform = _stretch;
        _time = (TextBlock)template.FindName("NotchTime", Root);
        _time.RenderTransform = _timeShift;

        foreach (var item in layout.Items)
        {
            var shift = new TranslateTransform();
            var view = new ContentPresenter
            {
                ContentTemplate = (DataTemplate)_surface.FindResource(item.TemplateKey),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = shift
            };
            _surface.Children.Add(view);
            _views.Add((item, view, shift));
        }
    }

    public void SetReveal(double position)
    {
        _codex.SetShown(position > 0);
        // During overshoot keep the top edge attached and leave text at its native scale.
        var visible = Math.Min(position, 1);
        var stretch = Math.Max(1, position);
        _slide.Y = (visible - 1) * _surface.Height;
        _stretch.ScaleY = stretch;
        _surface.Opacity = Math.Min(1, visible * 4) * (0.7 + 0.3 * visible);
        var shiftY = (stretch - 1) * _surface.Height / 2;
        _timeShift.Y = shiftY;
        foreach (var (_, _, shift) in _views) shift.Y = shiftY;
    }

    public void Update(NotchLayout layout, string time)
    {
        if (_surface.Width != layout.Width)
        {
            _surface.Width = layout.Width;
            _shape.Data = Outline(layout.Width);
        }
        _time.Text = time;
        _timeShift.X = layout.TimeOffset;
        NotchCodexStatus? reminder = null;
        foreach (var (item, view, shift) in _views)
        {
            view.Visibility = item.Content is null ? Visibility.Collapsed : Visibility.Visible;
            if (item is NotchCodex)
            {
                if (item.Visible && item.Content is NotchCodexStatus { LowQuota: true, Speed: > 0 } quota)
                    reminder = quota;
                // Let the number enter from the right without covering the clock.
                view.MaxWidth = item.Width < item.TargetWidth && item.Content is NotchCodexStatus { LowQuota: false }
                    ? item.Width - 4 : double.PositiveInfinity;
            }
            if (view.Content != item.Content)
            {
                var previous = view.Content;
                view.Content = item.Content;
                if (item.Content is not null) view.Measure(new Size(double.PositiveInfinity, 24));
                if (previous is NotchCodexStatus || item.Content is NotchCodexStatus)
                    _codex.SetContent(view, item.Content as NotchCodexStatus);
                if (item.Content is QuotaPreviewPage page)
                {
                    var row = (FrameworkElement)view.ContentTemplate.FindName("QuotaPage", view);
                    // The slot already fades in on entry. Only animate the row between pages.
                    var transition = previous is QuotaPreviewPage ? page.Transition() : null;
                    row.Opacity = transition == null || page.Leaving ? 1 : 0;
                    row.BeginAnimation(UIElement.OpacityProperty, transition);
                    if (transition != null && page.Slide() is { } slide)
                    {
                        var translation = new TranslateTransform();
                        row.RenderTransform = translation;
                        translation.BeginAnimation(TranslateTransform.XProperty, slide);
                    }
                    else row.RenderTransform = Transform.Identity;
                }
            }
            view.Opacity = item.Opacity;
            // Keep wide labels inside the rounded edge when another component moves the time.
            var limit = Math.Max(0, (layout.Width - view.DesiredSize.Width) / 2 - 9);
            shift.X = Math.Clamp(item.Offset, -limit, limit);
        }
        if (_pulseStart == reminder?.ReminderStart) return;
        _pulseStart = reminder?.ReminderStart;
        var pulse = _pulseStart == null ? null : CreateQuotaPulse(reminder!.Speed);
        foreach (var (item, view, _) in _views)
            if (item is NotchCodex or NotchCodexWindow)
                view.BeginAnimation(UIElement.OpacityProperty, pulse);
    }

    internal static DoubleAnimation CreateQuotaPulse(double speed) =>
        new(1, 0.45, TimeSpan.FromMilliseconds(CodexQuota.HalfPulseMilliseconds))
        {
            BeginTime = TimeSpan.FromSeconds(ClockSpring.Duration(true, speed)),
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(CodexQuota.PulseCount),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop
        };

    private static Geometry Outline(double width)
    {
        var path = new StreamGeometry();
        using (var context = path.Open())
        {
            context.BeginFigure(new Point(0, 0), true, true);
            context.LineTo(new Point(width, 0), false, false);
            context.QuadraticBezierTo(new Point(width - 8, 0), new Point(width - 8, 8), false, false);
            context.LineTo(new Point(width - 8, 13), false, false);
            context.QuadraticBezierTo(new Point(width - 8, 24), new Point(width - 19, 24), false, false);
            context.LineTo(new Point(19, 24), false, false);
            context.QuadraticBezierTo(new Point(8, 24), new Point(8, 13), false, false);
            context.LineTo(new Point(8, 8), false, false);
            context.QuadraticBezierTo(new Point(8, 0), new Point(0, 0), false, false);
        }
        path.Freeze();
        return path;
    }
}
