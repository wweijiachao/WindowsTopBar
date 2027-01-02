using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WindowsTopBar;

internal enum NotchPreview { Real, Empty, Left, Normal, Charging, Low, Critical, Both, Codex, Quota }

public partial class ClockPreviewWindow : Window
{
    private CancellationTokenSource? _playback;
    private double _speed;
    internal NotchCodexStatus? Codex { get; private set; }
    internal QuotaPreviewPage? QuotaPage { get; private set; }
    internal bool ShowBattery => WithBattery.IsChecked == true;
    internal event Action<NotchPreview>? PreviewChanged;

    public ClockPreviewWindow()
    {
        MaxHeight = SystemParameters.WorkArea.Height;
        InitializeComponent();
    }

    internal void UpdateSpeed(double speed)
    {
        _speed = speed;
        Speed.Text = "动画速度  " + MainWindow.SpeedLabel(speed);
        if (Codex != null && Codex.Speed != speed) RefreshCodex();
    }

    private void SetState(NotchPreview state)
    {
        Codex = null;
        QuotaPage = null;
        State.Text = state switch
        {
            NotchPreview.Left => "左侧提示",
            NotchPreview.Normal => "普通电量 80%",
            NotchPreview.Charging => "充电中 80%",
            NotchPreview.Low => "低电量 17%",
            NotchPreview.Critical => "严重低电量 5%",
            NotchPreview.Both => "左右同时显示",
            NotchPreview.Empty => "仅显示时钟",
            _ => "真实状态"
        };
        PreviewChanged?.Invoke(state);
    }

    private void SelectState(NotchPreview state)
    {
        _playback?.Cancel();
        SetState(state);
    }

    private void Left_Click(object sender, RoutedEventArgs e) => SelectState(NotchPreview.Left);
    private void Normal_Click(object sender, RoutedEventArgs e) => SelectState(NotchPreview.Normal);
    private void Charging_Click(object sender, RoutedEventArgs e) => SelectState(NotchPreview.Charging);
    private void Low_Click(object sender, RoutedEventArgs e) => SelectState(NotchPreview.Low);
    private void Critical_Click(object sender, RoutedEventArgs e) => SelectState(NotchPreview.Critical);
    private void Both_Click(object sender, RoutedEventArgs e) => SelectState(NotchPreview.Both);
    private void Collapse_Click(object sender, RoutedEventArgs e) => SelectState(NotchPreview.Empty);
    internal void Restore() => SelectState(NotchPreview.Real);
    private void Restore_Click(object sender, RoutedEventArgs e) => Restore();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private async void Play_Click(object sender, RoutedEventArgs e) => await PlayAsync(token => LayoutAsync(false, token));
    private async void Sequence_Click(object sender, RoutedEventArgs e) => await PlayAsync(token => LayoutAsync(true, token));

    private void RefreshCodex()
    {
        if (Codex == null) return;
        Codex = Codex with { Corner = CornerCount.IsChecked == true, Speed = _speed };
        PreviewChanged?.Invoke(NotchPreview.Codex);
    }

    private void ShowCodex(CodexGlyph glyph, int remaining, CodexQuota? quota = null)
    {
        QuotaPage = null;
        Codex = new NotchCodexStatus(glyph, remaining, CornerCount.IsChecked == true, _speed, Codex?.DisplayCount)
            { Quota = quota, ReminderStart = quota == null ? null : Environment.TickCount64 };
        State.Text = glyph switch
        {
            CodexGlyph.Working => $"工作中 · {remaining} 项",
            CodexGlyph.Done => remaining == 0 ? "全部完成" : $"已完成 · 剩余 {remaining} 项",
            CodexGlyph.Stopped => "手动停止",
            CodexGlyph.Failed => "任务失败",
            _ => $"{quota?.Window} 额度剩余 {remaining}%"
        };
        PreviewChanged?.Invoke(NotchPreview.Codex);
    }

    private void CodexStyle_Click(object sender, RoutedEventArgs e)
    {
        if (QuotaPage != null) PreviewChanged?.Invoke(NotchPreview.Quota);
        else if (Codex != null) RefreshCodex();
        else SelectCodex(CodexGlyph.Working, 3);
    }

    private void SelectCodex(CodexGlyph glyph, int value)
    {
        _playback?.Cancel();
        ShowCodex(glyph, value);
    }

    private void Work_Click(object sender, RoutedEventArgs e) =>
        SelectCodex(CodexGlyph.Working, int.Parse((string)((FrameworkElement)sender).Tag));
    private async Task PreviewQuotaAsync(int? fiveHour, int? week)
    {
        if (CodexQuota.Select(fiveHour, week) is not { } quota) return;
        var repeat = Codex?.Quota == quota;
        await PlayAsync(async token =>
        {
            ShowCodex(CodexGlyph.Quota, quota.Remaining, quota);
            await Task.Delay(quota.ReminderMilliseconds(repeat, _speed), token);
            SetState(ShowBattery ? NotchPreview.Low : NotchPreview.Empty);
        });
    }

    private async void FiveHour_Click(object sender, RoutedEventArgs e) => await PreviewQuotaAsync(18, null);
    private async void Week_Click(object sender, RoutedEventArgs e) => await PreviewQuotaAsync(null, 5);
    private async void BothQuotas_Click(object sender, RoutedEventArgs e) => await PreviewQuotaAsync(8, 16);

