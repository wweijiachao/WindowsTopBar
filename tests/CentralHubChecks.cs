#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false
#:property Nullable=enable

using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

internal static class CentralHubChecks
{
    [STAThread]
    public static void Main(string[] args)
    {
        var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        var windowType = assembly.GetType("WindowsTopBar.MainWindow", throwOnError: true)!;
        var window = (Window)Activator.CreateInstance(windowType)!;
        var host = Find<Viewbox>("BarHost");
        var surface = Find<Border>("Surface");
        var toggle = Find<Button>("ExpandButton");
        var hub = Find<Button>("CentralHubButton");
        var root = (FrameworkElement)window.Content;
        root.Measure(new Size(window.Width, window.Height));
        root.Arrange(new Rect(0, 0, window.Width, window.Height));
        Check(window.Width == 36 && window.Height == 36 && window.Topmost &&
            !window.ShowInTaskbar && !window.ShowActivated, "Unexpected floating window defaults.");
        Check(window.AllowsTransparency && window.Background is SolidColorBrush { Color.A: 0 },
            "The window outside the rounded face must stay transparent.");
        var shadow = (Border)((DataTemplate)window.FindResource("ShadowTemplate")).LoadContent();
        Check(!shadow.IsHitTestVisible && shadow.CornerRadius.TopLeft == 10 && shadow.Opacity == 0.15 &&
            shadow.Effect is BlurEffect { Radius: 8 } && shadow.RenderTransform is TranslateTransform { Y: 1 } &&
            shadow.Margin.Left >= 9 && hub.Effect == null, "Unexpected shadow or icon blur.");
        var appearance = windowType.GetMethod("ApplyAppearance", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var (dark, contrast) in new[] { (false, false), (true, true), (true, false) })
        {
            appearance.Invoke(window, [dark, true, contrast]);
            Check(surface.BorderThickness == new Thickness(contrast ? 1 : 0) && (surface.BorderBrush != null) == contrast,
                "Only high contrast should draw a border.");
        }
        Check(host.Visibility == Visibility.Collapsed && toggle.Visibility == Visibility.Collapsed &&
            hub.Visibility == Visibility.Visible &&
            hub.ActualWidth == window.Width && hub.ActualHeight == window.Height,
            "The reminder button must fill the collapsed window.");
        Check(hub.ContextMenu != null && ContextMenuService.GetIsEnabled(hub) &&
            hub.ContextMenu != window.ContextMenu && hub.ContextMenu.Items.Contains(window.FindName("UsageReminderEnabledItem")) &&
            hub.ContextMenu.Items.Contains(Find<MenuItem>("AutoHideOnFullscreenItem")) &&
            Find<MenuItem>("AutoHideOnFullscreenItem").IsCheckable &&
            hub.ContextMenu.Items.Contains(Find<MenuItem>("AutoCollapseItem")) &&
            Find<MenuItem>("AutoCollapseItem").IsCheckable,
            "Right-click settings and the usage menu must be separate.");

        toggle.Visibility = Visibility.Visible;
        var compactBattery = Find<Border>("BatteryArea");
        Check(ContextMenuService.GetIsEnabled(compactBattery) && compactBattery.ContextMenu == hub.ContextMenu,
            "The passive battery area should share the hub settings menu.");
        compactBattery.Visibility = Visibility.Visible;
        var digits = Find<TextBlock>("BatteryText");
        digits.Text = "100";
        Arrange(112);
        Check(digits.Parent is Grid body && body.Height == 16 && LeftOf(body) == Find<Border>("ClockArea").Padding.Right &&
            digits.FontWeight == FontWeights.Bold && digits.DesiredSize.Width <= body.Width - 4 &&
            digits.DesiredSize.Height <= body.Height - 2, "Three digits must fit inside the battery outline.");
        Check(LeftOf(compactBattery) == 0 && LeftOf(hub) == 54 && LeftOf(toggle) == 90 &&
            Find<MenuItem>("LowBatteryReminderItem").IsCheckable, "Unexpected compact battery layout.");
        compactBattery.Visibility = Visibility.Collapsed;
        Arrange(58);
        Check(LeftOf(toggle) == 36 && LeftOf(hub) == 0, "Hover should reveal a neighboring button.");
        host.Visibility = Visibility.Visible;
        var clock = Find<FrameworkElement>("ClockArea");
        var qq = Find<Button>("QQButton");
        var weChat = Find<Button>("WeChatButton");
        var clash = Find<Button>("ClashVergeButton");
        var apps = Find<FrameworkElement>("AppStatusArea");
        Find<TextBlock>("ClockText").Text = "23:59";

        var measure = windowType.GetMethod("MeasureControls", BindingFlags.Instance | BindingFlags.NonPublic)!;
        double ContentWidth() => (double)measure.Invoke(window, null)!;
        var initial = ContentWidth();
        qq.Visibility = weChat.Visibility = clash.Visibility = Visibility.Visible;
        var expanded = ContentWidth();
        Check(expanded > initial + 108, "Three app icons and the separator should contribute to width.");
        Arrange(58 + expanded);
        var system = Find<StackPanel>("SystemArea");
        var quickSettings = Find<Button>("QuickSettingsButton");
        Check(system.Children.Count == 2 && system.Children[0] == quickSettings && system.Children[1] == clock &&
            Math.Abs(LeftOf(quickSettings) - LeftOf(system)) < 0.01,
            "The system strip should start with quick settings and end with the clock.");
        Check(LeftOf(qq) < LeftOf(weChat) && LeftOf(weChat) < LeftOf(clash) && RightOf(clash) <= RightOf(apps),
            "Application buttons should fit in order.");
        Check(Math.Abs(RightOf(clock) - 58 - expanded) < 0.01, "The clock must finish the strip.");
        compactBattery.Visibility = Visibility.Visible;
        Arrange(112 + expanded);
        Check(LeftOf(compactBattery) == 0 && LeftOf(hub) == 54 && LeftOf(toggle) == 90 &&
            ContentWidth() == expanded, "Battery must stay outside the system controls.");
        DockPanel.SetDock(Find<StackPanel>("HubGroup"), Dock.Right);
        clash.Visibility = Visibility.Collapsed;
        var reduced = ContentWidth();
        Arrange(112 + reduced);
        Check(reduced < expanded && Math.Abs(RightOf(clock) - LeftOf(compactBattery)) < 0.01 &&
            Math.Abs(RightOf(compactBattery) - LeftOf(hub)) < 0.01 &&
            Math.Abs(RightOf(hub) - LeftOf(toggle)) < 0.01, "The toggle must stay to the right of the hub.");

        Console.WriteLine("Central hub layout checks passed.");

        T Find<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
        double LeftOf(FrameworkElement element) => element.TranslatePoint(new Point(0, 0), root).X;
        double RightOf(FrameworkElement element) => LeftOf(element) + element.ActualWidth;

        void Arrange(double width)
        {
            root.Measure(new Size(width, 36));
            root.Arrange(new Rect(0, 0, width, 36));
        }
    }

    private static void Check(bool passed, string message)
    {
        if (!passed)
        {
            throw new InvalidOperationException(message);
        }
    }
}
