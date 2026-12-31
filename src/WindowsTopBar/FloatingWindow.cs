using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace WindowsTopBar;

// The top-left corner is in physical desktop pixels, including negative monitor coordinates.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct FloatingPosition([property: JsonRequired] int X, [property: JsonRequired] int Y)
{
    public static FloatingPosition Place(FloatingPosition? saved, int width, int height,
        int left, int top, int right, int bottom)
    {
        var x = saved?.X ?? left + (right - left - width) / 2;
        var y = saved?.Y ?? top;
        return new(Math.Clamp(x, left, Math.Max(left, right - width)),
            Math.Clamp(y, top, Math.Max(top, bottom - height)));
    }
}

internal sealed partial class FloatingWindow : IDisposable
{
    private const uint MonitorDefaultToPrimary = 1;
    private const uint MonitorDefaultToNearest = 2;
    private const int DwmExtendedFrameBounds = 9;
    private const int DwmCloaked = 14;
    private const int SnapEdgeToleranceDip = 16;
    private const int GwlExStyle = -20;
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExTransparent = 0x00000020;
    private const int WsExTopmost = 0x00000008;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExAppWindow = 0x00040000;
    private const int WsExNoActivate = 0x08000000;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpAsyncWindowPos = 0x4000;
    private static readonly IsWindowArrangedCallback? IsWindowArranged = LoadIsWindowArranged();

    private readonly nint _handle;
    private FloatingPosition? _position;
    private bool _batteryVisible;
    private HwndSource? _shadow;
    private double _shadowMargin;
    public System.Windows.Rect WorkArea { get; private set; } = System.Windows.Rect.Empty;

    public FloatingWindow(nint handle)
    {
        _handle = handle;
        ApplyToolWindowStyle();
        _position = AppearanceSettings.LoadPosition(AppearanceSettings.PositionPath);
        ApplyLayout(false, false, 0, 0);
    }

    // A painted shadow has nonzero alpha. Give it its own click-through surface so
    // the main window's input bounds and persisted coordinates stay unchanged.
    public void SetShadow(DataTemplate? template)
    {
        if (template is null)
        {
            RemoveShadow();
            return;
        }
        if (_shadow is not null) return;

        try
        {
            var caster = (Border)template.LoadContent();
            _shadowMargin = caster.Margin.Left;
            if (ReadShadowBounds() is not { } bounds) return;
            var layer = new Grid { IsHitTestVisible = false, Children = { caster } };
            layer.SizeChanged += (_, e) =>
                layer.Clip = CreateShadowClip(e.NewSize, caster.Margin.Left, caster.CornerRadius.TopLeft);

            // Create on the owner's monitor so the first layout uses the right DPI.
            var parameters = new HwndSourceParameters("WindowsTopBar.Shadow",
                bounds.Right - bounds.Left, bounds.Bottom - bounds.Top)
            {
                PositionX = bounds.Left,
                PositionY = bounds.Top,
                ParentWindow = _handle,
                WindowStyle = WsPopup,
                ExtendedWindowStyle = WsExToolWindow | WsExNoActivate | WsExTransparent,
                UsesPerPixelOpacity = true
            };
            _shadow = new HwndSource(parameters);
            _shadow.RootVisual = layer;
            if (!SetWindowPos(_shadow.Handle, 0, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoZOrder | SwpShowWindow))
            {
                Trace.TraceWarning("Could not show the floating shadow.");
                RemoveShadow();
            }
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or COMException)
        {
            Trace.TraceWarning("Could not create the floating shadow: {0}", error.Message);
            RemoveShadow();
        }
    }

