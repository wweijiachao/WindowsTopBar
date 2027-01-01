using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace WindowsTopBar;

internal sealed partial class FloatingWindow
{
    private readonly NotchLayout _notch = new(new NotchBattery(),
        new NotchComponent("codex", NotchSide.Left, 10, 48, "NotchCodexTemplate") { ReserveOnDemand = true },
        new NotchCodexWindow(),
        new NotchComponent("preview", NotchSide.Left, 0, 28, "NotchEmojiTemplate") { PreviewOnly = true });
    private NotchView? _notchView;
    private string _clockText = "";
    private const int ClockHeight = 24;
    private const int ClockHostHeight = ClockHeight + 4;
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
    private readonly NotchReveal _reveal = new();
    private readonly NotchSlide _slide = new();
    private int _slideInset;
    private int _slideRight;
    private long? _restoreAt;
    private double _speed = 1;
    private double _bounce = 0.25;
    private bool _animating;
    private double _scale = 1;

    public void SetClockAnimation(double speed, double bounce)
    {
        if (_speed == speed && _bounce == bounce) return;
        FinishClockAnimation();
        _speed = speed;
        _bounce = bounce;
    }

    public void ConfigureClock(DataTemplate? template, bool hideNearPointer, bool avoidTopmost)
    {
        if (template is null)
        {
            RemoveClock();
            return;
        }

        _hideNearPointer = hideNearPointer;
        _avoidTopmost = avoidTopmost;
        if (!avoidTopmost) StopClockWatch();
        if (_clockSource is not null) return;
        try
        {
            // No owner: hiding the floating panel on another monitor must not hide the clock.
            _clockSource = new HwndSource(new HwndSourceParameters("WindowsTopBar.Clock", _notch.HostWidth, ClockHostHeight)
            {
                PositionX = 0,
                PositionY = 0,
                WindowStyle = WsPopup,
                ExtendedWindowStyle = WsExToolWindow | WsExNoActivate | WsExTransparent | WsExTopmost,
                UsesPerPixelOpacity = true
            });
            _notchView = new NotchView(template, _notch);
            _notchView.Update(_notch, _clockText);
            _clockSource.RootVisual = _notchView.Root;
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
        StopClockWatch();
        _reveal.Set(false, 0, 0, 0);
        FinishClockAnimation();
        _pointerTimer.Stop();
        _pointerTimer.Tick -= CheckClockPointer;
        _clockSource?.Dispose();
        _clockSource = null;
        _notchView = null;
        _clockBounds = default;
        _clockVisible = false;
        _restoreAt = null;
    }

    public void SetClockText(string text)
    {
        _clockText = text;
        _notchView?.Update(_notch, text);
    }

    public void SetNotchContent(string id, object? content)
    {
        var previousWidth = _notch.TargetWidth;
        var reservation = _notch.ReservedWidth;
        if (!_notch.Set(id, content, ClockSeconds(), _reveal.Shown ? _speed : 0, _bounce)) return;
        if (reservation != _notch.ReservedWidth || (previousWidth != _notch.TargetWidth && _avoidance is not null))
            PositionClock(_clockPanel);
        UpdateClockFrame();
    }

    private static double ClockSeconds() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private void RenderClock(object? sender, EventArgs e)
    {
        var now = ClockSeconds();
        if (_slide.Animating)
        {
            _slide.Advance(now);
            PositionSlideFrame();
        }
        if (!_notch.Animating && !_reveal.Animating)
        {
            UpdateClockRendering();
            return;
        }
        _notch.Advance(now, _bounce);
        _reveal.Advance(now);
        UpdateClockFrame();
    }

    private void FinishClockAnimation()
    {
        if (!_animating) return;
        _notch.Finish();
        _reveal.Finish();
        FinishSlide();
        UpdateClockFrame();
    }

    private void UpdateClockFrame()
    {
        var visible = _reveal.Shown || _reveal.Animating;
        if (!visible && _notch.Animating) _notch.Finish();
        _notchView?.Update(_notch, _clockText);
        _notchView?.SetReveal(_reveal.Position);
        ShowClock(visible);
        if (!visible) FinishSlide();
        UpdateClockRendering();
    }

    private void UpdateClockRendering()
    {
        var active = _notch.Animating || _reveal.Animating || _slide.Animating;
        if (_animating == active) return;
        if (active) CompositionTarget.Rendering += RenderClock;
        else CompositionTarget.Rendering -= RenderClock;
        _animating = active;
    }

    private void PositionClock(FloatingLayout panel, bool scan = false)
    {
        if (_clockSource is null) return;
        _clockPanel = panel;
        var monitor = MonitorFromPoint(default, MonitorDefaultToPrimary);
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        var dpi = GetDpiForWindow(_clockSource.Handle);
        if (monitor == 0 || dpi == 0 || !GetMonitorInfoW(monitor, ref info))
        {
            _clockLog?.Write("monitor measurement failed");
            Trace.TraceWarning("Could not measure the primary display for the top clock.");
            return;
        }

        var screen = info.Monitor;
        _scale = dpi / 96d;
        var width = (int)Math.Ceiling(_notch.HostWidth * _scale);
        var height = (int)Math.Round(ClockHeight * dpi / 96d);
        _clockMargin = (int)Math.Round(ClockGap * dpi / 96d);
        // A hidden preview slot must not push the real clock away from the saved hub.
        var reservation = _notch.ReservedWidth;
        var collisionWidth = (int)Math.Ceiling(reservation * _scale);
        var left = ClockLeft(screen.Right, collisionWidth, height, _clockMargin, panel);
        if (_avoidTopmost && !_clockFullscreen)
            left = AvoidTopmost(screen, height, collisionWidth, left, scan);
        var x = left - (width - collisionWidth) / 2;
        var hostHeight = (int)Math.Ceiling(ClockHostHeight * _scale);
        var initial = _clockBounds == default;
        var canSlide = !initial && _avoidance is not null && _clockVisible && !_clockFullscreen &&
            _clockBounds.Right - _clockBounds.Left == width && _clockBounds.Bottom == height &&
            _slideRight == screen.Right;
        _slideRight = screen.Right;
        _slideInset = (int)Math.Floor((width - _notch.TargetWidth * _scale) / 2);
        var clearance = canSlide && (_slide.Animating || _avoidance!.Move != ClockMove.None)
            ? SlideClearance(x + _slideInset, x + width - _slideInset, height) : 0;
        _slide.Set(x, _avoidance?.Move ?? ClockMove.None, ClockSeconds(), canSlide ? _speed : 0, _bounce, clearance);
        UpdateClockRendering();
        if (!_slide.Animating && (!scan || _clockBounds != new Rect(x, screen.Top, x + width, screen.Top + height)) &&
            !PlaceClockHost(x, width, height, hostHeight)) return;
        if (!scan || initial) UpdateClockVisibility(initial);
    }

    private int SlideClearance(int left, int right, int height)
    {
        var limit = Math.Min((int)Math.Round(6 * _scale), Math.Min(left, _slideRight - right));
        void Restrict(int start, int end) => limit = Math.Min(limit, Math.Max(left - end, start - right));
        foreach (var w in _occupied) Restrict(w.Left, w.Right);
        if (_clockPanel.Y < height && _clockPanel.Y + _clockPanel.Height > 0)
            Restrict(_clockPanel.X, _clockPanel.X + _clockPanel.Width);
        return Math.Max(0, limit);
    }

    private void FinishSlide()
    {
        if (!_slide.Animating) return;
        _slide.Finish();
        PositionSlideFrame();
    }

    private void PositionSlideFrame()
    {
        var width = _clockBounds.Right - _clockBounds.Left;
        var x = Math.Clamp((int)Math.Round(_slide.Position), -_slideInset,
            Math.Max(-_slideInset, _slideRight - width + _slideInset));
        if (x == _clockBounds.Left && _slide.Animating) return;
        if (!PlaceClockHost(x, width, _clockBounds.Bottom, 0)) _slide.Finish();
    }

    private bool PlaceClockHost(int x, int width, int height, int hostHeight)
    {
        if (_clockSource is null) return false;
        var flags = SwpNoActivate | SwpNoZOrder;
        if (hostHeight == 0) flags |= SwpNoSize;
        if (!SetWindowPos(_clockSource.Handle, 0, x, 0, width, hostHeight, flags))
        {
            _clockLog?.Write($"SetWindowPos failed hostX={x} error={Marshal.GetLastPInvokeError()}");
            Trace.TraceWarning("Could not position the top clock.");
            return false;
        }
        if (_clockLog is not null && !_slide.Animating && (hostHeight == 0 || x != _clockBounds.Left || _clockBounds == default))
        {
            var actual = GetWindowRect(_clockSource.Handle, out var rect) ? rect.Left.ToString() : "unknown";
            _clockLog.Write($"SetWindowPos succeeded hostX={x} actualHostX={actual}");
        }
        _clockBounds = new Rect(x, 0, x + width, height);
        return true;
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
        if (hide) StopClockWatch();
        else if (_avoidTopmost && _clockBounds != default) PositionClock(_clockPanel, scan: true);
        UpdateClockVisibility(immediate: true);
    }

    private void UpdateClockVisibility(bool immediate)
    {
        if (_clockSource is null || _clockBounds == default) return;
        _pointerTimer.IsEnabled = _hideNearPointer && !_clockFullscreen;
        if (_pointerTimer.IsEnabled)
            RefreshClockPointer(immediate);
        else
        {
            _restoreAt = null;
            SetClockReveal(!_clockFullscreen, immediate: true);
        }
    }

    private void CheckClockPointer(object? sender, EventArgs e) => RefreshClockPointer(false);

    private void RefreshClockPointer(bool immediate)
    {
        // Keep using the same physical rectangle while the native window is hidden.
        var bounds = _clockBounds;
        var inset = (int)Math.Round((bounds.Right - bounds.Left - _notch.TargetWidth * _scale) / 2);
        var near = GetCursorPos(out var point) &&
            point.X >= bounds.Left + inset - _clockMargin && point.X < bounds.Right - inset + _clockMargin &&
            point.Y >= bounds.Top && point.Y < bounds.Bottom + _clockMargin;
        _restoreAt = ClockRestoreTime(_restoreAt, near, Environment.TickCount64);
        SetClockReveal(_restoreAt is null && !_clockFullscreen, immediate);
    }

    private void SetClockReveal(bool show, bool immediate)
    {
        if (show == _reveal.Shown && (!immediate || !_reveal.Animating))
        {
            ShowClock(show || _reveal.Animating);
            return;
        }
        _reveal.Set(show, ClockSeconds(), immediate ? 0 : _speed, _bounce);
        UpdateClockFrame();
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
        if (SetWindowPos(_clockSource.Handle, 0, 0, 0, 0, 0,
            SwpNoActivate | SwpNoZOrder | SwpNoMove | SwpNoSize | (visible ? SwpShowWindow : SwpHideWindow)))
            _clockVisible = visible;
        else
            Trace.TraceWarning("Could not change the top clock visibility.");
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetCursorPos(out FloatingPosition point);
}
