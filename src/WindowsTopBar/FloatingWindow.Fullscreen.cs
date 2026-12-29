using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WindowsTopBar;

internal sealed partial class FloatingWindow
{
    private const uint EventObjectLocationChange = 0x800B;
    private const uint WinEventSkipOwnProcess = 2;
    private WinEventProc? _locationCallback;
    private nint _locationHook;
    private nint _watchedWindow;
    private uint _watchedThread;

    public event Action? ForegroundBoundsChanged;

    public nint FullscreenMonitor(bool enabled)
    {
        var window = enabled ? MessengerWindows.CurrentForegroundWindow : 0;
        uint thread = 0;
        if (window != 0 && window != _handle && window != GetDesktopWindow() && window != GetShellWindow())
        {
            thread = GetWindowThreadProcessId(window, out var process);
            if (process == Environment.ProcessId) thread = 0;
        }
        WatchForeground(window, thread);
        if (thread == 0 || !IsWindowVisible(window) || IsIconic(window)) return 0;

        var monitor = MonitorFromWindow(window, 0);
        if (monitor == 0) return 0;

        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        var name = new StringBuilder(256);
        var origin = new FloatingPosition();
        if (GetClassNameW(window, name, name.Capacity) == 0 ||
            name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" ||
            DwmGetWindowAttribute(window, DwmCloaked, out int cloaked, sizeof(int)) != 0 || cloaked != 0 ||
            !GetMonitorInfoW(monitor, ref info) || !GetClientRect(window, out var client) ||
            !ClientToScreen(window, ref origin))
            return 0;

        // Invisible resize borders can extend beyond a maximized window's work area.
        // Compare the client surface itself in physical screen coordinates instead.
        return CoversMonitor(origin.X, origin.Y, client.Right, client.Bottom,
            info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom,
            IsZoomed(window), info.WorkArea == info.Monitor) ? monitor : 0;
    }

    public bool IsOnMonitor(nint monitor) => monitor != 0 && MonitorFromWindow(_handle, 0) == monitor;

    public static bool IsPrimary(nint monitor) => monitor != 0 && MonitorFromPoint(default, MonitorDefaultToPrimary) == monitor;

    internal static bool CoversMonitor(int x, int y, int width, int height,
        int left, int top, int right, int bottom, bool maximized, bool workAreaFillsMonitor) =>
        !(maximized && workAreaFillsMonitor) && width > 0 && height > 0 &&
        x <= left && y <= top && (long)x + width >= right && (long)y + height >= bottom;

    // F11 can resize the current window without a foreground switch. Limit events
    // to its UI thread. The regular status refresh also covers missed events.
    private void WatchForeground(nint window, uint thread)
    {
        _watchedWindow = window;
        if (thread == _watchedThread) return;
        if (_locationHook != 0 && !UnhookWinEvent(_locationHook))
        {
            Trace.TraceWarning("Could not remove the foreground location hook.");
            return;
        }
        _locationHook = 0;
        _watchedThread = thread;
        if (thread == 0) return;

        _locationCallback ??= OnLocationChanged;
        _locationHook = SetWinEventHook(EventObjectLocationChange, EventObjectLocationChange, 0,
            _locationCallback, 0, thread, WinEventSkipOwnProcess);
        if (_locationHook == 0)
            Trace.TraceWarning("Could not watch foreground bounds. Using periodic checks.");
    }

    private void OnLocationChanged(nint hook, uint kind, nint window, int objectId, int childId,
        uint eventThread, uint eventTime)
    {
        if (hook == _locationHook && window == _watchedWindow && objectId == 0 && childId == 0)
            ForegroundBoundsChanged?.Invoke();
    }

    private delegate void WinEventProc(nint hook, uint kind, nint window, int objectId, int childId,
        uint eventThread, uint eventTime);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventProc callback,
        uint processId, uint threadId, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, StringBuilder name, int capacity);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetClientRect(nint window, out Rect rect);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool ClientToScreen(nint window, ref FloatingPosition origin);
}