    // The owned popup sits above the button. Exclude the entire rounded face,
    // including the icon, so that only the outer part of the shadow is visible.
    internal static Geometry CreateShadowClip(Size size, double margin, double radius)
    {
        var outer = new System.Windows.Rect(size);
        var face = System.Windows.Rect.Inflate(outer, -margin, -margin);
        if (face.IsEmpty) return Geometry.Empty;
        return new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(outer), new RectangleGeometry(face, radius, radius));
    }

    private Rect? ReadShadowBounds()
    {
        var dpi = GetDpiForWindow(_handle);
        if (dpi == 0 || !GetWindowRect(_handle, out var body))
        {
            Trace.TraceWarning("Could not measure the floating window for its shadow.");
            return null;
        }
        return ShadowBounds(body, _shadowMargin, dpi);
    }

    private static Rect ShadowBounds(Rect body, double marginDip, uint dpi)
    {
        var margin = (int)Math.Round(marginDip * dpi / 96);
        return new(body.Left - margin, body.Top - margin, body.Right + margin, body.Bottom + margin);
    }

    public void SyncShadow()
    {
        if (_shadow is null) return;

        if (ReadShadowBounds() is not { } bounds ||
            !SetWindowPos(_shadow.Handle, 0, bounds.Left, bounds.Top,
                bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, SwpNoActivate | SwpNoZOrder))
        {
            Trace.TraceWarning("Could not position the floating shadow.");
            RemoveShadow();
        }
    }

    private void RemoveShadow()
    {
        var shadow = _shadow;
        _shadow = null;
        shadow?.Dispose();
    }

    public void Dispose()
    {
        RemoveClock();
        WatchForeground(0, 0);
        RemoveShadow();
    }

    public FloatingLayout? ApplyLayout(bool showToggle, bool expanded, double contentWidth, int pinCount,
        bool afterDrag = false, bool hubOnRight = false, bool hasBattery = false, bool batteryWarning = false)
    {
        var dpi = GetDpiForWindow(_handle);
        if (dpi == 0 || !GetWindowRect(_handle, out var current))
        {
            Trace.TraceWarning("Could not measure the floating window.");
            return null;
        }
        var desired = _position;
        if (afterDrag)
        {
            var hubX = FloatingLayout.DraggedHubX(current.Left, current.Right, dpi, expanded && hubOnRight, _batteryVisible);
            desired = new FloatingPosition(hubX, current.Top);
        }
        var probe = desired ?? default;
        if (afterDrag)
        {
            var offset = (int)Math.Round(FloatingLayout.HubSize * dpi / 192);
            probe = new FloatingPosition(probe.X + offset, probe.Y + offset);
        }
        var monitor = MonitorFromPoint(probe, afterDrag ? MonitorDefaultToNearest : 0);
        if (monitor == 0)
        {
            monitor = MonitorFromPoint(default, MonitorDefaultToPrimary);
            desired = null;
        }

        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfoW(monitor, ref info))
        {
            Trace.TraceWarning("Could not determine the floating window or monitor bounds.");
            return null;
        }

        var area = info.WorkArea;
        WorkArea = new System.Windows.Rect(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top);
        var top = area.Top;
        if (_clockSource is not null && desired is null && IsPrimary(monitor))
            top = Math.Max(top, info.Monitor.Top + (int)Math.Ceiling((ClockHeight + ClockGap) * dpi / 96d));
        var target = FloatingLayout.Calculate(desired, area.Left, top, area.Right, area.Bottom,
            dpi, showToggle, expanded, contentWidth, pinCount, hasBattery, batteryWarning && _clockSource is null);
        if ((target.X != current.Left || target.Y != current.Top ||
            target.Width != current.Right - current.Left || target.Height != current.Bottom - current.Top) &&
            !SetWindowPos(_handle, 0, target.X, target.Y, target.Width, target.Height, SwpNoActivate | SwpNoZOrder))
        {
            Trace.TraceWarning("Could not move the floating window.");
            return null;
        }
        if (afterDrag)
        {
            var anchor = FloatingPosition.Place(desired, target.Height, target.Height,
                area.Left, area.Top, area.Right, area.Bottom);
            if (anchor != _position)
            {
                _position = anchor;
                AppearanceSettings.TrySavePosition(AppearanceSettings.PositionPath, anchor);
            }
        }
        PositionClock(target);
        _batteryVisible = target.ShowBattery;
        return target;
    }

    private void ApplyToolWindowStyle()
    {
        var style = GetWindowLongW(_handle, GwlExStyle);
        if (style == 0 && Marshal.GetLastPInvokeError() != 0)
        {
            Trace.TraceWarning("Could not read the floating window style.");
            return;
        }

        var toolStyle = (style | WsExToolWindow) & ~WsExAppWindow;
        if ((SetWindowLongW(_handle, GwlExStyle, toolStyle) == 0 && Marshal.GetLastPInvokeError() != 0) ||
            !SetWindowPos(_handle, 0, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged))
        {
            Trace.TraceWarning("Could not apply the floating tool window style.");
        }
    }

    public void ActivateWindowBelow(int screenX)
    {
        var monitor = MonitorFromWindow(_handle, 0);
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfoW(monitor, ref info))
        {
            return;
        }

        var dpi = GetDpiForWindow(_handle);
        var tolerance = (int)Math.Ceiling(SnapEdgeToleranceDip * dpi / 96.0);
        var (target, companion) = SelectWindow(ReadWindowsInZOrder(monitor), info.WorkArea, tolerance, screenX);
        if (target == 0 || !SetForegroundWindow(target))
        {
            return;
        }

        if (companion != 0 && !SetWindowPos(companion, 0, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate | SwpAsyncWindowPos))
        {
            Trace.TraceWarning("Could not raise the companion snapped window.");
        }
    }

    private IEnumerable<WindowCandidate> ReadWindowsInZOrder(nint monitor)
    {
        var desktop = GetDesktopWindow();
        var visited = new HashSet<nint>();
        for (var window = FindWindowExW(desktop, 0, null, null); window != 0 && visited.Add(window);
             window = FindWindowExW(desktop, window, null, null))
        {
            if (window == _handle || !IsWindowVisible(window) || !IsWindowEnabled(window) || IsIconic(window) ||
                MonitorFromWindow(window, 0) != monitor ||
                DwmGetWindowAttribute(window, DwmCloaked, out int cloaked, sizeof(int)) < 0 || cloaked != 0)
            {
                continue;
            }

            var style = GetWindowLongW(window, GwlExStyle);
            if ((style == 0 && Marshal.GetLastPInvokeError() != 0) || (style & (WsExToolWindow | WsExNoActivate)) != 0)
            {
                continue;
            }

            if (IsZoomed(window))
            {
                yield return new WindowCandidate(window, Maximized: true, default);
            }
            else if ((style & WsExTopmost) == 0 && (IsWindowArranged?.Invoke(window) ?? 0) != 0 &&
                     DwmGetWindowAttribute(window, DwmExtendedFrameBounds, out Rect bounds, Marshal.SizeOf<Rect>()) >= 0)
            {
                yield return new WindowCandidate(window, Maximized: false, bounds);
            }
        }
    }

    private static (nint Target, nint Companion) SelectWindow(
        IEnumerable<WindowCandidate> windows, Rect workArea, int tolerance, int screenX)
    {
        WindowCandidate left = default;
        WindowCandidate right = default;
        nint maximized = 0;
        var ambiguous = false;
        foreach (var window in windows)
        {
            // A maximized window separates the visible layout from any snapped windows behind it.
            if (window.Maximized)
            {
                maximized = window.Handle;
                break;
            }

            var bounds = window.Bounds;
            if (bounds.Right <= bounds.Left || Math.Abs(bounds.Top - workArea.Top) > tolerance ||
                Math.Abs(bounds.Bottom - workArea.Bottom) > tolerance)
            {
                continue;
            }

            if (Math.Abs(bounds.Left - workArea.Left) <= tolerance && bounds.Right < workArea.Right - tolerance)
            {
                ambiguous |= left.Handle != 0;
                left = window;
            }
            else if (Math.Abs(bounds.Right - workArea.Right) <= tolerance && bounds.Left > workArea.Left + tolerance)
            {
                ambiguous |= right.Handle != 0;
                right = window;
            }
        }

        if (ambiguous || left.Handle == 0 || right.Handle == 0 ||
            Math.Abs(left.Bounds.Right - right.Bounds.Left) > tolerance)
        {
            return (maximized, 0);
        }

        var divider = left.Bounds.Right + (right.Bounds.Left - left.Bounds.Right) / 2;
        return screenX < divider ? (left.Handle, right.Handle) : (right.Handle, left.Handle);
    }

    private static IsWindowArrangedCallback? LoadIsWindowArranged()
    {
        var module = GetModuleHandleW("user32.dll");
        return module != 0 && NativeLibrary.TryGetExport(module, "IsWindowArranged", out var address)
            ? Marshal.GetDelegateForFunctionPointer<IsWindowArrangedCallback>(address)
            : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct Rect(int Left, int Top, int Right, int Bottom);

    private readonly record struct WindowCandidate(nint Handle, bool Maximized, Rect Bounds);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int IsWindowArrangedCallback(nint hwnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public Rect Monitor;
        public Rect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromPoint(FloatingPosition point, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetDesktopWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowExW(nint parent, nint after, string? className, string? title);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsWindowEnabled(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsZoomed(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint GetModuleHandleW(string moduleName);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out Rect value, int size);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out Rect rect);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int GetWindowLongW(nint hwnd, int index);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int SetWindowLongW(nint hwnd, int index, int value);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
