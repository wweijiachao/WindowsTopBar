#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false
#:property Nullable=enable

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xml.Linq;

internal static class ClockTemplateChecks
{
    // Measure only the isolated template in memory. No Window, HWND or power queries.
    [STAThread]
    public static void Main(string[] args)
    {
        var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        var floating = assembly.GetType("WindowsTopBar.FloatingWindow", true)!;
        var faceType = floating.GetNestedType("ClockFace", BindingFlags.NonPublic)!;
        var warningType = assembly.GetType("WindowsTopBar.BatteryWarning", true)!;
        object Face(int? percent, string warning) =>
            Activator.CreateInstance(faceType, "14:06", percent, Enum.Parse(warningType, warning))!;

        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var xml = XDocument.Load("src/WindowsTopBar/MainWindow.xaml").Descendants()
            .Single(element => (string?)element.Attribute(x + "Key") == "TopClockTemplate");
        xml.Attribute(x + "Key")!.Remove();
        xml.SetAttributeValue(XNamespace.Xmlns + "x", x.NamespaceName);
        var template = (DataTemplate)XamlReader.Parse(xml.ToString());
        var create = floating.GetMethod("CreateClockPresenter", BindingFlags.Static | BindingFlags.NonPublic)!;
        var presenter = (ContentPresenter)create.Invoke(null, [template, Face(null, "None")])!;

        Check(null);
        var springType = assembly.GetType("WindowsTopBar.ClockSpring", true)!;
        var sample = springType.GetMethod("Sample")!;
        var opacity = springType.GetMethod("Opacity")!;
        var start = Activator.CreateInstance(springType, 0d, 0d)!;
        double Position(object state) => (double)springType.GetProperty("Position")!.GetValue(state)!;
        var peak = 0d;
        foreach (var bounce in new[] { 0d, 0.25, 0.4 })
        {
            for (var i = 0; i <= 38; i++)
            {
                var state = sample.Invoke(start, [true, i / 100d, 0.38, bounce])!;
                var position = Position(state);
                if (bounce == 0.25) peak = Math.Max(peak, position);
                if (!double.IsFinite(position) || (bounce == 0 && position > 1) || (i == 38 && position != 1))
                    throw new InvalidOperationException("Invalid spring trajectory.");
                var fade = (double)opacity.Invoke(null, [true, 0d, position, i / 38d])!;
                foreach (var percent in new[] { 17, 100 })
                    CheckFrame(percent, position, fade);
                if (i == 8 && (!state.Equals(sample.Invoke(state, [false, 0d, 0.30, bounce])) ||
                    Position(sample.Invoke(state, [false, 0.30, 0.30, bounce])!) != 0))
                    throw new InvalidOperationException("Reversal lost initial state or missed endpoint.");
            }
        }
        var open = Activator.CreateInstance(springType, 1d, 0d)!;
        for (var i = 0; i <= 30; i++)
        {
            var state = sample.Invoke(open, [false, Math.Max(0d, i / 100d - 0.069), 0.231, 0.25])!;
            var position = Position(state);
            var fade = (double)opacity.Invoke(null, [false, 1d, position, i / 30d])!;
            CheckFrame(100, position, fade);
        }
        if (peak <= 1.05 || peak >= 1.12) throw new InvalidOperationException("Unexpected default overshoot.");
        presenter.Content = Face(17, "Low");
        Check(17);
        presenter.Content = Face(100, "Low");
        Check(100);
        presenter.Content = Face(5, "Critical");
        Check(5);
        presenter.Content = Face(null, "None");
        Check(null);
        Console.WriteLine("Clock battery visibility and percentage checks passed.");

        void CheckFrame(int percent, double position, double fade)
        {
            var frame = Face(percent, "Low");
            faceType.GetProperty("Progress")!.SetValue(frame, position);
            faceType.GetProperty("Fade")!.SetValue(frame, fade);
            presenter.Content = frame;
            Check(percent, fade);
        }

        void Check(int? percent, double? fade = null)
        {
            var size = new Size(160, 24);
            presenter.Measure(size);
            presenter.Arrange(new Rect(size));
            var panel = (StackPanel)template.FindName("NotchBattery", presenter);
            var label = panel.Children.OfType<TextBlock>().Single();
            var time = (TextBlock)template.FindName("NotchTime", presenter);
            var shape = (System.Windows.Shapes.Path)template.FindName("NotchShape", presenter);
            if (shape.Data is null || shape.Data.Bounds.Width > 160 ||
                Math.Abs(panel.Opacity - (fade ?? (percent.HasValue ? 1 : 0))) > 0.001)
                throw new InvalidOperationException("Clock outline or fade binding failed.");
            if (panel.Opacity > 0)
            {
                var timeRight = time.TranslatePoint(new Point(time.ActualWidth, 0), presenter).X;
                var batteryLeft = panel.TranslatePoint(new Point(), presenter).X;
                var edge = (160 + shape.Data.Bounds.Width) / 2 - 8;
                if (batteryLeft < timeRight || batteryLeft + panel.ActualWidth > edge + 0.5)
                    throw new InvalidOperationException($"Clock width {shape.Data.Bounds.Width}, time ends {timeRight}, battery at {batteryLeft} + {panel.ActualWidth}, edge {edge}, opacity {panel.Opacity}.");
            }
            if (panel.Visibility != (percent.HasValue ? Visibility.Visible : Visibility.Collapsed) ||
                (percent.HasValue && (label.Text != $"{percent}%" || label.ActualWidth <= 0 ||
                    panel.Children.OfType<Canvas>().Single().ActualWidth <= 0)))
                throw new InvalidOperationException($"Unexpected battery display at {percent}%.");
        }
    }
}
