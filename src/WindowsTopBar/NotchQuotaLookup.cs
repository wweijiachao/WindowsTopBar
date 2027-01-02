using System.Windows.Media.Animation;

namespace WindowsTopBar;

internal enum ResetPreview { Never, Always, LowOnly }
internal enum QuotaTone { Normal, Low, Critical, Unknown }
internal enum QuotaPageMotion { Fade, LeftOutLeftIn, RightOutLeftIn }

// The menu and the preview share the same page layout and playback, separate from warning pulses.
internal sealed record QuotaPage(string Window, string Label, QuotaTone Tone, bool Reset = false)
{
    public static QuotaPage Failed { get; } = new("", "--%", QuotaTone.Unknown);
    private long? ResetAt { get; init; }
    public bool Leaving { get; init; }
    public QuotaPageMotion Motion { get; init; }
    public double Speed { get; init; } = 1;
    public int FadeMilliseconds => Speed == 0 ? 0 : (int)Math.Ceiling(120 / Speed);
    public int EnterMilliseconds => (int)Math.Ceiling(ClockSpring.Duration(true, Speed) * 1000);

    public static QuotaPage[] Sequence(int hours, int week, ResetPreview mode) =>
        Pages("5h", hours, "1小时25分", mode).Concat(Pages("week", week, "2天4小时", mode)).ToArray();

    public static QuotaPage[] ForLookup(CodexRateLimits? limits, long utc, AppearanceSettings settings)
    {
        var result = new List<QuotaPage>();
        foreach (var (name, window) in new[] { ("5h", limits?.FiveHour), ("week", limits?.Week) })
        {
            if (window == null || window.ResetMilliseconds <= utc) continue;
            foreach (var page in Pages(name, window.Remaining, ResetLabel(window.ResetMilliseconds - utc),
                ResetPreview.LowOnly, settings.LowCodexQuotaThreshold, settings.CriticalCodexQuotaThreshold))
                result.Add(page with { ResetAt = window.ResetMilliseconds });
        }
        return result.Count == 0 ? [Failed] : result.ToArray();
    }

    private static IEnumerable<QuotaPage> Pages(string name, int remaining, string reset, ResetPreview mode,
        int low = AppearanceSettings.DefaultLowCodexQuotaThreshold,
        int critical = AppearanceSettings.DefaultCriticalCodexQuotaThreshold)
    {
        var tone = remaining <= critical ? QuotaTone.Critical : remaining <= low ? QuotaTone.Low : QuotaTone.Normal;
        yield return new(name, $"{remaining}%", tone);
        if (mode == ResetPreview.Always || (mode == ResetPreview.LowOnly && tone != QuotaTone.Normal))
            yield return new(name, reset, tone, Reset: true);
    }

    private static string ResetLabel(long remaining)
    {
        var minutes = (remaining + 59_999) / 60_000;
        var hours = minutes / 60;
        if (hours >= 24) return hours % 24 == 0 ? $"{hours / 24}天" : $"{hours / 24}天{hours % 24}小时";
        if (hours == 0) return $"{minutes}分钟";
        return minutes % 60 == 0 ? $"{hours}小时" : $"{hours}小时{minutes % 60}分";
    }

    public static async Task PlayAsync(QuotaPage[] pages, int hold, double speed, QuotaPageMotion motion,
        Action<QuotaPage> show, CancellationToken token)
    {
        for (var i = 0; i < pages.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var page = pages[i] with { Speed = speed, Motion = motion };
            var duration = page.EnterMilliseconds + hold;
            if (page.ResetAt is long reset)
            {
                var remaining = reset - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (remaining <= 0) continue;
                if (page.Reset) page = page with { Label = ResetLabel(remaining) };
                duration = (int)Math.Min(duration, remaining);
            }
            show(page);
            await Task.Delay(duration, token);
            token.ThrowIfCancellationRequested();
            if (i + 1 < pages.Length && page.FadeMilliseconds > 0)
            {
                show(page with { Leaving = true });
                await Task.Delay(page.FadeMilliseconds, token);
            }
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

internal sealed class NotchQuotaLookup : NotchComponent
{
    public NotchQuotaLookup() : base("quotaLookup", NotchSide.Left, 30, 120, "NotchQuotaLookupTemplate")
    {
        ReserveOnDemand = true;
        MonotonicFadeIn = true;
    }

    public override double TargetWidth
    {
        get
        {
            if (Content is not QuotaPage page) return MaxWidth;
            var period = page.Window switch { "5h" => 18, "week" => 32, _ => 0 };
            // Leave room for the clock during entry, including "23小时59分" and "100%".
            var value = page.Reset ? page.Label.Length switch { >= 7 => 88, 6 => 84, _ => 76 }
                : page.Label == "100%" ? 56 : 48;
            return period + value;
        }
    }

    public override double EntryOffset => 24 + 8 * (1 - Opacity);
}
