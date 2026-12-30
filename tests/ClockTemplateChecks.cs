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
        Type Model(string name) => assembly.GetType("WindowsTopBar." + name, true)!;
        var side = Model("NotchSide");
        var component = Model("NotchComponent");
        var warningType = Model("BatteryWarning");
        object Battery(int percent) => Activator.CreateInstance(Model("NotchBatteryStatus"), percent,
            Enum.Parse(warningType, percent <= 10 ? "Critical" : "Low"))!;
        object Emoji(string id, int order) => Activator.CreateInstance(component, id,
            Enum.Parse(side, "Left"), order, 28d, "NotchEmojiTemplate")!;
        var items = Array.CreateInstance(component, 3);
        items.SetValue(Emoji("outer", 1), 0);
        items.SetValue(Activator.CreateInstance(Model("NotchBattery")), 1);
        var preview = Emoji("preview", 0);
        component.GetProperty("PreviewOnly")!.SetValue(preview, true);
        items.SetValue(preview, 2);
        var layoutType = Model("NotchLayout");
        var layout = Activator.CreateInstance(layoutType, [items])!;
        var hostWidth = (int)layoutType.GetProperty("HostWidth")!.GetValue(layout)!;
        var size = new Size(hostWidth, 28);
        var set = layoutType.GetMethod("Set")!;
        var advance = layoutType.GetMethod("Advance")!;

        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var xml = XDocument.Load("src/WindowsTopBar/MainWindow.xaml").Descendants()
            .Single(element => (string?)element.Attribute(x + "Key") == "TopClockTemplate");
        xml.Attribute(x + "Key")!.Remove();
        xml.SetAttributeValue(XNamespace.Xmlns + "x", x.NamespaceName);
        var template = (DataTemplate)XamlReader.Parse(xml.ToString());
        var viewType = Model("NotchView");
        var view = Activator.CreateInstance(viewType, template, layout)!;
        var presenter = (ContentPresenter)viewType.GetProperty("Root")!.GetValue(view)!;
        var update = viewType.GetMethod("Update")!;
        var surface = (Grid)template.FindName("NotchSurface", presenter);
        var time = (TextBlock)template.FindName("NotchTime", presenter);
        var shape = (System.Windows.Shapes.Path)template.FindName("NotchShape", presenter);
        var slots = surface.Children.OfType<ContentPresenter>().ToArray();
        var now = 0d;
        var bounce = 0.25;
        void Set(string id, object? value, double speed = 1) => set.Invoke(layout, [id, value, now, speed, bounce]);
        void Frame()
        {
            advance.Invoke(layout, [now, bounce]);
            update.Invoke(view, [layout, "14:06"]);
            // This detached visual tree has no dispatcher layout pass.
            surface.InvalidateMeasure();
            presenter.InvalidateMeasure();
            presenter.Measure(size);
            presenter.Arrange(new Rect(size));
            var width = shape.Data.Bounds.Width;
            if (width > hostWidth || width < 70 || !double.IsFinite(width)) throw new Exception("Invalid outline.");
            var edge = (hostWidth - width) / 2 + 8;
            var visible = slots.Where(slot => slot.Visibility == Visibility.Visible && slot.Opacity > 0)
                .Cast<FrameworkElement>().Append(time).OrderBy(Left);
            foreach (var visual in visible)
            {
                var left = Left(visual);
                if (visual.ActualWidth <= 0 || left < edge - 0.5 || left + visual.ActualWidth > (hostWidth + width) / 2 - 7.5)
                    throw new Exception($"Overlap or clipping at {now}, width={width}, edge={edge}, left={left}, size={visual.ActualWidth}");
                edge = left + visual.ActualWidth;
            }
        }
        double Left(FrameworkElement element) => element.TranslatePoint(new Point(), presenter).X;
        void Run(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                now += 0.01;
                Frame();
            }
        }
        void Check(double width, double shift, int? percent, int stars)
        {
            Frame();
            if (Math.Abs(shape.Data.Bounds.Width - width) > 0.001 ||
                Math.Abs(Left(time) + time.ActualWidth / 2 - hostWidth / 2d - shift) > 0.01 ||
                slots.Count(slot => slot.Visibility == Visibility.Visible && slot.Opacity == 1) !=
                    stars + (percent.HasValue ? 1 : 0))
                throw new Exception($"Wrong settled layout for {width} / {shift} at {now}");
            if (percent.HasValue)
            {
                var slot = slots.Single(s => s.Content?.GetType().Name == "NotchBatteryStatus");
                var panel = (StackPanel)slot.ContentTemplate.FindName("NotchBattery", slot);
                if (panel.Children.OfType<TextBlock>().Single().Text != $"{percent}%" ||
                    panel.Children.OfType<Canvas>().Single().ActualWidth <= 0)
                    throw new Exception("Battery icon or percentage missing.");
            }
        }

        int Reservation() => (int)layoutType.GetProperty("ReservedWidth")!.GetValue(layout)!;
        Check(88, 0, null, 0);
        // Sample the real transforms in the detached template, including reversals.
        var revealType = Model("NotchReveal");
        var reveal = Activator.CreateInstance(revealType)!;
        var request = revealType.GetMethod("Set")!;
        var tick = revealType.GetMethod("Advance")!;
        var move = viewType.GetMethod("SetReveal")!;
        void Show(bool shown, double at, double speed = 1) =>
            request.Invoke(reveal, [shown, at, speed, 0.25]);
        double Sample(double at)
        {
            tick.Invoke(reveal, [at]);
            var position = (double)revealType.GetProperty("Position")!.GetValue(reveal)!;
            move.Invoke(view, [position]);
            var top = shape.TranslatePoint(new Point(), presenter).Y;
            var bottom = shape.TranslatePoint(new Point(0, 24), presenter).Y;
            var textHeight = time.TranslatePoint(new Point(0, time.ActualHeight), presenter).Y -
                time.TranslatePoint(new Point(), presenter).Y;
            if (!double.IsFinite(position) || top > 0.001 || bottom > size.Height ||
                Math.Abs(bottom - position * 24) > 0.01 || Math.Abs(textHeight - time.ActualHeight) > 0.01)
                throw new Exception($"Detached edge, clipped bounce or distorted text at {position}.");
            return position;
        }
        Show(true, 0, 0);
        Show(false, 0);
        if (Sample(0.075) is <= 0 or >= 1 || Sample(0.15) != 0 || surface.Opacity != 0)
            throw new Exception("Pointer hide did not slide out completely.");
        Show(true, 1);
        var revealPeak = Enumerable.Range(0, 33).Max(i => Sample(1 + i * 0.01));
        if (revealPeak <= 1 || Sample(1.33) != 1 || surface.Opacity != 1)
            throw new Exception("Missing pointer return bounce.");
        Show(false, 2, 0);
        Show(true, 2, 0.75);
        var before = Sample(2.05);
        Show(false, 2.05, 0.75);
        if (Sample(2.05) != before || Sample(2.26) != 0)
            throw new Exception("Pointer reentry jumped or missed its target.");
        Show(true, 3, 0);
        if (Sample(3) != 1) throw new Exception("Immediate restore failed.");
        if (Reservation() >= hostWidth) throw new Exception("Hidden preview consumes panel clearance.");
        var springType = assembly.GetType("WindowsTopBar.ClockSpring", true)!;
        var sample = springType.GetMethod("Sample")!;
        var start = Activator.CreateInstance(springType, 0d, 0d)!;
        double Position(object state) => (double)springType.GetProperty("Position")!.GetValue(state)!;
        var peak = 0d;
        foreach (var strength in new[] { 0d, 0.25, 0.4 })
        {
            bounce = strength;
            for (var i = 0; i <= 38; i++)
            {
                var state = sample.Invoke(start, [true, i / 100d, 0.38, bounce])!;
                var position = Position(state);
                if (bounce == 0.25) peak = Math.Max(peak, position);
                if (!double.IsFinite(position) || (bounce == 0 && position > 1) || (i == 38 && position != 1))
                    throw new InvalidOperationException("Invalid spring trajectory.");
                if (i == 8 && (!state.Equals(sample.Invoke(state, [false, 0d, 0.30, bounce])) ||
                    Position(sample.Invoke(state, [false, 0.30, 0.30, bounce])!) != 0))
                    throw new InvalidOperationException("Reversal lost initial state or missed endpoint.");
            }

            foreach (int percent in new[] { 17, 100 })
            {
                Set("battery", Battery(percent));
                Run(40);
                Check(144, -29, percent, 0);
                Set("preview", "⭐");
                Run(40);
                Check(172, -15, percent, 1);
                Set("battery", null);
                Run(32);
                Check(116, 14, null, 1);
                Set("preview", null);
                Set("battery", Battery(percent));
                Run(40);
                Check(144, -29, percent, 0);
                Set("battery", null);
                Run(32);
                Check(88, 0, null, 0);
                Set("preview", "⭐");
                Set("battery", Battery(percent));
                Run(40);
                Check(172, -15, percent, 1);
                Set("outer", "⭐");
                Run(40);
                Check(200, -1, percent, 2);
                if (Left(slots[2]) >= Left(slots[1])) throw new Exception("Incorrect same-side ordering.");
                Set("preview", null);
                Run(12);
                Set("preview", "⭐");
                Set("battery", null);
                Run(7);
                Set("battery", Battery(5));
                Run(40);
                Check(200, -1, 5, 2);
                Set("battery", null);
                Set("preview", null);
                Set("outer", null);
                Run(32);
                Check(88, 0, null, 0);
            }
        }
        if (peak <= 1.05 || peak >= 1.12) throw new Exception("Unexpected default overshoot.");
        Set("preview", "⭐", 0);
        Set("battery", Battery(17), 0);
        Check(172, -15, 17, 1);
        if (Reservation() != hostWidth) throw new Exception("Visible preview lost its clearance.");
        Set("battery", Battery(5));
        Check(172, -15, 5, 1);
        if ((bool)layoutType.GetProperty("Animating")!.GetValue(layout)!)
            throw new Exception("Updating a visible component restarted animation.");
        Set("preview", null);
        Run(10);
        layoutType.GetMethod("Finish")!.Invoke(layout, null);
        Check(144, -29, 5, 0);
        var plugged = Activator.CreateInstance(Model("NotchBatteryStatus"), 90, Enum.Parse(warningType, "None"))!;
        var charging = Activator.CreateInstance(Model("NotchBatteryStatus"), 89, Enum.Parse(warningType, "None"))!;
        charging.GetType().GetProperty("Charging")!.SetValue(charging, true);
        Set("battery", charging);
        Check(144, -29, 89, 0);
        var batterySlot = slots.Single(slot => slot.Content == charging);
        var bolt = (FrameworkElement)batterySlot.ContentTemplate.FindName("NotchBolt", batterySlot);
        if (bolt.Visibility != Visibility.Visible) throw new Exception("Missing charging bolt.");
        Set("battery", plugged);
        Check(144, -29, 90, 0);
        if (bolt.Visibility != Visibility.Collapsed || (bool)layoutType.GetProperty("Animating")!.GetValue(layout)!)
            throw new Exception("Stopping charging should clear the bolt and keep the battery visible.");
        void CheckColor(object battery, int percent, string key)
        {
            Set("battery", battery);
            Check(144, -29, percent, 0);
            var panel = (StackPanel)batterySlot.ContentTemplate.FindName("NotchBattery", batterySlot);
            var label = panel.Children.OfType<TextBlock>().Single();
            var icon = panel.Children.OfType<Canvas>().Single();
            var brush = surface.FindResource(key);
            if (label.Foreground != brush || time.Foreground != surface.FindResource("NotchPrimary") ||
                shape.Fill != surface.FindResource("NotchBackground"))
                throw new Exception($"Unexpected text or background for {key}.");
            foreach (var part in icon.Children.OfType<System.Windows.Shapes.Shape>())
                if ((part.Stroke ?? part.Fill) != brush)
                    throw new Exception($"Battery icon and text use different colors for {key}.");
        }
        CheckColor(charging, 89, "NotchSuccess");
        CheckColor(plugged, 90, "NotchSecondary");
        CheckColor(Battery(17), 17, "NotchWarning");
        CheckColor(Battery(5), 5, "NotchCritical");
        CheckColor(plugged, 90, "NotchSecondary");
        Console.WriteLine("Clock template, content, side ordering, reversals and animation checks passed.");
    }
}
