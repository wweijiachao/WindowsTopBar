using System.Windows;
using System.Windows.Input;

namespace WindowsTopBar;

public partial class ClockPreviewWindow : Window
{
    private CancellationTokenSource? _playback;
    private double _speed;
    internal event Action<bool?>? PreviewChanged;

    public ClockPreviewWindow() => InitializeComponent();

    internal void UpdateSpeed(double speed)
    {
        _speed = speed;
        Speed.Text = "动画速度  " + MainWindow.SpeedLabel(speed);
    }

    private void SetState(bool? expanded)
    {
        State.Text = expanded switch { true => "模拟低电量 17%", false => "模拟正常电量", null => "真实电量" };
        PreviewChanged?.Invoke(expanded);
    }

    private void SelectState(bool? expanded)
    {
        _playback?.Cancel();
        SetState(expanded);
    }

    private void Expand_Click(object sender, RoutedEventArgs e) => SelectState(true);
    private void Collapse_Click(object sender, RoutedEventArgs e) => SelectState(false);
    private void Restore_Click(object sender, RoutedEventArgs e) => SelectState(null);
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        _playback?.Cancel();
        using var playback = new CancellationTokenSource();
        _playback = playback;
        try
        {
            SetState(false);
            await Task.Delay(150 + Duration(false), playback.Token);
            SetState(true);
            await Task.Delay(2000 + Duration(true), playback.Token);
            SetState(false);
            await Task.Delay(400 + Duration(false), playback.Token);
            SetState(null);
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
