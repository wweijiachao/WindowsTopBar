using System.Windows.Media.Animation;

namespace WindowsTopBar;

internal enum ResetPreview { Never, Always, LowOnly }
internal enum QuotaTone { Normal, Low, Critical, Unknown }
internal enum QuotaPageMotion { Fade, LeftOutLeftIn, RightOutLeftIn }

// Manual lookup samples are independent of the live reminder and its pulse timer.
internal sealed record QuotaPreviewPage(string Window, string Label, QuotaTone Tone, bool Reset = false)
{
    public static QuotaPreviewPage Failed { get; } = new("", "--%", QuotaTone.Unknown);
    public bool Leaving { get; init; }
    public QuotaPageMotion Motion { get; init; }
    public double Speed { get; init; } = 1;
    public int FadeMilliseconds => Speed == 0 ? 0 : (int)Math.Ceiling(120 / Speed);
    public int EnterMilliseconds => (int)Math.Ceiling(ClockSpring.Duration(true, Speed) * 1000);

    public static IEnumerable<QuotaPreviewPage> Sequence(int hours, int week, ResetPreview mode)
    {
        foreach (var (name, remaining, reset) in new[] { ("5h", hours, "1小时25分"), ("week", week, "2天4小时") })
        {
            var tone = remaining switch
            {
                <= AppearanceSettings.DefaultCriticalCodexQuotaThreshold => QuotaTone.Critical,
                <= AppearanceSettings.DefaultLowCodexQuotaThreshold => QuotaTone.Low,
                _ => QuotaTone.Normal
            };
            yield return new(name, $"{remaining}%", tone);
            if (mode == ResetPreview.Always || (mode == ResetPreview.LowOnly && tone != QuotaTone.Normal))
                yield return new(name, reset, tone, Reset: true);
        }
    }

    public DoubleAnimation? Transition() => Leaving ? Tween(1, 0) : Tween(0, 1);

    public DoubleAnimation? Slide()
    {
        if (Motion == QuotaPageMotion.Fade) return null;
        const double distance = 6;
        if (!Leaving) return Tween(-distance, 0);
        return Tween(0, Motion == QuotaPageMotion.RightOutLeftIn ? distance : -distance);
    }

    private DoubleAnimation? Tween(double from, double to)
    {
        if (Speed == 0) return null;
        // Wait for the slot to widen before revealing a longer label.
        return new DoubleAnimation(from, to,
            TimeSpan.FromMilliseconds(Leaving ? FadeMilliseconds : EnterMilliseconds / 2))
        {
            BeginTime = TimeSpan.FromMilliseconds(Leaving ? 0 : EnterMilliseconds / 2),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.HoldEnd
        };
    }
}

internal sealed class NotchQuotaPreview : NotchComponent
{
    public NotchQuotaPreview() : base("quotaPreview", NotchSide.Left, 30, 108, "NotchQuotaPreviewTemplate")
    {
        PreviewOnly = true;
        MonotonicFadeIn = true;
    }

    public override double TargetWidth => Content is QuotaPreviewPage page
        ? (page.Window switch { "5h" => 18, "week" => 32, _ => 0 }) + (page.Reset ? 76 : 48)
        : MaxWidth;

    public override double EntryOffset => 24 + 8 * (1 - Opacity);
}