    private async void Healthy_Click(object sender, RoutedEventArgs e) => await LookupAsync(68, 42);
    private async void LowQuota_Click(object sender, RoutedEventArgs e) => await LookupAsync(68, 15);
    private async void CriticalQuota_Click(object sender, RoutedEventArgs e) => await LookupAsync(68, 8);
    private async void DoubleLow_Click(object sender, RoutedEventArgs e) => await LookupAsync(18, 5);
    private async void Loading_Click(object sender, RoutedEventArgs e) => await LookupAsync(68, 8, loading: true);
    private async void Unavailable_Click(object sender, RoutedEventArgs e) => await LookupAsync(0, 0, loading: true, failed: true);

    private Task LookupAsync(int hours, int week, bool loading = false, bool failed = false) => PlayAsync(async token =>
    {
        var hold = int.Parse((string)((ComboBoxItem)PageDuration.SelectedItem).Tag);
        var mode = Enum.Parse<ResetPreview>((string)((ComboBoxItem)ResetMode.SelectedItem).Tag);
        var motion = SlideRight.IsChecked == true ? QuotaPageMotion.RightOutLeftIn :
            SlideLeft.IsChecked == true ? QuotaPageMotion.LeftOutLeftIn : QuotaPageMotion.Fade;
        if (loading)
        {
            ShowCodex(CodexGlyph.Working, 1);
            State.Text = "模拟查询中…";
            await Task.Delay(Duration(true) + hold, token);
        }

        QuotaPreviewPage[] pages = failed ? [QuotaPreviewPage.Failed] : QuotaPreviewPage.Sequence(hours, week, mode).ToArray();
        Codex = null;
        for (var i = 0; i < pages.Length; i++)
        {
            var page = pages[i] with { Speed = _speed, Motion = motion };
            QuotaPage = page;
            State.Text = failed ? "模拟查询失败" : page.Reset
                ? $"{page.Window} · {page.Label}后重置" : $"{page.Window} · 剩余 {page.Label}";
            PreviewChanged?.Invoke(NotchPreview.Quota);
            await Task.Delay(page.EnterMilliseconds + hold, token);
            if (i + 1 < pages.Length && page.FadeMilliseconds > 0)
            {
                QuotaPage = page with { Leaving = true };
                PreviewChanged?.Invoke(NotchPreview.Quota);
                await Task.Delay(page.FadeMilliseconds, token);
            }
        }
        SetState(NotchPreview.Real);
    });

    private async void Done_Click(object sender, RoutedEventArgs e) => await ResultAsync(CodexGlyph.Done);
    private async void Finish_Click(object sender, RoutedEventArgs e) => await ResultAsync(CodexGlyph.Done, all: true);
    private async void Stop_Click(object sender, RoutedEventArgs e) => await ResultAsync(CodexGlyph.Stopped);
    private async void Fail_Click(object sender, RoutedEventArgs e) => await ResultAsync(CodexGlyph.Failed);

    private Task ResultAsync(CodexGlyph result, bool all = false) => PlayAsync(async token =>
    {
        var count = Codex is { LowQuota: false, Remaining: > 0 } active ? active.Remaining : 0;
        if (count == 0)
        {
            count = !all && result == CodexGlyph.Done ? 3 : 1;
            ShowCodex(CodexGlyph.Working, count);
            await Task.Delay(Duration(true) + 650, token);
        }
        await ShowResultAsync(result, all ? 0 : count - 1, token);
    });

    private async Task ShowResultAsync(CodexGlyph result, int remaining, CancellationToken token)
    {
        ShowCodex(result, remaining);
        await Task.Delay(result == CodexGlyph.Stopped ? NotchCodexStatus.StopMilliseconds : NotchCodexStatus.ResultMilliseconds, token);
        if (remaining > 0) ShowCodex(CodexGlyph.Working, remaining);
        else SetState(ShowBattery ? NotchPreview.Low : NotchPreview.Empty);
    }

    private async void Demo_Click(object sender, RoutedEventArgs e) => await PlayAsync(async token =>
    {
        ShowCodex(CodexGlyph.Working, 3);
        await Task.Delay(Duration(true) + 3200, token);
        await ShowResultAsync(CodexGlyph.Done, 2, token);
        await Task.Delay(1200, token);
        await ShowResultAsync(CodexGlyph.Stopped, 1, token);
        await Task.Delay(1600, token);
        await ShowResultAsync(CodexGlyph.Done, 0, token);
        await Task.Delay(Duration(false) + 400, token);
        SetState(NotchPreview.Real);
    });

    private async Task PlayAsync(Func<CancellationToken, Task> play)
    {
        _playback?.Cancel();
        using var playback = new CancellationTokenSource();
        _playback = playback;
        try
        {
            await play(playback.Token);
        }
        catch (OperationCanceledException) when (playback.IsCancellationRequested) { }
        finally
        {
            if (_playback == playback) _playback = null;
        }
    }

    private async Task LayoutAsync(bool sequence, CancellationToken token)
    {
        SetState(NotchPreview.Empty);
        await Task.Delay(150 + Duration(false), token);
        if (sequence)
        {
            foreach (var state in new[] { NotchPreview.Left, NotchPreview.Both, NotchPreview.Low, NotchPreview.Left })
            {
                SetState(state);
                await Task.Delay(450 + Duration(true), token);
            }
        }
        else
        {
            SetState(NotchPreview.Both);
            await Task.Delay(2000 + Duration(true), token);
        }
        SetState(NotchPreview.Empty);
        await Task.Delay(400 + Duration(false), token);
        SetState(NotchPreview.Real);
    }

    private int Duration(bool expand) => (int)Math.Ceiling(ClockSpring.Duration(expand, _speed) * 1000);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else base.OnKeyDown(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _playback?.Cancel();
        base.OnClosed(e);
    }
}
