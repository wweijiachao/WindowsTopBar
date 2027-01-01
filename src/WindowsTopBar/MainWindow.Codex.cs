using System.Windows.Threading;

namespace WindowsTopBar;

public partial class MainWindow
{
    private readonly CodexActivity _codexActivity = new();
    private readonly DispatcherTimer _codexTimer = new(DispatcherPriority.Background);
    private NotchCodexStatus? LiveCodex => _settings.TopClockEnabled
        ? _codexActivity.Status(_settings.TopClockAnimationSpeed) : null;

    private void StartCodex()
    {
        _codexTimer.Tick += CodexTimer_Tick;
        var token = _windowLifetime.Token;
        _ = Task.Run(() => CodexHook.ListenAsync(signal =>
            Dispatcher.InvokeAsync(() => UpdateCodex(signal), DispatcherPriority.Normal, token), token), token);
    }

    private void CodexTimer_Tick(object? sender, EventArgs e) => UpdateCodex(null);

    private void UpdateCodex(CodexSignal? signal)
    {
        if (_closing) return;
        _codexTimer.Stop();
        var now = Environment.TickCount64;
        if (signal != null) _codexActivity.Receive(signal, now);
        _codexActivity.Advance(now);
        if (_codexActivity.NextDeadline is long deadline)
        {
            _codexTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, deadline - now));
            _codexTimer.Start();
        }
        RefreshCodex();
    }

    private void RefreshCodex()
    {
        if (!_previewingClock) _floatingWindow?.SetNotchContent("codex", LiveCodex);
    }
}
