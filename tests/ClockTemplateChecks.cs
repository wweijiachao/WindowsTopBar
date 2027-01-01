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
using System.Windows.Media;
using System.Windows.Media.Animation;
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
        var items = Array.CreateInstance(component, 4);
        items.SetValue(Emoji("outer", 1), 0);
        items.SetValue(Activator.CreateInstance(Model("NotchBattery")), 1);
        var preview = Emoji("preview", 0);
        component.GetProperty("PreviewOnly")!.SetValue(preview, true);
        items.SetValue(preview, 2);
        var codex = Activator.CreateInstance(component, "codex", Enum.Parse(side, "Left"), 10, 48d, "NotchCodexTemplate")!;
        component.GetProperty("PreviewOnly")!.SetValue(codex, true);
        items.SetValue(codex, 3);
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
        Set("battery", null, 0);
        var normalReservation = Reservation();
        var codexSlot = slots[3];
        object Status(string glyph, int count, bool badge, double speed = 0, int? before = null) =>
            Activator.CreateInstance(Model("NotchCodexStatus"), Enum.Parse(Model("CodexGlyph"), glyph),
                count, badge, speed, before)!;
        var motion = Model("NotchCodexMotion");
        var createRotation = motion.GetMethod("CreateRotation", BindingFlags.Static | BindingFlags.NonPublic)!;
        double SampleAt(DoubleAnimationUsingKeyFrames animation, int milliseconds)
        {
            var clock = animation.CreateClock();
            clock.Controller!.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(milliseconds), TimeSeekOrigin.BeginTime);
            var value = animation.GetCurrentValue(0d, 0d, clock);
            clock.Controller.Remove();
            return value;
        }
        var spin = (DoubleAnimationUsingKeyFrames)createRotation.Invoke(null, [1d])!;
        if (Math.Abs(SampleAt(spin, 600) - 30) > 0.01 || Math.Abs(SampleAt(spin, 1200) - 60) > 0.01 ||
            Math.Abs(SampleAt(spin, 2700) - 60) > 0.01 || SampleAt(spin, 100) >= 5 ||
            SampleAt(spin, 1100) <= 55 || Math.Abs(SampleAt(spin, 3400) - 90) > 0.01)
            throw new Exception("Unexpected Codex rotation.");
        var checkOpacity = motion.GetMethod("CheckOpacity", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var speed in new[] { 0.25, 1, 3 })
        {
            var fade = (DoubleAnimationUsingKeyFrames)checkOpacity.Invoke(null, [0d, speed])!;
            if (SampleAt(fade, 1000) != 1 || SampleAt(fade, 1980) is <= 0 or >= 1 || SampleAt(fade, 2000) != 0)
                throw new Exception("The check should disappear before the working count changes.");
        }
        T Part<T>(string name) where T : FrameworkElement => (T)codexSlot.ContentTemplate.FindName(name, codexSlot);
        foreach (var badge in new[] { false, true })
        {
            Set("codex", Status("Working", 12, badge));
            Set("battery", Battery(17));
            Run(45);
            Check(192, -5, 17, 1);
            if (Part<System.Windows.Shapes.Path>("Working").Data.Bounds.IsEmpty ||
                Part<TextBlock>("Count").Text != "9+" || Part<TextBlock>("Count").FontSize != (badge ? 9 : 12))
                throw new Exception("Missing mark or wrong count style.");
            var back = Part<Border>("CountBack");
            var glyphs = Part<Grid>("CodexGlyphs");
            if ((Left(back) < Left(glyphs) + glyphs.ActualWidth) != badge ||
                back.TranslatePoint(new Point(0, back.ActualHeight), surface).Y > 24)
                throw new Exception("Count placement or bottom edge incorrect.");
            foreach (var (glyph, value, label, brush) in new[] {
                ("Done", 2, "2", "NotchSuccess"), ("Stopped", 0, "", "NotchSecondary"),
                ("Failed", 0, "", "NotchCritical"), ("Quota", 18, "18%", "NotchWarning"),
                ("Quota", 5, "5%", "NotchCritical"), ("Working", 1, "", "NotchPrimary") })
            {
                Set("codex", Status(glyph, value, badge));
                Check(192, -5, 17, 1);
                var icon = Part<FrameworkElement>(glyph);
                var part = icon is Grid group ? (System.Windows.Shapes.Shape)group.Children[0] : (System.Windows.Shapes.Shape)icon;
                if (icon.Opacity != 1 || (part.Fill ?? part.Stroke) != surface.FindResource(brush) ||
                    Part<TextBlock>("Count").Text != label ||
                    (Part<Border>("CountBack").Visibility == Visibility.Visible) != (label.Length != 0))
                    throw new Exception($"Unexpected Codex state {glyph} / {label}.");
            }
            foreach (var (kind, oldCount, left, expected) in new[] {
                ("Working", 0, 3, "3"), ("Done", 3, 2, "3"), ("Working", 3, 2, "2"), ("Done", 2, 1, "2"),
                ("Working", 2, 1, ""), ("Done", 1, 0, ""), ("Done", 3, 0, "3"),
                ("Stopped", 3, 2, "2"), ("Failed", 3, 2, "2") })
            {
                Set("codex", Status(kind, left, badge, before: oldCount));
                Check(192, -5, 17, 1);
                if (Part<TextBlock>("Count").Text != expected)
                    throw new Exception($"Incorrect count for {kind}, {left} remaining.");
            }
            Set("codex", null);
            Set("battery", null);
            Run(40);
            Check(88, 0, null, 0);
        }
        move.Invoke(view, [1d]);
        Set("codex", Status("Working", 3, false, 1), 0);
        Check(136, 24, null, 1);
        var mark = Part<FrameworkElement>("Working");
        var transforms = (TransformGroup)mark.RenderTransform;
        var rotation = (RotateTransform)transforms.Children[0];
        if (!rotation.HasAnimatedProperties || transforms.Children.OfType<TranslateTransform>().Any())
            throw new Exception("The working mark should rotate in place.");
        Set("codex", Status("Working", 3, true, 1));
        Frame();
        if (!rotation.HasAnimatedProperties || transforms != Part<FrameworkElement>("Working").RenderTransform)
            throw new Exception("Badge switch interrupted the working icon.");
        move.Invoke(view, [0d]);
        if (rotation.HasAnimatedProperties) throw new Exception("Hidden notch kept rotating.");
        move.Invoke(view, [1d]);
        Set("codex", Status("Done", 2, true, 1, before: 3));
        Frame();
        if (rotation.HasAnimatedProperties || !transforms.Children[1].HasAnimatedProperties ||
            !Part<FrameworkElement>("Done").HasAnimatedProperties || Part<TextBlock>("Count").Text != "3")
            throw new Exception("Working mark did not hand off to the check.");
        Set("codex", Status("Working", 2, true, 0));
        Frame();
        if (rotation.HasAnimatedProperties || mark.Opacity != 1 ||
            Part<FrameworkElement>("Done").Opacity != 0 || Part<TextBlock>("Count").Text != "2")
            throw new Exception("Disabling animations did not settle the icon.");
        Set("codex", null, 0);
        Check(88, 0, null, 0);
        if (Reservation() != normalReservation) throw new Exception("Codex preview changed daily clearance.");
        Console.WriteLine("Clock template, content, side ordering, reversals and animation checks passed.");
    }
}
