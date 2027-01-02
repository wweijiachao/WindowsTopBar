using System.Text.Json;

namespace WindowsTopBar;

internal sealed record CodexUsageWindow(int Remaining, long ResetMilliseconds);

internal sealed record CodexRateLimits(CodexUsageWindow? FiveHour, CodexUsageWindow? Week)
{
    public static CodexRateLimits? Parse(JsonElement result, long utcMilliseconds)
    {
        if (result.ValueKind != JsonValueKind.Object) return null;
        JsonElement bucket;
        if (result.TryGetProperty("rateLimitsByLimitId", out var groups) && groups.ValueKind == JsonValueKind.Object)
        {
            if (!groups.TryGetProperty("codex", out bucket)) return null;
        }
        else if (!result.TryGetProperty("rateLimits", out bucket)) return null;
        if (bucket.ValueKind != JsonValueKind.Object ||
            (bucket.TryGetProperty("limitId", out var id) && id.ValueKind != JsonValueKind.Null &&
                (id.ValueKind != JsonValueKind.String || id.GetString() != "codex"))) return null;

        CodexUsageWindow? hours = null, week = null;
        foreach (var key in new[] { "primary", "secondary" })
        {
            if (!bucket.TryGetProperty(key, out var window) || window.ValueKind != JsonValueKind.Object ||
                !Number(window, "windowDurationMins", out var minutes) || minutes is not (300 or 10080) ||
                !Number(window, "usedPercent", out var used) || used is < 0 or > 100 ||
                !Number(window, "resetsAt", out var reset) || reset <= utcMilliseconds / 1000 ||
                reset > DateTimeOffset.MaxValue.ToUnixTimeSeconds()) continue;
            var value = new CodexUsageWindow(100 - (int)used, reset * 1000);
            if (minutes == 300) hours = value;
            else week = value;
        }
        return hours == null && week == null ? null : new(hours, week);
    }

    private static bool Number(JsonElement element, string key, out long value)
    {
        value = 0;
        return element.TryGetProperty(key, out var number) && number.ValueKind == JsonValueKind.Number &&
            number.TryGetInt64(out value);
    }
}

internal enum QuotaLookup { Cached, Start, Join }

// Request deadlines use elapsed time. Quota resets use the server's absolute UTC timestamps.
internal sealed class CodexQuotaMonitor
{
    private const int MinimumInterval = 5 * 60 * 1000;
    private long _allowedAt;
    private long? _requestedAt;
    private bool _reading;
    private bool _manual;
    private long _cacheUntil;
    private CodexRateLimits? _limits;
    public CodexRateLimits? Limits => _limits;
    private readonly Dictionary<string, (long Reset, bool Critical)> _shown = [];
    private bool _pending;
    private bool _fresh;
    private (int Low, int Critical)? _thresholds;
    private long _hideAt;
    public NotchCodexStatus? Reminder { get; private set; }

    public void Request(long now)
    {
        _pending = true;
        _requestedAt ??= Math.Max(now + 500, _allowedAt);
    }

    public bool TryBegin(long now)
    {
        if (_reading || _requestedAt == null || now < _requestedAt) return false;
        Begin(now);
        return true;
    }

    public QuotaLookup BeginLookup(long now, long utcMilliseconds)
    {
        // Viewing the quota replaces any current warning, without replaying it on exit.
        Reminder = null;
        _fresh = false;
        _pending = false;
        bool Valid(CodexUsageWindow? window) => window == null || window.ResetMilliseconds > utcMilliseconds;
        if (!_reading && _limits != null && now < _cacheUntil &&
            Valid(_limits.FiveHour) && Valid(_limits.Week))
            return QuotaLookup.Cached;

        _manual = true;
        if (_reading) return QuotaLookup.Join;
        Begin(now);
        return QuotaLookup.Start;
    }

    private void Begin(long now)
    {
        _reading = true;
        _requestedAt = null;
        _allowedAt = now + MinimumInterval;
    }

    public void Complete(CodexRateLimits? limits, long now)
    {
        _reading = false;
        _limits = limits;
        _cacheUntil = limits == null ? 0 : now + MinimumInterval;
        if (_manual && limits != null)
        {
            _allowedAt = _cacheUntil;
            if (_requestedAt != null) _requestedAt = Math.Max(_requestedAt.Value, _allowedAt);
        }
        _fresh = !_manual;
        _manual = false;
    }

    public long? NextDeadline(long now, long utcMilliseconds)
    {
        long? next = _reading ? null : _requestedAt;
        if (Reminder != null && (next == null || _hideAt < next)) next = _hideAt;
        void Include(CodexUsageWindow? window)
        {
            if (window == null || window.ResetMilliseconds <= utcMilliseconds) return;
            var deadline = now + (window.ResetMilliseconds - utcMilliseconds);
            if (next == null || deadline < next) next = deadline;
        }
        Include(_limits?.FiveHour);
        Include(_limits?.Week);
        return next;
    }

    public void UpdateReminder(long now, long utcMilliseconds, AppearanceSettings settings, bool busy)
    {
        void ForgetRecovered(string name, CodexUsageWindow? window)
        {
            if (window == null || window.ResetMilliseconds <= utcMilliseconds ||
                window.Remaining > settings.LowCodexQuotaThreshold)
                _shown.Remove(name);
        }
        ForgetRecovered("5h", _limits?.FiveHour);
        ForgetRecovered("week", _limits?.Week);

        if (busy && settings.TopClockEnabled)
        {
            Reminder = null;
            return;
        }
        var thresholds = (settings.LowCodexQuotaThreshold, settings.CriticalCodexQuotaThreshold);
        // A reset alone should never surface a different window while idle.
        var canIntroduce = _fresh || (_thresholds != null && thresholds != _thresholds);
        _thresholds = thresholds;
        _fresh = false;
        var status = Status(utcMilliseconds, settings);
        if (!settings.TopClockEnabled || status?.Quota is not { } quota)
        {
            Reminder = null;
            _pending = false;
            return;
        }

        var window = quota.Window == "5h" ? _limits!.FiveHour! : _limits!.Week!;
        var key = (window.ResetMilliseconds, quota.Critical);
        var repeat = _shown.TryGetValue(quota.Window, out var previous) && previous == key;
        if (_pending || (!repeat && canIntroduce))
        {
            _pending = false;
            _shown[quota.Window] = key;
            _hideAt = now + quota.ReminderMilliseconds(repeat, status.Speed);
            Reminder = status with { ReminderStart = now };
        }
        else if (Reminder?.Quota?.Window != quota.Window || now >= _hideAt)
            Reminder = null;
        else
            Reminder = status with { ReminderStart = Reminder.ReminderStart };
    }

    public NotchCodexStatus? Status(long utcMilliseconds, AppearanceSettings settings)
    {
        int? Remaining(CodexUsageWindow? window) =>
            window?.ResetMilliseconds > utcMilliseconds ? window.Remaining : null;
        var quota = CodexQuota.Select(Remaining(_limits?.FiveHour), Remaining(_limits?.Week),
            settings.LowCodexQuotaThreshold, settings.CriticalCodexQuotaThreshold);
        return quota == null ? null :
            new NotchCodexStatus(CodexGlyph.Quota, quota.Remaining, false, settings.TopClockAnimationSpeed, null) { Quota = quota };
    }
}
