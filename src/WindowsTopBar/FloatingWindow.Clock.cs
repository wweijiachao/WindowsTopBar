using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace WindowsTopBar;

internal sealed partial class FloatingWindow
{
    private const int ClockWidth = 88;
    private const int ClockBatteryWidth = 144;
    // Reserve both endpoints and spring overshoot on one transparent surface.
    private const int ClockHostWidth = 160;
    private const int ClockHeight = 24;
    private const int ClockGap = 6;
    private const uint SwpHideWindow = 0x0080;
    private readonly DispatcherTimer _pointerTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(50)
    };
    private HwndSource? _clockSource;
    private Rect _clockBounds;
    private int _clockMargin;
    private bool _hideNearPointer;
    private bool _clockFullscreen;
    private bool _clockVisible;
    private long? _restoreAt;
    private static readonly Brush ClockLowBatteryBrush = ClockWarningBrush(255, 180, 84);
    private static readonly Brush ClockCriticalBatteryBrush = ClockWarningBrush(255, 122, 122);
    private ClockFace _clockFace = new("", null, BatteryWarning.None);
    private double _speed = 1;
    private double _bounce = 0.25;
    private ClockSpring _spring;
    private long _started;
    private double _duration;
    private double _startOpacity;
    private bool _expanding;
    private bool _animating;
    private double _scale = 1;

    private sealed record ClockFace(string Time, int? BatteryPercentage, BatteryWarning Warning)
    {
        public bool HasBatteryWarning => BatteryPercentage.HasValue && Warning != BatteryWarning.None;
        public double? Progress { get; init; }
        private double Expansion => Progress ?? (HasBatteryWarning ? 1 : 0);
        public double Width => ClockWidth + (ClockBatteryWidth - ClockWidth) * Math.Clamp(Expansion, -0.12, 1.24);
        public double TimeOffset => -29 * Math.Clamp(Expansion * (1.45 - 0.45 * Expansion), -0.04, 1.04);
        public double? Fade { get; init; }
        public double BatteryOpacity => Fade ?? (HasBatteryWarning ? 1 : 0);
        public double BatteryOffset => BatteryPercentage == 100
            ? 26 + 2 * (1 - BatteryOpacity)
            : 24 + 6 * (1 - BatteryOpacity);

        // Move just the right edge so the two pairs of corner radii stay constant.
        public Geometry Shape
        {
            get
            {
                var width = Width;
                var path = new StreamGeometry();
                using (var context = path.Open())
                {
                    context.BeginFigure(new Point(0, 0), true, true);
                    context.LineTo(new Point(width, 0), false, false);
                    context.QuadraticBezierTo(new Point(width - 8, 0), new Point(width - 8, 8), false, false);
                    context.LineTo(new Point(width - 8, 13), false, false);
                    context.QuadraticBezierTo(new Point(width - 8, 24), new Point(width - 19, 24), false, false);
                    context.LineTo(new Point(19, 24), false, false);
                    context.QuadraticBezierTo(new Point(8, 24), new Point(8, 13), false, false);
                    context.LineTo(new Point(8, 8), false, false);
                    context.QuadraticBezierTo(new Point(8, 0), new Point(0, 0), false, false);
                }
                path.Freeze();
                return path;
            }
        }
        public string BatteryText => BatteryPercentage?.ToString(CultureInfo.InvariantCulture) + "%";
        public double BatteryFillWidth => BatteryPercentage.GetValueOrDefault() * 0.145;
        public Brush BatteryBrush => Warning == BatteryWarning.Critical ? ClockCriticalBatteryBrush : ClockLowBatteryBrush;
    }

    private static Brush ClockWarningBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }

    public void SetClockAnimation(double speed, double bounce)
    {
        if (_speed == speed && _bounce == bounce) return;
        FinishClockAnimation();
        _speed = speed;
        _bounce = bounce;
    }

    public void ConfigureClock(DataTemplate? template, bool hideNearPointer)
    {
        if (template is null)
        {
            RemoveClock();
            return;
        }

        _hideNearPointer = hideNearPointer;
        if (_clockSource is not null) return;
        try
        {
            // No owner: hiding the floating panel on another monitor must not hide the clock.
            _clockSource = new HwndSource(new HwndSourceParameters("WindowsTopBar.Clock", ClockHostWidth, ClockHeight)
            {
                PositionX = 0,
                PositionY = 0,
                WindowStyle = WsPopup,
                ExtendedWindowStyle = WsExToolWindow | WsExNoActivate | WsExTransparent | WsExTopmost,
                UsesPerPixelOpacity = true
            });
            _clockSource.RootVisual = CreateClockPresenter(template, _clockFace);
            _pointerTimer.Tick += CheckClockPointer;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or COMException)
        {
            Trace.TraceWarning("Could not create the top clock: {0}", error.Message);
            RemoveClock();
        }
    }

    private void RemoveClock()
    {
        FinishClockAnimation();
        _pointerTimer.Stop();
        _pointerTimer.Tick -= CheckClockPointer;
        _clockSource?.Dispose();
        _clockSource = null;
        _clockBounds = default;
        _clockVisible = false;
        _restoreAt = null;
    }

    public void SetClockText(string text)
    {
        _clockFace = _clockFace with { Time = text };
        UpdateClockFace();
    }

    public void SetClockBattery(int? percentage, BatteryWarning warning)
    {
        // The clock has no battery content outside a warning.
        if (warning == BatteryWarning.None) percentage = null;
        var expand = percentage.HasValue && warning != BatteryWarning.None;
        if (expand == _expanding)
        {
            if (!expand || (_clockFace.BatteryPercentage == percentage && _clockFace.Warning == warning)) return;
            _clockFace = _clockFace with { BatteryPercentage = percentage, Warning = warning };
            UpdateClockFace();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        _spring = _animating ? SampleClock(now) : new ClockSpring(_expanding ? 1 : 0, 0);
        _startOpacity = _clockFace.BatteryOpacity;
        _expanding = expand;
        // Keep the outgoing percentage and color until the fade has completed.
        if (expand) _clockFace = _clockFace with { BatteryPercentage = percentage, Warning = warning };
        if (!_clockVisible || _speed == 0)
        {
            SettleClock();
            return;
        }
        _started = now;
        _duration = ClockSpring.Duration(expand, _speed);
        if (!_animating) CompositionTarget.Rendering += RenderClock;
        _animating = true;
        RenderClockFrame(_spring.Position, 0);
    }

    private ClockSpring SampleClock(long now) =>
        _spring.Sample(_expanding, SpringTime(Elapsed(now)), SpringDuration, _bounce);

    private double Elapsed(long now) => Stopwatch.GetElapsedTime(_started, now).TotalSeconds;

    // On a normal exit, let the battery fade before the outline begins to contract.
    // A reversal must immediately inherit the motion in flight.
    private double ExitDelay => !_expanding && _spring.Position == 1 && _spring.Velocity == 0 ? _duration * 0.23 : 0;
    private double SpringDuration => _duration - ExitDelay;
    private double SpringTime(double elapsed) => Math.Max(0, elapsed - ExitDelay);

    private void RenderClock(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = Elapsed(now);
        if (elapsed >= _duration)
            FinishClockAnimation();
        else
            RenderClockFrame(SampleClock(now).Position, elapsed / _duration);
    }

    private void RenderClockFrame(double progress, double time)
    {
        var opacity = ClockSpring.Opacity(_expanding, _startOpacity, progress, time);
        _clockFace = _clockFace with { Progress = progress, Fade = opacity };
        UpdateClockFace();
    }

    private void FinishClockAnimation()
    {
        if (!_animating) return;
        CompositionTarget.Rendering -= RenderClock;
        _animating = false;
        SettleClock();
    }

    private void SettleClock()
    {
        _clockFace = _expanding ? _clockFace with { Progress = null, Fade = null }
            : new ClockFace(_clockFace.Time, null, BatteryWarning.None);
        UpdateClockFace();
    }

    // LoadContent alone creates the visual tree without attaching the template triggers.
    private static ContentPresenter CreateClockPresenter(DataTemplate template, ClockFace face) =>
        new() { ContentTemplate = template, Content = face };

    private void UpdateClockFace()
    {
        if (_clockSource?.RootVisual is ContentPresenter presenter) presenter.Content = _clockFace;
    }

    private void PositionClock(FloatingLayout panel)
    {
        if (_clockSource is null) return;
        var monitor = MonitorFromPoint(default, MonitorDefaultToPrimary);
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        var dpi = GetDpiForWindow(_clockSource.Handle);
        if (monitor == 0 || dpi == 0 || !GetMonitorInfoW(monitor, ref info))
        {
            Trace.TraceWarning("Could not measure the primary display for the top clock.");
            return;
        }

        var screen = info.Monitor;
        _scale = dpi / 96d;
        var width = (int)Math.Ceiling(ClockHostWidth * _scale);
        var height = (int)Math.Round(ClockHeight * dpi / 96d);
        _clockMargin = (int)Math.Round(ClockGap * dpi / 96d);
        // Reserve the same collision bounds at both endpoints to avoid a jump near the panel.
        var x = ClockLeft(screen.Right, width, height, _clockMargin, panel);
        if (!SetWindowPos(_clockSource.Handle, 0, x, screen.Top, width, height, SwpNoActivate | SwpNoZOrder))
        {
            Trace.TraceWarning("Could not position the top clock.");
            return;
        }
        _clockBounds = new Rect(x, screen.Top, x + width, screen.Top + height);
        UpdateClockVisibility();
    }

    // The primary display starts at (0, 0). Respect a saved panel position across the center.
    internal static int ClockLeft(int screenWidth, int width, int height, int gap, FloatingLayout panel)
    {
        var center = (screenWidth - width) / 2;
        if (panel.Y >= height || panel.Y + panel.Height <= 0 ||
            panel.X >= center + width || panel.X + panel.Width <= center) return center;

        var left = panel.X - gap - width;
        var right = panel.X + panel.Width + gap;
        return left >= 0 && (right + width > screenWidth || center - left <= right - center)
            ? left : Math.Min(right, screenWidth - width);
    }

    public void SetClockFullscreen(bool hide)
    {
        if (_clockFullscreen == hide) return;
        _clockFullscreen = hide;
        UpdateClockVisibility();
    }

    private void UpdateClockVisibility()
    {
        if (_clockSource is null || _clockBounds == default) return;
        _pointerTimer.IsEnabled = _hideNearPointer && !_clockFullscreen;
        if (_pointerTimer.IsEnabled)
            CheckClockPointer(this, EventArgs.Empty);
        else
        {
            _restoreAt = null;
            ShowClock(!_clockFullscreen);
        }
    }

    private void CheckClockPointer(object? sender, EventArgs e)
    {
        // Keep using the same physical rectangle while the native window is hidden.
        var bounds = _clockBounds;
        var inset = (int)Math.Round((bounds.Right - bounds.Left - _clockFace.Width * _scale) / 2);
        var near = GetCursorPos(out var point) &&
            point.X >= bounds.Left + inset - _clockMargin && point.X < bounds.Right - inset + _clockMargin &&
            point.Y >= bounds.Top && point.Y < bounds.Bottom + _clockMargin;
        _restoreAt = ClockRestoreTime(_restoreAt, near, Environment.TickCount64);
        ShowClock(_restoreAt is null && !_clockFullscreen);
    }

    // null: visible, MaxValue: waiting for the pointer to leave, otherwise a deadline.
    internal static long? ClockRestoreTime(long? restoreAt, bool near, long now)
    {
        if (near) return long.MaxValue;
        if (restoreAt == long.MaxValue) return now + 500;
        return now < restoreAt ? restoreAt : null;
    }

    private void ShowClock(bool visible)
    {
        if (_clockSource is null || visible == _clockVisible) return;
        if (!visible) FinishClockAnimation();
        if (SetWindowPos(_clockSource.Handle, 0, 0, 0, 0, 0,
            SwpNoActivate | SwpNoZOrder | SwpNoMove | SwpNoSize | (visible ? SwpShowWindow : SwpHideWindow)))
            _clockVisible = visible;
        else
            Trace.TraceWarning("Could not change the top clock visibility.");
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetCursorPos(out FloatingPosition point);
}
