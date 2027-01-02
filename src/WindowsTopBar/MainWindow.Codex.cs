using System.Windows;
using System.Windows.Threading;

namespace WindowsTopBar;

public partial class MainWindow
{
    private readonly CodexActivity _codexActivity = new();
    private readonly CodexQuotaMonitor _codexQuota = new();
    private readonly DispatcherTimer _codexTimer = new(DispatcherPriority.Background);
    private Task _quotaRead = Task.CompletedTask;
    private CancellationTokenSource? _quotaPlayback;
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
        _codexQuota.Complete(limits, Environment.TickCount64);
        UpdateCodex(null);
    }

    private async void CodexQuota_Click(object sender, RoutedEventArgs e)
    {
        if (_closing || !_settings.TopClockEnabled || _floatingWindow == null) return;
        if (_previewingClock) _clockPreview?.Restore();
        // A new click replaces only playback. The shared read lives until completion or shutdown.
        var previous = _quotaPlayback;
        using var playback = new CancellationTokenSource();
        _quotaPlayback = playback;
        previous?.Cancel();
        var token = playback.Token;
        try
        {
            var lookup = _codexQuota.BeginLookup(Environment.TickCount64, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            if (lookup != QuotaLookup.Cached)
            {
                _floatingWindow.SetNotchContent("quotaLookup", null);
                SetCodexContent(new(CodexGlyph.Working, 1, false, _settings.TopClockAnimationSpeed, null));
                if (lookup == QuotaLookup.Start) _quotaRead = ReadCodexQuotaAsync();
                await _quotaRead.WaitAsync(token);
                token.ThrowIfCancellationRequested();
            }
            SetCodexContent(null);
            var pages = QuotaPage.ForLookup(_codexQuota.Limits, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _settings);
            await QuotaPage.PlayAsync(pages, 1500, _settings.TopClockAnimationSpeed, QuotaPageMotion.RightOutLeftIn,
                page => _floatingWindow.SetNotchContent("quotaLookup", page), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (_quotaPlayback == playback)
            {
                _quotaPlayback = null;
                _floatingWindow.SetNotchContent("quotaLookup", null);
                UpdateCodex(null);
            }
        }
    }

    private void CancelQuotaLookup()
    {
        var playback = _quotaPlayback;
        if (playback == null) return;
        _quotaPlayback = null;
        playback.Cancel();
        if (!_closing) _floatingWindow?.SetNotchContent("quotaLookup", null);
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
        _codexQuota.UpdateReminder(now, utc, _settings,
            _quotaPlayback != null || _codexActivity.Status(_settings.TopClockAnimationSpeed) != null);
        if (_settings.TopClockEnabled)
        {
            if (_codexQuota.TryBegin(now)) _quotaRead = ReadCodexQuotaAsync();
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
        if (!_previewingClock && _quotaPlayback == null) SetCodexContent(LiveCodex);
    }

    private void SetCodexContent(NotchCodexStatus? status)
    {
        _floatingWindow?.SetNotchContent("codex", status);
        _floatingWindow?.SetNotchContent("codexWindow", status?.Quota);
    }
}
