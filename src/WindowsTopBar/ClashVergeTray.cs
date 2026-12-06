using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Microsoft.Win32.SafeHandles;

namespace WindowsTopBar;

internal static class ClashVergeTray
{
    private const string TrayWindowClass = "tray_icon_app";
    private const uint QueryLimitedInformation = 0x1000;
    private const uint WmClose = 0x0010;

    public static (bool Running, bool TunEnabled) ReadStatus() => FindRunningExecutable() is null
        ? default
        : (true, ClashVergeSettings.ReadSwitches(ClashVergeSettings.Folder)?.Tun == true);

    public static string? ReadTooltip()
    {
        var tooltip = ReadShellTooltip();
        if (tooltip is not null)
        {
            return tooltip;
        }

        if (FindRunningExecutable() is not { } executable)
        {
            return null;
        }

        var version = ReadVersion(executable)?.FileVersion;
        return ClashVergeSettings.ReadTooltip(ClashVergeSettings.Folder, version);
    }

    private static string? ReadShellTooltip()
    {
        try
        {
            return ReadTooltip(SystemShortcuts.FindShellWindow("Shell_TrayWnd")) ??
                ReadTooltip(SystemShortcuts.FindShellWindow("TopLevelWindowForOverflowXamlIsland"));
        }
        catch (Exception error) when (SystemShortcuts.IsAutomationFailure(error))
        {
            return null;
        }
    }

    private static string? ReadTooltip(AutomationElement? container)
    {
        if (container is null)
        {
            return null;
        }

        var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.HelpTextProperty);
        using var request = cache.Activate();
        var buttons = container.FindAll(TreeScope.Descendants, new OrCondition(
            new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)));

        foreach (AutomationElement button in buttons)
        {
            var name = button.Cached.Name?.Trim() ?? string.Empty;
            var help = button.Cached.HelpText?.Trim() ?? string.Empty;
            if (IsTooltip(help))
            {
                return IsTooltip(name) && name.Length > help.Length ? name : help;
            }
            if (IsTooltip(name))
            {
                return name;
            }
        }

        return null;
    }

    private static bool IsTooltip(string text) =>
        text.StartsWith("Clash Verge ", StringComparison.OrdinalIgnoreCase) &&
        text.Count(character => character == '\n') >= 3;

    public static string? RunCommand(string command, CancellationToken cancellationToken, nint foreground = 0)
    {
        var executable = FindRunningExecutable(out var processId);
        if (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        if (executable is null)
        {
            return "Clash Verge 未运行。";
        }

        if (command is "dashboard" or "toggle_dashboard")
        {
            if (command == "toggle_dashboard" && IsForegroundMainWindow(foreground, processId))
            {
                // Let Clash Verge handle its normal close-to-tray behavior.
                return cancellationToken.IsCancellationRequested || PostMessageW(foreground, WmClose, 0, 0)
                    ? null : "无法关闭 Clash Verge 主面板，请通过面板右上角的关闭按钮操作。";
            }

            try
            {
                if (cancellationToken.IsCancellationRequested) return null;
                // Starting the executable again asks its existing instance to show the dashboard.
                ShortcutDirectory.Launch(executable);
                return null;
            }
            catch (Win32Exception)
            {
                return "无法打开 Clash Verge 仪表板。";
            }
        }

        var shortcut = ClashVergeSettings.ReadGlobalShortcut(ClashVergeSettings.Folder, command);
        if (shortcut is null)
        {
            return command == "quit"
                ? "请在 Clash Verge 的 verge.yaml 中将「- quit,CTRL+ALT+F11」加到 hotkeys 列表，开启全局快捷键后重启 Clash Verge。"
                : "请在 Clash Verge 的快捷键设置中为「开启/关闭 TUN 模式」设置按键，并开启全局快捷键。";
        }

        // Clash Verge only handles a Q-based quit shortcut while its own window has focus.
        if (command == "quit" && shortcut[(shortcut.LastIndexOf('+') + 1)..].Trim().Equals("Q", StringComparison.OrdinalIgnoreCase))
        {
            return "请把 Clash Verge 的退出快捷键改用其他主键，例如 Ctrl+Alt+F11。";
        }

        return cancellationToken.IsCancellationRequested || SystemShortcuts.TrySendConfiguredShortcut(shortcut)
            ? null : "无法发送 Clash Verge 快捷键，请检查按键配置后重试。";
    }

    private static bool IsForegroundMainWindow(nint foreground, uint processId)
    {
        if (foreground == 0 || !IsWindowVisible(foreground) || IsIconic(foreground) ||
            GetWindowThreadProcessId(foreground, out var foregroundProcessId) == 0 || foregroundProcessId != processId)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById((int)processId);
            return ShouldCloseDashboard(foreground, process.MainWindowHandle, foregroundProcessId, processId);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    internal static bool ShouldCloseDashboard(nint foreground, nint mainWindow, uint foregroundProcessId, uint clashProcessId) =>
        foreground != 0 && foreground == mainWindow && clashProcessId != 0 && foregroundProcessId == clashProcessId;

    private static FileVersionInfo? ReadVersion(string executable)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(executable);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? FindRunningExecutable() => FindRunningExecutable(out _);

    private static string? FindRunningExecutable(out uint processId)
    {
        processId = 0;
        for (var window = FindWindowExW(0, 0, TrayWindowClass, null);
            window != 0; window = FindWindowExW(0, window, TrayWindowClass, null))
        {
            if (GetWindowThreadProcessId(window, out var candidateProcessId) == 0)
            {
                continue;
            }

            using var process = OpenProcess(QueryLimitedInformation, false, candidateProcessId);
            if (process.IsInvalid)
            {
                continue;
            }

            var path = new StringBuilder(1024);
            var size = (uint)path.Capacity;
            if (!QueryFullProcessImageNameW(process, 0, path, ref size))
            {
                continue;
            }

            var executable = path.ToString();
            var fileName = Path.GetFileName(executable);
            if (fileName.Equals("clash-verge.exe", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("Clash Verge.exe", StringComparison.OrdinalIgnoreCase))
            {
                processId = candidateProcessId;
                return executable;
            }
        }

        return null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowExW(nint parent, nint after, string className, string? title);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool PostMessageW(nint window, uint message, nuint wParam, nint lParam);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder name, ref uint size);
}
