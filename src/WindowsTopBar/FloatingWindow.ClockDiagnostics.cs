using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace WindowsTopBar;

internal sealed partial class FloatingWindow
{
    private sealed record ClockObstacle(nint Handle, uint ProcessId, string ClassName, Rect Bounds,
        int Style, bool Maximized);

    // Diagnostic sessions only. Never read window titles, image data or command lines.
    private sealed class ClockAvoidanceLog
    {
        private readonly string _path = Path.Combine(AppearanceSettings.Folder, "clock-avoidance.log");
        private Task _pending = Task.CompletedTask;
        private string? _lastState;
        private bool _confirmed;
        private bool _scanFailed;
        private List<ClockObstacle> _windows = [];

        public static ClockAvoidanceLog? Create() =>
            Environment.GetEnvironmentVariable("WINDOWSTOPBAR_CLOCK_DIAGNOSTICS") == "1" ? new() : null;

        public void Start(bool visibility, bool movement)
        {
            _lastState = null;
            _scanFailed = false;
            Write($"watch started visibilityHook={visibility} movementHook={movement}");
        }

        public void Stop()
        {
            _windows.Clear();
            Write("watch stopped");
        }

        public void ScanFailed()
        {
            if (!_scanFailed) Write("EnumWindows failed, using last snapshot");
            _scanFailed = true;
        }

        public void UpdateWindows(List<ClockObstacle> windows)
        {
            if (_scanFailed) Write("window enumeration recovered");
            _scanFailed = false;
            _windows = windows;
        }

        public void Report(string reason, string decision, int? previous, int home, int target, int width,
            (int Left, int Right)? panel)
        {
            bool Blocks(ClockObstacle w, int x) => w.Bounds.Left < x + width && w.Bounds.Right > x;
            var relevant = _windows.Where(w => decision == "no-room" || Blocks(w, home) ||
                Blocks(w, target) || (previous is int old && Blocks(w, old))).OrderBy(w => w.Handle).ToArray();
            // Do not record each pixel moved during a drag. Confirm a persistent obstruction once.
            var state = $"{decision} home={home} target={target} width={width} panel={panel}";
            var key = state + string.Join(",", relevant.Select(w => $"{w.Handle}:{w.Style}:{w.Maximized}:{Blocks(w, home)}"));
            if (key == _lastState)
            {
                if (_confirmed || reason != "fallback" || decision is not ("stay-home-blocked" or "no-room")) return;
                _confirmed = true;
            }
            else
            {
                _lastState = key;
                _confirmed = false;
            }
            Write($"{reason} {state} previous={previous} blockers={relevant.Length}", relevant);
        }

        // Resolve process names and serialize file writes off the dispatcher in observation order.
        public void Write(string message, ClockObstacle[]? obstacles = null)
        {
            var timestamp = DateTime.Now;
            _pending = _pending.ContinueWith(_ =>
            {
                try
                {
                    var lines = new StringBuilder().AppendLine($"{timestamp:yyyy-MM-dd HH:mm:ss.fff} {message}");
                    foreach (var w in obstacles ?? [])
                    {
                        var r = w.Bounds;
                        lines.AppendLine($"  process={ProcessName(w.ProcessId)} class={w.ClassName.ReplaceLineEndings(" ")} " +
                            $"bounds=({r.Left},{r.Top},{r.Right},{r.Bottom}) topmost=True " +
                            $"transparentStyle={(w.Style & WsExTransparent) != 0} maximized={w.Maximized} exStyle=0x{w.Style:X}");
                    }
                    Directory.CreateDirectory(AppearanceSettings.Folder);
                    if (new FileInfo(_path) is { Exists: true, Length: >= 1024 * 1024 })
                        File.Move(_path, Path.ChangeExtension(_path, "previous.log"), overwrite: true);
                    File.AppendAllText(_path, lines.ToString());
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Trace.TraceWarning("Could not write clock diagnostics: {0}", error.Message);
                }
            }, TaskScheduler.Default);
        }

        private static string ProcessName(uint id)
        {
            try
            {
                using var process = Process.GetProcessById((int)id);
                return process.ProcessName.ReplaceLineEndings(" ");
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
            {
                return "unknown";
            }
        }
    }
}
