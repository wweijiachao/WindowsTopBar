using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace WindowsTopBar;

internal sealed partial class FloatingWindow
{
    private const uint EventObjectDestroy = 0x8001;
    private const uint EventObjectHide = 0x8003;
    private const int TopmostGap = 8;
    private bool _avoidTopmost;
    private FloatingLayout _clockPanel;
    private ClockAvoidance? _avoidance;
    private WinEventProc? _clockCallback;
    private nint _visibilityHook;
    private nint _movementHook;
    private readonly DispatcherTimer _scanTimer = new(DispatcherPriority.Background);
    private long _scanAt;
    private string _scanReason = "initial";
    private readonly ClockAvoidanceLog? _clockLog = ClockAvoidanceLog.Create();
    private int _screenRight;
    private HashSet<nint> _clockObstacles = [];
    private List<(int Left, int Right)> _occupied = [];

    private int AvoidTopmost(Rect screen, int height, int reserved, int home, bool scan)
    {
        var reason = scan ? _scanReason : "layout";
        if (_avoidance is null)
        {
            _avoidance = new ClockAvoidance();
            _scanTimer.Tick += ScanClockWindows;
            _clockCallback ??= OnClockEvent;
            if (_visibilityHook == 0)
                _visibilityHook = SetWinEventHook(EventObjectDestroy, EventObjectHide, 0,
                    _clockCallback, 0, 0, WinEventSkipOwnProcess);
            if (_movementHook == 0)
                _movementHook = SetWinEventHook(EventObjectLocationChange, EventObjectLocationChange, 0,
                    _clockCallback, 0, 0, WinEventSkipOwnProcess);
            if (_visibilityHook == 0 || _movementHook == 0)
                Trace.TraceWarning("Could not watch all topmost window events. Using periodic checks.");
            _clockLog?.Start(_visibilityHook != 0, _movementHook != 0);
            reason = "initial";
            scan = true;
        }
        if (scan || _screenRight != screen.Right || _clockBounds.Bottom != height)
        {
            _screenRight = screen.Right;
            ReadClockWindows(screen, height);
        }

        // Preserve the existing panel clearance, but ignore transparent animation space for other apps.
        var width = (int)Math.Ceiling(_notch.TargetWidth * _scale);
        var inset = (reserved - width) / 2;
        (int Left, int Right)? panel = null;
        var p = _clockPanel;
        if (p.Y < height && p.Y + p.Height > 0 && p.X < screen.Right && p.X + p.Width > 0)
            panel = (p.X - _clockMargin - (reserved - width - inset), p.X + p.Width + _clockMargin + inset);
        var x = _avoidance.Place(screen.Right, width, home + inset, (int)Math.Round(TopmostGap * _scale),
            panel, _occupied, Environment.TickCount64);
        if (_clockLog is not null)
        {
            int? previous = _clockBounds == default ? null : (_clockBounds.Left + _clockBounds.Right - width) / 2;
            _clockLog.Report(reason, _avoidance.Decision, previous, home + inset, x, width, panel);
        }
        if (_avoidance.Deadline is long due) ScheduleScan(due, "deadline");
        ScheduleFallback();
        return x - inset;
    }

    // Keep ordinary pinned tool windows, but skip transparent overlays such as WPS's helper.
    internal static bool IsClockObstacleStyle(int style) =>
        (style & (WsExTopmost | WsExTransparent)) == WsExTopmost;

    private void OnClockEvent(nint hook, uint kind, nint window, int objectId, int childId,
        uint eventThread, uint eventTime)
    {
        if (_avoidance is null || window == 0 || objectId != 0 || childId != 0) return;
        // Destroyed/hidden handles may no longer have a readable style.
        if (!_clockObstacles.Contains(window))
        {
            if (kind is EventObjectDestroy or EventObjectHide ||
                !IsClockObstacleStyle(GetWindowLongW(window, GwlExStyle))) return;
            if (GetWindowRect(window, out var rect) && (rect.Top >= _clockBounds.Bottom ||
                rect.Bottom <= 0 || rect.Left >= _screenRight || rect.Right <= 0)) return;
        }
        ScheduleScan(Environment.TickCount64 + 60, kind == EventObjectLocationChange ? "location" : "visibility");
    }

    private void ScheduleFallback() =>
        ScheduleScan(Environment.TickCount64 + (_visibilityHook == 0 || _movementHook == 0 ? 2000 : 10000), "fallback");

    private void ScheduleScan(long due, string reason)
    {
        if (_scanTimer.IsEnabled && _scanAt <= due) return;
        _scanAt = due;
        _scanReason = reason;
        _scanTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, due - Environment.TickCount64));
        _scanTimer.Start();
    }

    private void ScanClockWindows(object? sender, EventArgs args)
    {
        _scanTimer.Stop();
        if (_avoidance is null) return;
        PositionClock(_clockPanel, scan: true);
        // Retry even if monitor information was temporarily unavailable.
        ScheduleFallback();
    }

    private void StopClockWatch()
    {
        if (_avoidance is not null) _clockLog?.Stop();
        _avoidance = null;
        _scanTimer.Stop();
        _scanTimer.Tick -= ScanClockWindows;
        _occupied.Clear();
        _clockObstacles.Clear();
        Remove(ref _movementHook);
        Remove(ref _visibilityHook);

        static void Remove(ref nint hook)
        {
            if (hook == 0) return;
            if (UnhookWinEvent(hook)) hook = 0;
            else Trace.TraceWarning("Could not remove a topmost window hook.");
        }
    }

    private void ReadClockWindows(Rect screen, int height)
    {
        var handles = new HashSet<nint>();
        var intervals = new List<(int Left, int Right)>();
        var details = _clockLog is null ? null : new List<ClockObstacle>();
        var name = new StringBuilder(256);
        if (!EnumWindows((window, _) =>
        {
            var style = GetWindowLongW(window, GwlExStyle);
            if (!IsClockObstacleStyle(style) ||
                !IsWindowVisible(window) || IsIconic(window) ||
                GetWindowThreadProcessId(window, out var process) == 0 || process == Environment.ProcessId ||
                DwmGetWindowAttribute(window, DwmCloaked, out int hidden, sizeof(int)) != 0 || hidden != 0)
                return true;

            if (DwmGetWindowAttribute(window, DwmExtendedFrameBounds, out Rect rect, Marshal.SizeOf<Rect>()) != 0 &&
                !GetWindowRect(window, out rect)) return true;
            if (rect.Top >= height || rect.Bottom <= 0 || rect.Bottom <= rect.Top ||
                rect.Left >= screen.Right || rect.Right <= 0 || rect.Right <= rect.Left ||
                (rect.Left <= 0 && rect.Right >= screen.Right && rect.Top <= 0 && rect.Bottom >= screen.Bottom))
                return true;

            // Pinned images can be non-activating tool windows. Exclude transient classes instead.
            if (GetClassNameW(window, name, name.Capacity) == 0 ||
                name.ToString() is "#32768" or "tooltips_class32" or "SysShadow" or "IME" or "MSCTFIME UI" or
                    "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW") return true;
            handles.Add(window);
            intervals.Add((Math.Max(0, rect.Left), Math.Min(screen.Right, rect.Right)));
            details?.Add(new ClockObstacle(window, process, name.ToString(), rect, style, IsZoomed(window)));
            return true;
        }, 0))
        {
            _clockLog?.ScanFailed();
            return;
        }
        if (details is not null) _clockLog?.UpdateWindows(details);
        _clockObstacles = handles;
        _occupied = intervals;
    }

    private delegate bool EnumWindowsProc(nint window, nint data);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint data);
}
