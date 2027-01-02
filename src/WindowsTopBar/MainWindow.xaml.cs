using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WindowsTopBar;

public partial class MainWindow : Window
{
    private const int WmTimeChange = 0x001E;
    private const int PbtApmPowerStatusChange = 0x000A;
    private const int WmSettingChange = 0x001A;
    private const int SpiSetWorkArea = 0x002F;
    private const int WmDisplayChange = 0x007E;
    private const int WmDpiChanged = 0x02E0;
    private const int WmMouseActivate = 0x0021;
    private const int WmSysCommand = 0x0112;
    private const int ScClose = 0xF060;
    private const int MaNoActivate = 3;
    private const int WmThemeChanged = 0x031A;
    private const int WmMove = 0x0003;
    private const int WmSize = 0x0005;
    private const byte TranslucentAlpha = 240;
    private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private static readonly Color LightBackground = Color.FromRgb(241, 239, 235);
    private static readonly Color DarkBackground = Color.FromRgb(38, 39, 41);
    private static readonly Color LightText = Color.FromRgb(229, 230, 232);
    private static readonly Color DarkText = Color.FromRgb(51, 53, 58);

    private readonly DispatcherTimer _clock = new();
    private readonly UsageReminder _usageReminder = new();
    private readonly PinnedShortcuts _pinnedShortcuts = new();
    private readonly ShortcutApplications _shortcutApplications = new();
    private ShortcutSnapshot _shortcuts = new([], []);
    private Task _shortcutRead = Task.CompletedTask;
    private bool _shortcutFolderChanged;
    private int _visiblePins;
    private readonly HashSet<string> _openingShortcuts = new(StringComparer.OrdinalIgnoreCase);
    private UsageSystemEvents? _usageSystemEvents;
    private UsagePhase _usagePhase;
    private BatteryStatus? _battery;
    private readonly BatteryPin _batteryPin = new();
    private BatteryWarning _batteryWarning;
    private Brush _lowBatteryBrush = Brushes.DarkOrange;
    private Brush _criticalBatteryBrush = Brushes.Red;
    private Brush _chargingBrush = Brushes.Green;
    private readonly MessengerWindows _messengers = new();
    private readonly MessengerReminders _reminders = new();
    private Messenger? HubMessenger => _expanded ? null : _reminders.Current;
    private readonly DispatcherTimer _autoCollapseTimer = new(DispatcherPriority.Background);
    private readonly DispatcherTimer _statusTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromSeconds(2)
    };
    private HwndSource? _source;
    private FloatingWindow? _floatingWindow;
    private Point? _pressPoint;
    private bool _dragging;
    private bool _expanded;
    private bool _opensLeft;
    private DispatcherOperation? _pendingPosition;
    private DispatcherOperation? _pendingAppearance;
    private DispatcherOperation? _pendingFullscreen;
    private bool _hiddenForFullscreen;
    private bool WatchFullscreen => _settings.AutoHideOnFullscreen ||
        (_settings.TopClockEnabled && _settings.TopClockHideOnFullscreen);
    private AppearanceSettings _settings;
    private SettingsWatcher? _settingsWatcher;
    private bool _statusRefreshPending;
    private bool _closing;
    private readonly CancellationTokenSource _windowLifetime = new();
    private bool _openingQuickSettings;
    private bool _openingMessenger;
    private Task<string?>? _clashVergeToolTipRead;
    private bool _clashVergeTunEnabled;
    private bool _openingClashVergeDashboard;
    private ContextMenu? _shortcutsMenu;
    private readonly Dictionary<ContextMenu, uint> _menuOpenedAt = new();
    private nint _shortcutMenuForeground;
    private (Button Target, int Timestamp)? _menuDismissPress;

    public MainWindow()
    {
        InitializeComponent();
        _settings = AppearanceSettings.Load(AppearanceSettings.FilePath);
        UpdateThemeMenu();
        _clock.Tick += RefreshClock;
        _autoCollapseTimer.Tick += AutoCollapse_Tick;
        IsMouseCaptureWithinChanged += Window_MouseCaptureChanged;
        _statusTimer.Tick += RefreshStatus;
        Loaded += (_, _) =>
        {
            RefreshBattery();
            ConfigureTopClock();
            UpdateShadow();
            _statusTimer.Start();
            RefreshStatus(this, EventArgs.Empty);
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        if (_source is null)
        {
            return;
        }

        _source.AddHook(OnWindowMessage);
        _messengers.ForegroundWindowChanged += OnMessengerForegroundChanged;
        _messengers.Register(_source.Handle);
        _usageSystemEvents = new UsageSystemEvents(_source.Handle);
        _usageReminder.SetEnabled(_settings.UsageReminderEnabled, UsageSystemEvents.AwakeMilliseconds);
        _floatingWindow = new FloatingWindow(_source.Handle);
        StartCodex();
        _floatingWindow.ForegroundBoundsChanged += QueueFullscreenCheck;
        _settingsWatcher = new SettingsWatcher(AppearanceSettings.FilePath,
            new DispatcherSynchronizationContext(Dispatcher), ApplySettings);
        RefreshAppearance();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
        {
            return;
        }

        _closing = true;
        CancelQuotaLookup();
        _codexActivity.TurnEnded -= RequestCodexQuota;
        _codexTimer.Stop();
        _codexTimer.Tick -= CodexTimer_Tick;
        _clockPreview?.Close();
        _settingsWatcher?.Dispose();
        IsMouseCaptureWithinChanged -= Window_MouseCaptureChanged;
        _autoCollapseTimer.Stop();
        _autoCollapseTimer.Tick -= AutoCollapse_Tick;
        _pinnedShortcuts.Dispose();
        CloseMenus();
        _usageSystemEvents?.Dispose();
        StopMessengerFlash(Messenger.QQ);
        StopMessengerFlash(Messenger.WeChat);

        _windowLifetime.Cancel();
        _windowLifetime.Dispose();
        _statusTimer.Stop();
        _statusTimer.Tick -= RefreshStatus;
        _clock.Stop();
        _clock.Tick -= RefreshClock;
        _pendingPosition?.Abort();
        _pendingAppearance?.Abort();
        _pendingFullscreen?.Abort();
        if (_floatingWindow is not null)
        {
            _floatingWindow.ForegroundBoundsChanged -= QueueFullscreenCheck;
            _floatingWindow.Dispose();
        }
        _messengers.ForegroundWindowChanged -= OnMessengerForegroundChanged;
        _messengers.Dispose();
        _source?.RemoveHook(OnWindowMessage);
    }

    private void RefreshAppearance()
    {
        var dark = _settings.Theme == TopBarTheme.Dark ||
            (_settings.Theme == TopBarTheme.System && Registry.GetValue(PersonalizeKey, "SystemUsesLightTheme", 1) is 0);
        ApplyAppearance(dark, _settings.TranslucentBackground, SystemParameters.HighContrast);
        if (IsLoaded) UpdateShadow();
    }

    private void UpdateShadow() =>
        _floatingWindow?.SetShadow(_hiddenForFullscreen || SystemParameters.HighContrast
            ? null : (DataTemplate)FindResource("ShadowTemplate"));

    private void QueueFullscreenCheck()
    {
        if (_closing || !WatchFullscreen) return;
        _pendingFullscreen ??= Dispatcher.InvokeAsync(() =>
        {
            _pendingFullscreen = null;
            RefreshFullscreen();
        }, DispatcherPriority.Background);
    }

    private void RefreshFullscreen()
    {
        if (_closing || _dragging || _floatingWindow is null) return;
        var monitor = _floatingWindow.FullscreenMonitor(WatchFullscreen);
        var hide = _settings.AutoHideOnFullscreen && _floatingWindow.IsOnMonitor(monitor);
        _floatingWindow.SetClockFullscreen(_settings.TopClockHideOnFullscreen && FloatingWindow.IsPrimary(monitor));
        if (hide == _hiddenForFullscreen) return;

        _hiddenForFullscreen = hide;
        if (hide)
        {
            CloseMenus();
            UpdateShadow();
            Hide();
        }
        else
        {
            // ShowActivated is false. Keep the original HWND, subscriptions and expanded state.
            Show();
            ApplyLayout();
            UpdateShadow();
        }
        UpdateAutoCollapse();
    }

    private void ApplyAppearance(bool dark, bool translucent, bool highContrast)
    {
        var background = dark ? DarkBackground : LightBackground;
        Foreground = highContrast ? SystemColors.WindowTextBrush : FrozenBrush(dark ? LightText : DarkText);
        _lowBatteryBrush = highContrast ? Foreground : FrozenBrush(dark
            ? Color.FromRgb(255, 180, 84) : Color.FromRgb(166, 76, 0));
        _criticalBatteryBrush = highContrast ? Foreground : FrozenBrush(dark
            ? Color.FromRgb(255, 122, 122) : Color.FromRgb(188, 30, 38));
        _chargingBrush = highContrast ? Foreground : FrozenBrush(dark
            ? Color.FromRgb(100, 215, 143) : Color.FromRgb(18, 125, 65));
        UpdateBatteryColor();
        UsageReminderSolid.Fill = highContrast ? SystemColors.WindowTextBrush : FrozenBrush(dark
            ? Color.FromRgb(217, 173, 106)
            : Color.FromRgb(148, 99, 30));
        ClashVergeTunDot.Stroke = highContrast ? SystemColors.WindowBrush : FrozenBrush(background);

        if (translucent) background.A = TranslucentAlpha;
        Surface.Background = highContrast ? SystemColors.WindowBrush : FrozenBrush(background);
        Surface.BorderThickness = new Thickness(highContrast ? 1 : 0);
        Surface.BorderBrush = highContrast ? SystemColors.WindowTextBrush : null;
        TranslucentItem.IsEnabled = !highContrast;
    }

    private static SolidColorBrush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private nint OnWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmSysCommand && (wParam & 0xFFF0) == ScClose)
        {
            // Block Alt+F4 and other system close commands; keep Close() and WM_CLOSE available.
            handled = true;
            return 0;
        }

        if (!_closing && _messengers.ReadFlash(message, wParam, lParam) is { } messenger)
        {
            FlashMessenger(messenger);
        }

        if (message == WmMouseActivate)
        {
            // System shortcuts should act while the previous application still has focus.
            handled = true;
            return MaNoActivate;
        }

        if (!_closing && UsageSystemEvents.ReadInterruption(message, wParam, lParam) is { } change)
        {
            var now = UsageSystemEvents.AwakeMilliseconds;
            _usageReminder.SetInterrupted(change.Reason, change.Interrupted, now, Environment.TickCount64);
            UpdateUsageReminder(now);
        }

        if (!_closing && message is WmMove or WmSize)
        {
            _floatingWindow?.SyncShadow();
        }

        if (!_closing && (message is WmDisplayChange or WmDpiChanged ||
            (message == WmSettingChange && wParam == SpiSetWorkArea)))
        {
            // Recheck the physical bounds once WPF has applied the new monitor's DPI.
            QueueLayout();
        }

        if (!_closing && message == UsageSystemEvents.WmPowerBroadcast &&
            wParam is PbtApmPowerStatusChange or UsageSystemEvents.PbtApmResumeAutomatic)
            RefreshBattery();

        if ((_expanded || _settings.TopClockEnabled) && (message == WmTimeChange ||
            (message == UsageSystemEvents.WmPowerBroadcast && wParam == UsageSystemEvents.PbtApmResumeAutomatic)))
        {
            RefreshClock(this, EventArgs.Empty);
            UpdateCodex(null);
        }

        if (!_closing && message is WmSettingChange or WmThemeChanged)
        {
            _pendingAppearance ??= Dispatcher.InvokeAsync(() =>
            {
                _pendingAppearance = null;
                RefreshAppearance();
            }, DispatcherPriority.Background);
        }

        return 0;
    }

    private void UpdateBatteryColor()
    {
        BatteryText.Foreground = _batteryWarning switch
        {
            BatteryWarning.Critical => _criticalBatteryBrush,
            BatteryWarning.Low => _lowBatteryBrush,
            _ => Foreground
        };
        BatteryArea.BorderBrush = _battery?.Charging == true ? _chargingBrush : BatteryText.Foreground;
    }

    private void BatteryArea_Click(object sender, RoutedEventArgs e)
    {
        if (!_expanded || !_settings.TopClockEnabled) return;
        RefreshBattery(togglePin: true);
        if (_previewingClock) _clockPreview?.Restore();
    }

    private void UpdateNotchBattery()
    {
        if (_previewingClock) return;
        var show = _batteryPin.Active || _batteryWarning != BatteryWarning.None;
        _floatingWindow?.SetNotchContent("battery", show && _battery is { Percentage: int value } battery
            ? new NotchBatteryStatus(value, _batteryWarning) { Charging = battery.Charging } : null);
    }

    private void RefreshBattery(bool togglePin = false)
    {
        if (!_expanded && !_batteryPin.Active && !_settings.LowBatteryReminderEnabled && _batteryWarning == BatteryWarning.None &&
            !IsMouseOver) return;
        var battery = SystemStatus.ReadBattery();
        var warning = battery.Warning(_settings.LowBatteryReminderEnabled,
            _settings.LowBatteryThreshold, _settings.CriticalBatteryThreshold);
        if (!togglePin && _battery == battery && _batteryWarning == warning) return;
        _batteryPin.Update(battery, togglePin);
        if (_battery?.HasBattery != battery.HasBattery || _batteryWarning != warning) QueueLayout();
        _battery = battery;
        _batteryWarning = warning;
        UpdateNotchBattery();
        UpdateBatteryColor();
        BatteryText.Text = battery.Percentage?.ToString(CultureInfo.InvariantCulture) ?? "—";
        BatteryActiveEnd.Offset = BatteryInactiveStart.Offset = battery.Progress;
        BatteryTerminal.Opacity = battery.Percentage == 100 ? 1 : 0.25;
        BatteryTerminal.Visibility = battery.Charging ? Visibility.Collapsed : Visibility.Visible;
        BatteryBolt.Visibility = battery.Charging ? Visibility.Visible : Visibility.Collapsed;
        UpdateBatteryTip();
    }

    private void UpdateBatteryTip()
    {
        if (_battery is not { } battery) return;
        var percent = battery.Percentage.HasValue ? $"{BatteryText.Text}%" : "电量未知";
        var tip = $"电池 {percent}{(battery.Charging ? " · 充电中" : "")}";
        if (battery.RemainingTime is { } remaining) tip += $" · 预计剩余 {remaining}";
        var action = !_settings.TopClockEnabled ? "开启顶部时钟后可临时固定电量"
            : _batteryPin.Active ? "左键取消固定电量"
            : battery.Percentage.HasValue ? "左键将电量临时固定到顶部刘海" : "";
        BatteryArea.ToolTip = action.Length == 0 ? tip : $"{tip}\n{action}";
        AutomationProperties.SetName(BatteryArea, tip);
        AutomationProperties.SetHelpText(BatteryArea, $"{action}  按住拖动，右键设置或退出");
    }

    private async void RefreshStatus(object? sender, EventArgs e)
    {
        RefreshFullscreen();
        RefreshUsageReminder();
        RefreshBattery();
        if (!_expanded && _reminders.Current is null) return;
        if (_expanded && _shortcutRead.IsCompleted) _shortcutRead = RefreshShortcutsAsync();
        if (_statusRefreshPending)
        {
            return;
        }

        _statusRefreshPending = true;
        try
        {
            var qqFlashAtStart = _reminders.Version(Messenger.QQ);
            var weChatFlashAtStart = _reminders.Version(Messenger.WeChat);
            if (!_expanded)
            {
                var running = await Task.Run(MessengerWindows.ReadRunning);
                if (!_closing) ApplyMessengerStatus(running, qqFlashAtStart, weChatFlashAtStart);
                return;
            }
            var (wifi, audio, messengers, clashVerge) = await Task.Run(() =>
                (SystemStatus.ReadWifi(), AudioStatus.Read(),
                    MessengerWindows.ReadRunning(), ClashVergeTray.ReadStatus()));
            if (_closing)
            {
                return;
            }

            ApplyMessengerStatus(messengers, qqFlashAtStart, weChatFlashAtStart);
            ClashVergeButton.Visibility = clashVerge.Running ? Visibility.Visible : Visibility.Collapsed;
            _clashVergeTunEnabled = clashVerge.TunEnabled;
            UpdateClashVergeTunDot();

            WifiDisconnected.Visibility = wifi.Connected == false ? Visibility.Visible : Visibility.Collapsed;
            WifiIcon.ToolTip = wifi.Ssid ?? (wifi.Connected switch
            {
                true => "Wi-Fi 已连接，SSID 不可用",
                false => "Wi-Fi 未连接",
                null => "Wi-Fi 状态不可用"
            });

            var silent = audio is { Muted: true } or { Percentage: 0 };
            VolumeWaves.Visibility = !silent && audio.HasValue ? Visibility.Visible : Visibility.Collapsed;
            VolumeMute.Visibility = silent ? Visibility.Visible : Visibility.Collapsed;
            if (audio is { } output)
            {
                var level = output.Muted ? "已静音" : $"{output.Percentage}%";
                VolumeIcon.ToolTip = string.IsNullOrWhiteSpace(output.DeviceName)
                    ? level
                    : $"{output.DeviceName}：{level}";
            }
            else
            {
                VolumeIcon.ToolTip = "音量状态不可用";
            }
        }
        finally
        {
            _statusRefreshPending = false;
        }
    }

    private void ApplyMessengerStatus((bool QQ, bool WeChat) running, long qqVersion, long weChatVersion)
    {
        // Ignore snapshots that predate a new flash.
        if (_reminders.Version(Messenger.QQ) == qqVersion)
            UpdateMessengerVisibility(Messenger.QQ, running.QQ);
        if (_reminders.Version(Messenger.WeChat) == weChatVersion)
            UpdateMessengerVisibility(Messenger.WeChat, running.WeChat);

        // A window can still be restoring when its foreground event arrives.
        if (_reminders.Current is not null && MessengerWindows.ReadForegroundMessenger() is { } foreground)
            StopMessengerFlash(foreground);
    }

    private void UpdateMessengerVisibility(Messenger messenger, bool running)
    {
        var isQq = messenger == Messenger.QQ;
        var button = isQq ? QQButton : WeChatButton;
        button.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        if (!running)
        {
            StopMessengerFlash(messenger);
        }
    }

    private void StopMessengerFlash(Messenger messenger)
    {
        if (_reminders.Version(messenger) == 0) return;
        _reminders.Clear(messenger);
        RefreshMessengerPresentation();
    }

    private void AppMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            _menuOpenedAt[menu] = unchecked((uint)Environment.TickCount);
            menu.AddHandler(Mouse.PreviewMouseDownOutsideCapturedElementEvent,
                new MouseButtonEventHandler(Menu_PreviewMouseDownOutside), handledEventsToo: true);
            if (menu == CentralHubMenu) UpdateUsageReminder(UsageSystemEvents.AwakeMilliseconds);
            UpdateAutoCollapse();
        }
    }

    private void CloseMenus()
    {
        foreach (var menu in _menuOpenedAt.Keys.ToArray()) menu.IsOpen = false;
    }

    private void AppMenu_Closed(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            _menuOpenedAt.Remove(menu);
            menu.RemoveHandler(Mouse.PreviewMouseDownOutsideCapturedElementEvent,
                new MouseButtonEventHandler(Menu_PreviewMouseDownOutside));
            UpdateAutoCollapse();
        }
    }

    internal static bool ShouldDismissMenu(nint eventWindow, nint foregroundWindow, uint eventTime, uint openedAt) =>
        eventWindow != 0 && eventWindow == foregroundWindow && unchecked((int)(eventTime - openedAt)) > 0;

    private void OnMessengerForegroundChanged(nint window, uint eventTime)
    {
        QueueFullscreenCheck();
        if (!_closing)
        {
            // WinEvent and shell notifications can arrive after a new menu has opened.
            // Only a newer event for the actual foreground window can dismiss that menu.
            var foreground = MessengerWindows.CurrentForegroundWindow;
            foreach (var (menu, openedAt) in _menuOpenedAt.ToArray())
            {
                if (menu.IsOpen && ShouldDismissMenu(window, foreground, eventTime, openedAt))
                {
                    menu.IsOpen = false;
                }
            }
        }

        _shortcutApplications.RememberForeground(window);
        if (!_closing && _reminders.Current is not null && MessengerWindows.ReadAttentionWindow(window) is { } messenger)
        {
            StopMessengerFlash(messenger);
        }
    }

    private void FlashMessenger(Messenger messenger)
    {
        // A queued flash can be delivered after the app switches to the foreground.
        if (MessengerWindows.ReadForegroundMessenger() == messenger)
        {
            StopMessengerFlash(messenger);
            return;
        }

        _reminders.Notify(messenger);
        UpdateMessengerVisibility(messenger, true);
        RefreshMessengerPresentation();
    }

    private void RefreshMessengerPresentation()
    {
        UpdateFlash(QQGlyph, _expanded && _reminders.Version(Messenger.QQ) != 0);
        UpdateFlash(WeChatGlyph, _expanded && _reminders.Version(Messenger.WeChat) != 0);

        var hubMessenger = HubMessenger;
        var name = hubMessenger switch { Messenger.QQ => "QQ", Messenger.WeChat => "微信", _ => null };
        HubMessengerGlyph.Data = hubMessenger switch
        {
            Messenger.QQ => QQGlyph.Data,
            Messenger.WeChat => WeChatGlyph.Data,
            _ => null
        };
        UsageGlyph.Visibility = name is null ? Visibility.Visible : Visibility.Collapsed;
        HubMessengerGlyph.Visibility = name is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateFlash(HubMessengerGlyph, hubMessenger is not null && _settings.CollapsedMessengerFlashEnabled);
        AutomationProperties.SetName(CentralHubButton, name is null ? "WindowsTopBar 功能菜单" : $"打开{name}");
        AutomationProperties.SetHelpText(CentralHubButton,
            (name is null ? "左键查看使用时间" : $"左键打开{name}") + "，按住拖动，右键设置或退出");
        if (CentralHubTip.IsOpen) UpdateHubTip();
    }

    private static void UpdateFlash(UIElement glyph, bool animate)
    {
        if (animate == glyph.HasAnimatedProperties) return;
        if (!animate)
        {
            glyph.BeginAnimation(OpacityProperty, null);
        }
        else
        {
            glyph.BeginAnimation(OpacityProperty,
                new DoubleAnimation(1, 0.18, TimeSpan.FromMilliseconds(300))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                });
        }
    }

    private void Window_MouseOverChanged(object sender, MouseEventArgs e)
    {
        if (!_expanded && !_dragging)
        {
            if (IsMouseOver && !_settings.LowBatteryReminderEnabled) RefreshBattery();
            QueueLayout();
        }
        UpdateAutoCollapse();
    }

    private void Window_MouseCaptureChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        UpdateAutoCollapse();

    internal static bool CanAutoCollapse(bool enabled, bool expanded, bool mouseOver,
        bool interacting, bool menuOpen, bool hidden) =>
        enabled && expanded && !mouseOver && !interacting && !menuOpen && !hidden;

    private bool ShouldAutoCollapse() => !_closing && CanAutoCollapse(
        _settings.AutoCollapseEnabled, _expanded, IsMouseOver, _dragging || IsMouseCaptureWithin,
        _menuOpenedAt.Count != 0,
        _hiddenForFullscreen);

    private void UpdateAutoCollapse()
    {
        _autoCollapseTimer.Stop();
        if (!ShouldAutoCollapse()) return;
        _autoCollapseTimer.Interval = TimeSpan.FromSeconds(_settings.AutoCollapseDelaySeconds);
        _autoCollapseTimer.Start();
    }

    private void AutoCollapse_Tick(object? sender, EventArgs e)
    {
        _autoCollapseTimer.Stop();
        if (ShouldAutoCollapse()) SetExpanded(false);
    }

    private void WindowSwitch_Click(object sender, RoutedEventArgs e) =>
        _floatingWindow?.ActivateWindowBelow((int)PointToScreen(Mouse.GetPosition(this)).X);

    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        if (_dragging || _closing) return;
        SetExpanded(!_expanded);
    }

    private void SetExpanded(bool expanded)
    {
        _expanded = expanded;
        BarHost.Visibility = _expanded ? Visibility.Visible : Visibility.Collapsed;
        RefreshMessengerPresentation();
        if (_expanded)
        {
            _shortcutApplications.RememberForeground(_messengers.InteractionForegroundWindow);
            RefreshClock(this, EventArgs.Empty);
            RefreshStatus(this, EventArgs.Empty);
        }
        else
        {
            if (!_settings.TopClockEnabled) _clock.Stop();
            CloseMenus();
            RefreshBattery();
        }
        ApplyLayout();
        UpdateAutoCollapse();
    }

    private void Strip_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var radius = Surface.CornerRadius.TopLeft;
        Strip.Clip = new RectangleGeometry(new Rect(e.NewSize), radius, radius);
    }

    private void Content_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_expanded && e.WidthChanged) QueueLayout();
    }

    private void QueueLayout()
    {
        if (_closing) return;
        _pendingPosition ??= Dispatcher.InvokeAsync(() =>
        {
            _pendingPosition = null;
            ApplyLayout();
            QueueFullscreenCheck();
        }, DispatcherPriority.Loaded);
    }

    private void ApplyLayout(bool afterDrag = false, bool refreshMenu = true)
    {
        if (_closing || _dragging || _floatingWindow is null) return;
        var showToggle = _expanded || IsMouseOver;
        var contentWidth = showToggle ? MeasureControls() : 0;
        var layout = _floatingWindow.ApplyLayout(showToggle, _expanded, contentWidth,
            _shortcuts.Pinned.Length, afterDrag, _opensLeft, _battery?.HasBattery == true,
            _batteryWarning != BatteryWarning.None);
        if (layout is not { } result) return;

        _opensLeft = result.OpensLeft;
        var dock = _opensLeft ? Dock.Right : Dock.Left;
        DockPanel.SetDock(HubGroup, dock);
        BatteryArea.Visibility = result.ShowBattery ? Visibility.Visible : Visibility.Collapsed;
        ExpandButton.Visibility = showToggle ? Visibility.Visible : Visibility.Collapsed;
        ArrowDirection.ScaleX = _expanded == _opensLeft ? 1 : -1;
        AutomationProperties.SetName(ExpandButton, _expanded ? "收起" : "展开");
        if (_expanded && result.VisiblePins != _visiblePins)
        {
            SetVisiblePins(result.VisiblePins);
            if (refreshMenu && _shortcutsMenu is { IsOpen: true } menu) PopulateShortcutsMenu(menu);
        }
        _floatingWindow.SyncShadow();
    }

    private double MeasureControls()
    {
        if (ClockText.Text.Length == 0)
            ClockText.Text = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
        AppSeparator.Visibility = QQButton.Visibility == Visibility.Visible ||
            WeChatButton.Visibility == Visibility.Visible || ClashVergeButton.Visibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
        var available = new Size(double.PositiveInfinity, FloatingLayout.HubSize);
        AppStatusArea.Measure(available);
        SystemArea.Measure(available);
        return WindowSwitchArea.Width + ShortcutsButton.Width +
            AppStatusArea.DesiredSize.Width + SystemArea.DesiredSize.Width;
    }

    private void Window_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressPoint = Strip.IsMouseOver ? e.GetPosition(this) : null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        // ButtonBase captures its own press. Keep receiving moves on text and gaps too.
        if (!e.Handled && _pressPoint.HasValue) CaptureMouse();
    }

    private void Window_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _pressPoint = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragging || _pressPoint is not { } press || !IsMouseCaptureWithin ||
            e.LeftButton != MouseButtonState.Pressed)
            return;

        var delta = e.GetPosition(this) - press;
        if (!ExceedsDragThreshold(delta, SystemParameters.MinimumHorizontalDragDistance,
            SystemParameters.MinimumVerticalDragDistance))
            return;

        // Cancel the pending button click before Windows enters its modal move loop.
        e.Handled = true;
        _pressPoint = null;
        _dragging = true;
        UpdateAutoCollapse();
        try
        {
            Mouse.Capture(null);
            if (Mouse.LeftButton != MouseButtonState.Pressed) return;
            DragMove();
        }
        finally
        {
            _dragging = false;
            UpdateAutoCollapse();
        }
        ApplyLayout(afterDrag: true);
        QueueFullscreenCheck();
    }

    internal static bool ExceedsDragThreshold(Vector delta, double horizontal, double vertical) =>
        Math.Abs(delta.X) >= horizontal || Math.Abs(delta.Y) >= vertical;

    private void SetVisiblePins(int count)
    {
        _visiblePins = count;
        for (var i = 0; i < PinnedShortcutsArea.Children.Count; i++)
            PinnedShortcutsArea.Children[i].Visibility = i < _visiblePins ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RefreshShortcutsAsync(bool force = false)
    {
        force |= _shortcutFolderChanged;
        _shortcutFolderChanged = false;
        var snapshot = await _pinnedShortcuts.ReadAsync(force);
        if (!_closing && snapshot is not null) ApplyShortcuts(snapshot);
    }

    private void ApplyShortcuts(ShortcutSnapshot snapshot)
    {
        // Geometry instances are frozen for cross-thread use; compare source data to preserve unchanged buttons.
        var pinsChanged = !_shortcuts.Pinned.Select(entry => (entry.Path, entry.ExecutablePath, entry.IconData))
            .SequenceEqual(snapshot.Pinned.Select(entry => (entry.Path, entry.ExecutablePath, entry.IconData)));
        _shortcuts = snapshot;
        if (pinsChanged)
        {
            PinnedShortcutsArea.Children.Clear();
            foreach (var entry in snapshot.Pinned)
            {
                var button = new Button
                {
                    Width = FloatingLayout.PinWidth,
                    Content = entry,
                    ContentTemplate = (DataTemplate)FindResource("ShortcutIconTemplate"),
                    ToolTip = entry.Name,
                    Style = (Style)FindResource("StatusButton")
                };
                ToolTipService.SetInitialShowDelay(button, 500);
                ToolTipService.SetBetweenShowDelay(button, 0);
                AutomationProperties.SetName(button, entry.Name);
                button.Click += (_, _) => LaunchShortcut(entry, _messengers.InteractionForegroundWindow);
                PinnedShortcutsArea.Children.Add(button);
            }
            SetVisiblePins(Math.Min(_visiblePins, snapshot.Pinned.Length));
            ApplyLayout(refreshMenu: false);
        }
        if (_shortcutsMenu is { IsOpen: true } menu) PopulateShortcutsMenu(menu);
    }

    private void MenuButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_menuDismissPress is { } press && press.Target == sender && press.Timestamp == e.Timestamp)
        {
            e.Handled = true;
        }

        _menuDismissPress = null;
    }

    private void Menu_PreviewMouseDownOutside(object sender, MouseButtonEventArgs e)
    {
        // Clicking the current foreground app need not trigger a foreground change.
        if (sender is not ContextMenu menu || menu.IsMouseOver) return;
        if (e.ChangedButton == MouseButton.Left && (menu == _shortcutsMenu || menu == CentralHubMenu)
            && menu.PlacementTarget is Button button)
        {
            // WPF forwards the press that dismissed the menu to the underlying button.
            _menuDismissPress = (button, e.Timestamp);
        }
        menu.IsOpen = false;
    }

    private async void Shortcuts_Click(object sender, RoutedEventArgs e)
    {
        if (_shortcutsMenu is { IsOpen: true } openMenu)
        {
            openMenu.IsOpen = false;
            return;
        }

        // A context menu can take focus; retain the application that was foreground when it opened.
        _shortcutMenuForeground = _messengers.InteractionForegroundWindow;
        var menu = new ContextMenu { PlacementTarget = ShortcutsButton, Placement = PlacementMode.Bottom };
        menu.Opened += AppMenu_Opened;
        menu.Closed += AppMenu_Closed;
        menu.Items.Add(new MenuItem { Header = "正在读取…", IsEnabled = false });
        _shortcutsMenu = menu;
        menu.IsOpen = true;
        _shortcutRead = RefreshShortcutsAsync(force: true);
        await _shortcutRead;
    }

    private void PopulateShortcutsMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        if (_shortcuts.MenuUnavailable)
            menu.Items.Add(new MenuItem { Header = "无法读取快速启动目录", IsEnabled = false });
        foreach (var entry in _shortcuts.Menu) menu.Items.Add(CreateShortcutMenuItem(entry));
        if (_shortcuts.PinnedUnavailable || _visiblePins < _shortcuts.Pinned.Length)
        {
            var group = new MenuItem { Header = "固定项目" };
            if (_shortcuts.PinnedUnavailable)
                group.Items.Add(new MenuItem { Header = "无法读取固定目录（Pinned）", IsEnabled = false });
            foreach (var entry in _shortcuts.Pinned.Skip(_visiblePins)) group.Items.Add(CreateShortcutMenuItem(entry));
            menu.Items.Add(group);
        }
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = "没有其他快捷方式", IsEnabled = false });
    }

    private MenuItem CreateShortcutMenuItem(ShortcutEntry entry)
    {
        var item = new MenuItem
        {
            Header = new TextBlock { Text = entry.Name },
            Icon = new ContentControl { Content = entry, ContentTemplate = (DataTemplate)FindResource("ShortcutIconTemplate") }
        };
        AutomationProperties.SetName(item, entry.Name);
        item.Click += (_, _) => LaunchShortcut(entry, _shortcutMenuForeground);
        return item;
    }

    private void OpenShortcutsFolder_Click(object sender, RoutedEventArgs e) =>
        OpenFolder(ShortcutDirectory.GetConfiguredFolder, "快速启动目录");

    private void OpenPinnedFolder_Click(object sender, RoutedEventArgs e) =>
        OpenFolder(() => ShortcutDirectory.Prepare(ShortcutDirectory.GetConfiguredFolder()), "固定目录（Pinned）");

    private void OpenSettingsFolder_Click(object sender, RoutedEventArgs e)
    {
        AppearanceSettings.PrepareForEditing(AppearanceSettings.FilePath);
        OpenFolder(() => AppearanceSettings.Folder, "配置文件目录");
    }

    private void OpenFolder(Func<string> path, string label)
    {
        try
        {
            ShortcutDirectory.OpenFolder(path());
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            MessageBox.Show(this, $"无法打开{label}。", "Windows Top Bar", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void LaunchShortcut(ShortcutEntry entry, nint foreground)
    {
        if (_closing || !_openingShortcuts.Add(entry.Path)) return;
        var token = _windowLifetime.Token;
        try
        {
            var result = await _shortcutApplications.OpenAsync(entry, token, foreground);
            if (!_closing && result == ShortcutOpenResult.Blocked)
                MessageBox.Show(this, "Windows 未允许操作该应用窗口，请通过任务栏操作。", "Windows Top Bar",
                    MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            if (!_closing) MessageBox.Show(this, $"无法打开快捷方式「{entry.Name}」。",
                "Windows Top Bar", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _openingShortcuts.Remove(entry.Path); }
    }

    private async void QQ_Click(object sender, RoutedEventArgs e) => await ToggleMessenger(Messenger.QQ);

    private async void WeChat_Click(object sender, RoutedEventArgs e) => await ToggleMessenger(Messenger.WeChat);

    private async Task ToggleMessenger(Messenger messenger, bool activateOnly = false)
    {
        if (_openingMessenger || _closing)
        {
            return;
        }

        if (!activateOnly && _messengers.TryMinimizeToTray(messenger))
        {
            return;
        }

        _openingMessenger = true;
        try
        {
            var token = _windowLifetime.Token;
            await Task.Run(() => MessengerWindows.Activate(messenger, token));
        }
        finally
        {
            _openingMessenger = false;
        }
    }

    private void UpdateClashVergeTunDot()
    {
        ClashVergeTunDot.Visibility = _clashVergeTunEnabled ? Visibility.Visible : Visibility.Collapsed;
        ClashVergeTunItem.IsChecked = _clashVergeTunEnabled;
    }

    private async void ClashVerge_Click(object sender, RoutedEventArgs e)
    {
        if (_openingClashVergeDashboard || _closing) return;

        // Capture the application foreground before the asynchronous process/window query.
        var foreground = _messengers.InteractionForegroundWindow;
        _openingClashVergeDashboard = true;
        try
        {
            await RunClashVergeCommand("toggle_dashboard", foreground);
        }
        finally
        {
            _openingClashVergeDashboard = false;
        }
    }

    private async void ClashVergeToolTip_Opened(object sender, RoutedEventArgs e)
    {
        ClashVergeToolTipText.Text = "Clash Verge";
        var read = _clashVergeToolTipRead ??= Task.Run(ClashVergeTray.ReadTooltip);
        var text = await read;
        if (_clashVergeToolTipRead == read)
        {
            _clashVergeToolTipRead = null;
        }
        if (!_closing && ClashVergeToolTip.IsOpen)
        {
            ClashVergeToolTipText.Text = text ?? "Clash Verge\n托盘状态暂不可用";
        }
    }

    private void ClashVerge_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        ClashVergeToolTip.IsOpen = false;
        ClashVergeTunItem.IsChecked = _clashVergeTunEnabled;
    }

    private async void ClashVergeMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string command })
        {
            // The check mark reflects the saved state, including when sending the shortcut fails.
            ClashVergeTunItem.IsChecked = _clashVergeTunEnabled;
            await RunClashVergeCommand(command);
        }
    }

    private async Task RunClashVergeCommand(string command, nint foreground = 0)
    {
        if (_closing)
        {
            return;
        }

        var token = _windowLifetime.Token;
        var error = await Task.Run(() => ClashVergeTray.RunCommand(command, token, foreground));
        if (!_closing && error is not null)
        {
            MessageBox.Show(this, error, "Clash Verge", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async void QuickSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_openingQuickSettings || _closing)
        {
            return;
        }

        _openingQuickSettings = true;
        try
        {
            var strip = new Rect(PointToScreen(new Point()), PointToScreen(new Point(ActualWidth, ActualHeight)));
            var workArea = _floatingWindow?.WorkArea ?? Rect.Empty;
            var gap = (int)Math.Round(8 * VisualTreeHelper.GetDpi(this).DpiScaleY);
            var token = _windowLifetime.Token;
            await Task.Run(() => SystemShortcuts.OpenQuickSettings(strip, workArea, gap, token));
        }
        finally
        {
            _openingQuickSettings = false;
        }
    }

    internal static (string Date, string Weekday) PanelDate(DateTime now) =>
        (now.ToString("MM/dd", CultureInfo.InvariantCulture),
         now.ToString("ddd", CultureInfo.InvariantCulture).ToUpperInvariant());

    private void RefreshClock(object? sender, EventArgs e)
    {
        _clock.Stop();
        if ((!_expanded && !_settings.TopClockEnabled) || _closing) return;
        var now = DateTime.Now;
        ClockText.Text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (_settings.TopClockEnabled)
        {
            var (date, weekday) = PanelDate(now);
            DateText.Text = date;
            WeekdayFirst.Text = weekday[0].ToString();
            WeekdayMiddle.Text = weekday[1].ToString();
            WeekdayLast.Text = weekday[2].ToString();
        }
        ClockArea.ToolTip = now.ToString("yyyy年M月d日 dddd", CultureInfo.GetCultureInfo("zh-CN"));
        _floatingWindow?.SetClockText(ClockText.Text);
        _clock.Interval = TimeSpan.FromTicks(TimeSpan.TicksPerMinute - (now.Ticks % TimeSpan.TicksPerMinute));
        _clock.Start();
    }

    private void RefreshUsageReminder()
    {
        if (!_usageReminder.IsAvailable)
        {
            return;
        }

        var now = UsageSystemEvents.AwakeMilliseconds;
        if (_usageReminder.IsResting && _usageReminder.ShouldCheckInput(Environment.TickCount64) &&
            UsageSystemEvents.ReadLastInputMilliseconds() is long lastInput)
        {
            _usageReminder.ObserveInput(lastInput, now);
        }

        UpdateUsageReminder(now);
    }

    private void UpdateUsageReminder(long now)
    {
        var phase = _usageReminder.GetPhase(now, _settings.UsageReminderFirstMinutes, _settings.UsageReminderSecondMinutes);
        if (phase != _usagePhase)
        {
            _usagePhase = phase;
            UsageReminderRing.Visibility = phase is UsagePhase.Hidden or UsagePhase.Normal or UsagePhase.FirstReminder
                ? Visibility.Visible : Visibility.Collapsed;
            UsageReminderHalf.Visibility = phase == UsagePhase.FirstReminder ? Visibility.Visible : Visibility.Collapsed;
            UsageReminderSolid.Visibility = phase == UsagePhase.SecondReminder ? Visibility.Visible : Visibility.Collapsed;
            UsageReminderPause.Visibility = phase == UsagePhase.Resting ? Visibility.Visible : Visibility.Collapsed;
            UsageStartRestItem.Visibility = _usageReminder.CanStartRest ? Visibility.Visible : Visibility.Collapsed;
        }

        if (CentralHubMenu.IsOpen)
        {
            var status = !_settings.UsageReminderEnabled ? "使用提醒已关闭" : DescribeUsage(now);
            if (!Equals(UsageStatusItem.Header, status))
            {
                UsageStatusItem.Header = status;
            }
        }
    }

    private string DescribeUsage(long now)
    {
        return _usagePhase switch
        {
            UsagePhase.Hidden => "计时已暂停",
            UsagePhase.Resting => "休息中，下一次键鼠操作后重新计时",
            UsagePhase.FirstReminder or UsagePhase.SecondReminder =>
                $"本轮已使用 {_usageReminder.ElapsedMinutes(now)} 分钟，建议适当活动",
            _ => $"本轮已使用 {_usageReminder.ElapsedMinutes(now)} 分钟"
        };
    }

    private void CentralHub_ToolTipOpening(object sender, ToolTipEventArgs e) => UpdateHubTip();

    private void UpdateHubTip()
    {
        var now = UsageSystemEvents.AwakeMilliseconds;
        UpdateUsageReminder(now);
        CentralHubTip.Content = HubMessenger switch
        {
            Messenger.QQ => "QQ 提醒，点击打开 QQ",
            Messenger.WeChat => "微信提醒，点击打开微信",
            _ => _settings.UsageReminderEnabled ? DescribeUsage(now) : "WindowsTopBar"
        };
    }

    private async void CentralHub_Click(object sender, RoutedEventArgs e)
    {
        if (_dragging) return;
        if (HubMessenger is { } messenger)
        {
            await ToggleMessenger(messenger, activateOnly: true);
            return;
        }
        CentralHubMenu.PlacementTarget = CentralHubButton;
        CentralHubMenu.IsOpen = true;
    }

    private void UsageStartRest_Click(object sender, RoutedEventArgs e)
    {
        _usageReminder.StartRest(Environment.TickCount64);
        UpdateUsageReminder(UsageSystemEvents.AwakeMilliseconds);
    }

    private void UsageReminderEnabled_Click(object sender, RoutedEventArgs e) =>
        SaveAppearance(_settings with { UsageReminderEnabled = UsageReminderEnabledItem.IsChecked });

    private void CollapsedMessengerFlash_Click(object sender, RoutedEventArgs e) =>
        SaveAppearance(_settings with { CollapsedMessengerFlashEnabled = CollapsedMessengerFlashItem.IsChecked });

    private void LowBatteryReminder_Click(object sender, RoutedEventArgs e) =>
        SaveAppearance(_settings with { LowBatteryReminderEnabled = LowBatteryReminderItem.IsChecked });

    private void ConfigureTopClock()
    {
        if (!_settings.TopClockEnabled)
        {
            CancelQuotaLookup();
            _clockPreview?.Close();
        }
        UpdateBatteryTip();
        _floatingWindow?.SetClockAnimation(_settings.TopClockAnimationSpeed, _settings.TopClockAnimationBounce);
        DatePanel.Visibility = _settings.TopClockEnabled ? Visibility.Visible : Visibility.Collapsed;
        ClockText.Visibility = _settings.TopClockEnabled ? Visibility.Collapsed : Visibility.Visible;
        _floatingWindow?.ConfigureClock(_settings.TopClockEnabled ? (DataTemplate)FindResource("TopClockTemplate") : null,
            _settings.TopClockHideNearPointer, _settings.TopClockAvoidTopmost);
        UpdateCodex(null);
        RefreshClock(this, EventArgs.Empty);
        ApplyLayout();
    }

    private void TopClock_Click(object sender, RoutedEventArgs e) =>
        SaveAppearance(_settings with
        {
            TopClockEnabled = TopClockEnabledItem.IsChecked,
            TopClockHideNearPointer = TopClockHideNearPointerItem.IsChecked,
            TopClockAvoidTopmost = TopClockAvoidTopmostItem.IsChecked,
            TopClockHideOnFullscreen = TopClockHideOnFullscreenItem.IsChecked
        });

    private void AutoHideOnFullscreen_Click(object sender, RoutedEventArgs e) =>
        SaveAppearance(_settings with { AutoHideOnFullscreen = AutoHideOnFullscreenItem.IsChecked });

    private void AutoCollapse_Click(object sender, RoutedEventArgs e) =>
        SaveAppearance(_settings with { AutoCollapseEnabled = AutoCollapseItem.IsChecked });

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        var theme = sender == DarkThemeItem ? TopBarTheme.Dark
            : sender == LightThemeItem ? TopBarTheme.Light
            : TopBarTheme.System;
        SaveAppearance(_settings with { Theme = theme });
    }

    private void Translucent_Click(object sender, RoutedEventArgs e) =>
        SaveAppearance(_settings with { TranslucentBackground = TranslucentItem.IsChecked });

    private void SaveAppearance(AppearanceSettings updated)
    {
        if (updated == _settings)
        {
            UpdateThemeMenu();
            return;
        }

        // Preserve edits to other preferences in settings.json while the bar is running.
        var saved = AppearanceSettings.TryReload(AppearanceSettings.FilePath);
        if (saved is null && File.Exists(AppearanceSettings.FilePath))
        {
            UpdateThemeMenu();
            MessageBox.Show(this, "当前配置文件无法读取或格式有误，请检查后重试。", "Windows Top Bar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        saved ??= _settings;
        updated = saved with
        {
            Theme = updated.Theme != _settings.Theme ? updated.Theme : saved.Theme,
            TranslucentBackground = updated.TranslucentBackground != _settings.TranslucentBackground
                ? updated.TranslucentBackground : saved.TranslucentBackground,
            UsageReminderEnabled = updated.UsageReminderEnabled != _settings.UsageReminderEnabled
                ? updated.UsageReminderEnabled : saved.UsageReminderEnabled,
            LowBatteryReminderEnabled = updated.LowBatteryReminderEnabled != _settings.LowBatteryReminderEnabled
                ? updated.LowBatteryReminderEnabled : saved.LowBatteryReminderEnabled,
            CollapsedMessengerFlashEnabled = updated.CollapsedMessengerFlashEnabled != _settings.CollapsedMessengerFlashEnabled
                ? updated.CollapsedMessengerFlashEnabled : saved.CollapsedMessengerFlashEnabled,
            AutoHideOnFullscreen = updated.AutoHideOnFullscreen != _settings.AutoHideOnFullscreen
                ? updated.AutoHideOnFullscreen : saved.AutoHideOnFullscreen,
            TopClockAnimationSpeed = updated.TopClockAnimationSpeed != _settings.TopClockAnimationSpeed
                ? updated.TopClockAnimationSpeed : saved.TopClockAnimationSpeed,
            TopClockEnabled = updated.TopClockEnabled != _settings.TopClockEnabled
                ? updated.TopClockEnabled : saved.TopClockEnabled,
            TopClockHideNearPointer = updated.TopClockHideNearPointer != _settings.TopClockHideNearPointer
                ? updated.TopClockHideNearPointer : saved.TopClockHideNearPointer,
            TopClockAvoidTopmost = updated.TopClockAvoidTopmost != _settings.TopClockAvoidTopmost
                ? updated.TopClockAvoidTopmost : saved.TopClockAvoidTopmost,
            TopClockHideOnFullscreen = updated.TopClockHideOnFullscreen != _settings.TopClockHideOnFullscreen
                ? updated.TopClockHideOnFullscreen : saved.TopClockHideOnFullscreen,
            AutoCollapseEnabled = updated.AutoCollapseEnabled != _settings.AutoCollapseEnabled
                ? updated.AutoCollapseEnabled : saved.AutoCollapseEnabled
        };
        if (!updated.TrySave(AppearanceSettings.FilePath))
        {
            UpdateThemeMenu();
            MessageBox.Show(this, "无法保存悬浮窗配置，已恢复之前的选项。", "Windows Top Bar",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _settingsWatcher?.InvalidatePendingRead();
        ApplySettings(updated);
    }

    private void ApplySettings(AppearanceSettings updated)
    {
        if (_closing || updated == _settings) return;
        var appearanceChanged = updated.Theme != _settings.Theme ||
            updated.TranslucentBackground != _settings.TranslucentBackground;
        var collapseChanged = updated.AutoCollapseEnabled != _settings.AutoCollapseEnabled ||
            updated.AutoCollapseDelaySeconds != _settings.AutoCollapseDelaySeconds;
        var clockChanged = updated.TopClockEnabled != _settings.TopClockEnabled ||
            updated.TopClockHideNearPointer != _settings.TopClockHideNearPointer ||
            updated.TopClockAvoidTopmost != _settings.TopClockAvoidTopmost ||
            updated.TopClockHideOnFullscreen != _settings.TopClockHideOnFullscreen;
        var fullscreenChanged = updated.AutoHideOnFullscreen != _settings.AutoHideOnFullscreen;
        var folderChanged = updated.ShortcutFolder != _settings.ShortcutFolder;
        var messengerFlashChanged = updated.CollapsedMessengerFlashEnabled != _settings.CollapsedMessengerFlashEnabled;
        _settings = updated;
        _floatingWindow?.SetClockAnimation(updated.TopClockAnimationSpeed, updated.TopClockAnimationBounce);
        UpdateCodex(null);
        var now = UsageSystemEvents.AwakeMilliseconds;
        _usageReminder.SetEnabled(_settings.UsageReminderEnabled, now);
        UpdateUsageReminder(now);
        if (CentralHubTip.IsOpen) UpdateHubTip();
        UpdateThemeMenu();
        RefreshBattery();
        if (messengerFlashChanged) RefreshMessengerPresentation();
        if (clockChanged) ConfigureTopClock();
        if (fullscreenChanged || clockChanged) RefreshFullscreen();
        if (collapseChanged) UpdateAutoCollapse();
        if (folderChanged)
        {
            _shortcutFolderChanged = true;
            if (_expanded) _shortcutRead = RefreshShortcutsAsync();
        }
        if (appearanceChanged)
        {
            RefreshAppearance();
        }
    }

    private void UpdateThemeMenu()
    {
        DarkThemeItem.IsChecked = _settings.Theme == TopBarTheme.Dark;
        LightThemeItem.IsChecked = _settings.Theme == TopBarTheme.Light;
        SystemThemeItem.IsChecked = _settings.Theme == TopBarTheme.System;
        TranslucentItem.IsChecked = _settings.TranslucentBackground;
        UsageReminderEnabledItem.IsChecked = _settings.UsageReminderEnabled;
        LowBatteryReminderItem.IsChecked = _settings.LowBatteryReminderEnabled;
        CollapsedMessengerFlashItem.IsChecked = _settings.CollapsedMessengerFlashEnabled;
        AutoHideOnFullscreenItem.IsChecked = _settings.AutoHideOnFullscreen;
        _clockPreview?.UpdateSpeed(_settings.TopClockAnimationSpeed);
        ClockPreviewItem.IsEnabled = _settings.TopClockEnabled;
        CodexQuotaItem.IsEnabled = _settings.TopClockEnabled;
        ClockSpeedMenu.Header = $"动画速度（{SpeedLabel(_settings.TopClockAnimationSpeed)}）";
        foreach (MenuItem item in ClockSpeedMenu.Items)
            item.IsChecked = ReadClockSpeed(item) == _settings.TopClockAnimationSpeed;
        TopClockEnabledItem.IsChecked = _settings.TopClockEnabled;
        TopClockHideNearPointerItem.IsChecked = _settings.TopClockHideNearPointer;
        TopClockAvoidTopmostItem.IsChecked = _settings.TopClockAvoidTopmost;
        TopClockHideOnFullscreenItem.IsChecked = _settings.TopClockHideOnFullscreen;
        AutoCollapseItem.IsChecked = _settings.AutoCollapseEnabled;
    }
}
