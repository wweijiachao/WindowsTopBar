using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Xml.Linq;

namespace WindowsTopBar;

internal enum CodexGlyph { Working, Done, Stopped, Failed, Quota }

internal sealed record CodexQuota(string Window, int Remaining, bool Critical)
{
    public const int HalfPulseMilliseconds = 360;
    public const int PulseCount = 3;

    public int ReminderMilliseconds(bool repeat, double speed)
    {
        var hold = Critical ? (repeat ? 10 : 30) : (repeat ? 5 : 15);
        var intro = speed == 0 ? 0 : (int)Math.Ceiling(ClockSpring.Duration(true, speed) * 1000)
            + 2 * PulseCount * HalfPulseMilliseconds;
        return intro + hold * 1000;
    }

    public static CodexQuota? Select(int? fiveHour, int? week,
        int low = AppearanceSettings.DefaultLowCodexQuotaThreshold,
        int critical = AppearanceSettings.DefaultCriticalCodexQuotaThreshold)
    {
        // Percentages are remaining quota. Prefer the shorter window on ties.
        bool Low(int? value) => value >= 0 && value <= low;
        if (fiveHour is int hours && Low(hours) && (!Low(week) || hours <= week))
            return new("5h", hours, hours <= critical);
        return week is int weekly && Low(weekly) ? new("week", weekly, weekly <= critical) : null;
    }
}

internal sealed class NotchCodex : NotchComponent
{
    public NotchCodex() : base("codex", NotchSide.Left, 10, 48, "NotchCodexTemplate")
        => ReserveOnDemand = true;

    // The mark needs 16 DIP plus a gap. Reserve extra space only for the visible count.
    public override double TargetWidth => Content switch
    {
        NotchCodexStatus { LowQuota: false } status => status.DisplayCount switch
        {
            <= 1 => 20,
            <= 9 => status.Corner ? 26 : 32,
            _ => status.Corner ? 30 : 40
        },
        _ => MaxWidth
    };

    // Reveal the count with the growing slot, keeping the rotating mark visible.
    protected override double RevealWidth => TargetWidth == MaxWidth ? MaxWidth : 20;

    // When replacing a task, the period label may already be visible beside the fading meter.
    public override double EntryOffset => Content is NotchCodexStatus { LowQuota: true } ? 24 : base.EntryOffset;
}

internal sealed class NotchCodexWindow : NotchComponent
{
    public NotchCodexWindow() : base("codexWindow", NotchSide.Left, 20, 32, "NotchCodexWindowTemplate")
        => ReserveOnDemand = true;

    // Segoe UI Semibold at 11 DIP needs about 12 DIP for "5h" and 26 DIP for "week", plus the gap.
    public override double TargetWidth => Content is CodexQuota { Window: "5h" } ? 18 : MaxWidth;

    // Anchor the label's right edge to the meter as the notch changes width.
    public override double EntryOffset => base.EntryOffset + 6 * (1 - Opacity) + (TargetWidth - Width) / 2;
}

internal sealed record NotchCodexStatus(CodexGlyph Glyph, int Remaining, bool Corner, double Speed, int? PreviousCount)
{
    public CodexQuota? Quota { get; init; }
    public long? ReminderStart { get; init; }
    public const int ResultMilliseconds = 2000;
    public const int StopMilliseconds = 1200;
    // Keep the label stable through the check, even when changing style mid-transition.
    public int DisplayCount => Glyph == CodexGlyph.Done ? PreviousCount ?? Remaining : Remaining;

    // For the meter, Remaining is a percentage.
    public bool LowQuota => Glyph == CodexGlyph.Quota;
    public bool CriticalQuota => Quota?.Critical == true;
    public string Label => LowQuota ? Remaining.ToString(CultureInfo.InvariantCulture) + "%" :
        DisplayCount <= 1 ? "" : DisplayCount > 9 ? "9+" : DisplayCount.ToString(CultureInfo.InvariantCulture);
    public bool ShowBadge => Corner && !LowQuota && Label.Length > 0;
    public Geometry Mark => Logo.Value;

    private static readonly Lazy<Geometry> Logo = new(() =>
    {
        using var source = typeof(NotchCodexStatus).Assembly.GetManifestResourceStream("CodexMark.xaml")!;
        var mark = Geometry.Parse(XElement.Load(source).Attribute("Data")!.Value);
        mark.Freeze();
        return mark;
    });
}

// Animate only the small glyph. Outer position, clipping and entry opacity belong to the notch.
internal sealed class NotchCodexMotion
{
    private Grid? _glyphs;
    private NotchCodexStatus? _current;
    private RotateTransform? _rotation;
    private readonly ScaleTransform _markScale = new();
    private bool _shown;

