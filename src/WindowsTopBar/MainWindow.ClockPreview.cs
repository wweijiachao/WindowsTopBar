using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace WindowsTopBar;

public partial class MainWindow
{
    private ClockPreviewWindow? _clockPreview;
    private bool _previewingClock;

    internal static string SpeedLabel(double speed) =>
        speed == 0 ? "关闭" : speed.ToString("0.##", CultureInfo.InvariantCulture) + "×";

    private static double ReadClockSpeed(MenuItem item) =>
        double.Parse((string)item.Tag, CultureInfo.InvariantCulture);

    private void ClockSpeed_Click(object sender, RoutedEventArgs e)
    {
        var speed = ReadClockSpeed((MenuItem)sender);
        if (speed == _settings.TopClockAnimationSpeed)
        {
            UpdateThemeMenu();
            return;
        }
        SaveAppearance(_settings with { TopClockAnimationSpeed = speed });
    }

    private void ClockPreview_Click(object sender, RoutedEventArgs e)
    {
        if (_clockPreview is not null)
        {
            _clockPreview.Activate();
            return;
        }

        _clockPreview = new ClockPreviewWindow { Owner = this };
        _clockPreview.PreviewChanged += PreviewClock;
        _clockPreview.Closed += (_, _) =>
        {
            _clockPreview = null;
            PreviewClock(null);
        };
        _clockPreview.UpdateSpeed(_settings.TopClockAnimationSpeed);
        _clockPreview.Show();
    }

    private void PreviewClock(bool? expanded)
    {
        if (_closing || _floatingWindow is null) return;
        _previewingClock = expanded.HasValue;
        if (expanded.HasValue)
            _floatingWindow.SetClockBattery(expanded.Value ? 17 : null, expanded.Value ? BatteryWarning.Low : BatteryWarning.None);
        else
            _floatingWindow.SetClockBattery(_battery?.Percentage, _batteryWarning);
        ApplyLayout();
    }
}
