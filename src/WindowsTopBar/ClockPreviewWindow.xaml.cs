using System.Windows;
using System.Windows.Input;

namespace WindowsTopBar;

internal enum NotchPreview { Real, Empty, Left, Normal, Charging, Low, Critical, Both }

public partial class ClockPreviewWindow : Window
{
    private CancellationTokenSource? _playback;
    private double _speed;
    internal event Action<NotchPreview>? PreviewChanged;

    public ClockPreviewWindow() => InitializeComponent();

    internal void UpdateSpeed(double speed)
    {
        _speed = speed;
        Speed.Text = "动画速度  " + MainWindow.SpeedLabel(speed);
    }

    private void SetState(NotchPreview state)
    {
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
    private async void Play_Click(object sender, RoutedEventArgs e) => await PlayAsync(false);
    private async void Sequence_Click(object sender, RoutedEventArgs e) => await PlayAsync(true);

    private async Task PlayAsync(bool sequence)
    {
        _playback?.Cancel();
        using var playback = new CancellationTokenSource();
        _playback = playback;
        try
        {
            SetState(NotchPreview.Empty);
            await Task.Delay(150 + Duration(false), playback.Token);
            if (sequence)
            {
                foreach (var state in new[] { NotchPreview.Left, NotchPreview.Both, NotchPreview.Low, NotchPreview.Left })
                {
                    SetState(state);
                    await Task.Delay(450 + Duration(true), playback.Token);
                }
            }
            else
            {
                SetState(NotchPreview.Both);
                await Task.Delay(2000 + Duration(true), playback.Token);
            }
            SetState(NotchPreview.Empty);
            await Task.Delay(400 + Duration(false), playback.Token);
            SetState(NotchPreview.Real);
        }
        catch (OperationCanceledException) when (playback.IsCancellationRequested) { }
        finally
        {
            if (_playback == playback) _playback = null;
        }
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