    public void SetShown(bool shown)
    {
        if (_shown == shown) return;
        _shown = shown;
        UpdateWorkAnimation();
    }

    public void SetContent(ContentPresenter view, NotchCodexStatus? status)
    {
        if (status == null)
        {
            _current = null;
            UpdateWorkAnimation();
            _glyphs = null;
            _rotation = null;
            return;
        }

        var glyphs = (Grid)view.ContentTemplate.FindName("CodexGlyphs", view);
        if (glyphs != _glyphs)
        {
            _glyphs = glyphs;
            _current = null;
            _rotation = new RotateTransform();
            var mark = (FrameworkElement)view.ContentTemplate.FindName("Working", view);
            mark.RenderTransform = new TransformGroup { Children = { _rotation, _markScale } };
        }

        var previous = _current;
        _current = status;
        var animate = previous != null && _shown && status.Speed > 0;
        // Ease back to center when the last visible count goes away.
        if (animate && status.Label.Length == 0 && view.ActualWidth > view.DesiredSize.Width)
        {
            var shift = new TranslateTransform();
            glyphs.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.XProperty, Tween((view.DesiredSize.Width - view.ActualWidth) / 2, 0, 230));
        }
        else if (!animate || status.Label.Length > 0) glyphs.RenderTransform = Transform.Identity;

        // A second completion needs a fresh hold, but a style change keeps the current one.
        if (previous?.Glyph == status.Glyph && previous.Speed == status.Speed &&
            (status.Glyph != CodexGlyph.Done || previous.Remaining == status.Remaining))
            return;
        UpdateWorkAnimation();
        var shrink = animate && previous?.Glyph == CodexGlyph.Working && status.Glyph != CodexGlyph.Working
            ? Tween(1, 0.72, 150) : null;
        _markScale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        _markScale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        foreach (FrameworkElement part in glyphs.Children)
        {
            var selected = part.Name == status.Glyph.ToString();
            var opacity = part.Opacity;
            part.Opacity = selected ? 1 : 0;
            // Finish the check's fade before replacing its number with the new working count.
            if (part.Name == "Done" && selected && animate && status.Remaining > 0)
                part.BeginAnimation(UIElement.OpacityProperty, CheckOpacity(opacity, status.Speed));
            else
                part.BeginAnimation(UIElement.OpacityProperty, animate && opacity != part.Opacity &&
                    !(part.Name == "Done" && status.Glyph == CodexGlyph.Working)
                    ? Tween(opacity, part.Opacity, selected ? 200 : 150) : null);

            if (part is Path { Name: "Done" } check)
                check.BeginAnimation(Shape.StrokeDashOffsetProperty, animate && selected ? Tween(9, 0, 300) : null);
            if (part.Name == "Working") continue;
            part.RenderTransformOrigin = new Point(0.5, 0.5);
            var scale = new ScaleTransform();
            part.RenderTransform = scale;
            if (!animate || !selected) continue;
            var enter = Tween(0.78, 1, 230);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, enter);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, enter);
        }
    }

    private DoubleAnimation Tween(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds / _current!.Speed))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    private static DoubleAnimationUsingKeyFrames CheckOpacity(double from, double speed)
    {
        var end = NotchCodexStatus.ResultMilliseconds;
        var animation = new DoubleAnimationUsingKeyFrames();
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(from, TimeSpan.Zero));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(200 / speed)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(end - 150 / speed)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.FromMilliseconds(end)));
        return animation;
    }

    private void UpdateWorkAnimation()
    {
        if (_rotation == null) return;
        // Hold the outgoing mark at its current pose while it fades.
        var freeze = _shown && _current is { Glyph: not CodexGlyph.Working, Speed: > 0 };
        _rotation.Angle = freeze ? _rotation.Angle : 0;
        _rotation.BeginAnimation(RotateTransform.AngleProperty, null);
        if (!_shown || _current is not { Glyph: CodexGlyph.Working, Speed: > 0 } status) return;
        _rotation.BeginAnimation(RotateTransform.AngleProperty, CreateRotation(status.Speed));
    }

    internal static DoubleAnimationUsingKeyFrames CreateRotation(double speed)
    {
        var cycle = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromSeconds(2.8),
            SpeedRatio = speed,
            IsCumulative = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        cycle.KeyFrames.Add(new EasingDoubleKeyFrame(60, TimeSpan.FromSeconds(1.2),
            new SineEase { EasingMode = EasingMode.EaseInOut }));
        return cycle;
    }
}
