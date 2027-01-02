using System.Windows.Threading;

namespace WindowsTopBar;

public partial class MainWindow
{
    private readonly CodexActivity _codexActivity = new();
    private readonly CodexQuotaMonitor _codexQuota = new();
    private readonly DispatcherTimer _codexTimer = new(DispatcherPriority.Background);
    private NotchCodexStatus? LiveCodex => _settings.TopClockEnabled
        ? _codexActivity.Status(_settings.TopClockAnimationSpeed) ?? _codexQuota.Reminder
        : null;

    private void StartCodex()
    {
        _codexActivity.TurnEnded += RequestCodexQuota;
        _codexTimer.Tick += CodexTimer_Tick;
        var token = _windowLifetime.Token;
        _ = Task.Run(() => CodexHook.ListenAsync(signal =>
            Dispatcher.InvokeAsync(() => UpdateCodex(signal), DispatcherPriority.Normal, token), token), token);
    }

    private void RequestCodexQuota(long now)
    {
        if (_settings.TopClockEnabled) _codexQuota.Request(now);
    }

    private async Task ReadCodexQuotaAsync()
    {
        var token = _windowLifetime.Token;
        var limits = await Task.Run(() => CodexRateLimitClient.ReadAsync(token));
        if (_closing) return;
        _codexQuota.Complete(limits);
        UpdateCodex(null);
    }

    private void CodexTimer_Tick(object? sender, EventArgs e) => UpdateCodex(null);

    private void UpdateCodex(CodexSignal? signal)
    {
        if (_closing) return;
        _codexTimer.Stop();
        var now = Environment.TickCount64;
        if (signal != null) _codexActivity.Receive(signal, now);
        _codexActivity.Advance(now);
        var next = _codexActivity.NextDeadline;
        var utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _codexQuota.UpdateReminder(now, utc, _settings, _codexActivity.Status(_settings.TopClockAnimationSpeed) != null);
        if (_settings.TopClockEnabled)
        {
            if (_codexQuota.TryBegin(now)) _ = ReadCodexQuotaAsync();
            var quota = _codexQuota.NextDeadline(now, utc);
            if (next == null || quota < next) next = quota;
        }
        if (next is long deadline)
        {
            _codexTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(deadline - now, 1, int.MaxValue));
            _codexTimer.Start();
        }
        RefreshCodex();
    }

    private void RefreshCodex()
    {
        if (!_previewingClock) SetCodexContent(LiveCodex);
    }

    private void SetCodexContent(NotchCodexStatus? status)
    {
        _floatingWindow?.SetNotchContent("codex", status);
        _floatingWindow?.SetNotchContent("codexWindow", status?.Quota);
    }
}
