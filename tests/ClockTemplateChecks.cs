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
        var items = Array.CreateInstance(component, 6);
        items.SetValue(Emoji("outer", 1), 0);
        items.SetValue(Activator.CreateInstance(Model("NotchBattery")), 1);
        var preview = Emoji("preview", 0);
        component.GetProperty("PreviewOnly")!.SetValue(preview, true);
        items.SetValue(preview, 2);
        items.SetValue(Activator.CreateInstance(Model("NotchCodex")), 3);
        items.SetValue(Activator.CreateInstance(Model("NotchCodexWindow")), 4);
        items.SetValue(Activator.CreateInstance(Model("NotchQuotaLookup")), 5);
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
        static void Remeasure(DependencyObject visual)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
                Remeasure(VisualTreeHelper.GetChild(visual, i));
            if (visual is UIElement element) element.InvalidateMeasure();
        }
        void Frame()
        {
            advance.Invoke(layout, [now, bounce]);
            update.Invoke(view, [layout, "14:06"]);
            // This detached visual tree has no dispatcher layout pass.
            Remeasure(presenter);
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
                    throw new Exception($"Overlap or clipping at {now}, width={width}, edge={edge}, left={left}, size={visual.ActualWidth}, " +
                        string.Join(", ", slots.Where(s => s.Opacity > 0).Select(s => $"{s.Content} at {Left(s)}, w={s.ActualWidth}, opacity={s.Opacity}")));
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
        double SampleAt(DoubleAnimationBase animation, int milliseconds)
        {
            var clock = animation.CreateClock();
            clock.Controller!.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(milliseconds), TimeSeekOrigin.BeginTime);
            var value = animation.GetCurrentValue(0d, 0d, clock);
            clock.Controller.Remove();
            return value;
        }
        var spin = (DoubleAnimationUsingKeyFrames)createRotation.Invoke(null, [1d])!;
        var pulse = (DoubleAnimation)viewType.GetMethod("CreateQuotaPulse", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [1d])!;
        if (pulse.BeginTime != TimeSpan.FromMilliseconds(380) || pulse.RepeatBehavior.Count != 3 ||
            !pulse.AutoReverse || pulse.FillBehavior != FillBehavior.Stop || pulse.EasingFunction is not SineEase)
            throw new Exception("Quota pulse timing or easing changed.");
        for (var i = 0; i < 3; i++)
        {
            // SeekAlignedToLastTick measures time relative to BeginTime.
            var pulseStart = 720 * i;
            if (Math.Abs(SampleAt(pulse, pulseStart + 360) - 0.45) > 0.001 || SampleAt(pulse, pulseStart + 719) < 0.99)
                throw new Exception("Quota pulse did not dim and recover.");
        }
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
        void CheckTask(int space, bool battery)
        {
            Check(88 + space + (battery ? 56 : 0), space / 2d - (battery ? 29 : 0), battery ? 17 : null, 1);
            var inset = Left(Part<Grid>("CodexGlyphs")) - (hostWidth - shape.Data.Bounds.Width) / 2;
            var gap = Left(time) - Left(codexSlot) - codexSlot.ActualWidth;
            if (Math.Abs(inset - (battery ? 21.5 : 22.5)) > 1 || Math.Abs(gap - 7.25) > 1)
                throw new Exception($"Uneven Codex spacing: inset={inset}, gap={gap}.");
        }
        foreach (var badge in new[] { false, true })
        {
            Set("codex", Status("Working", 1, badge));
            Run(45);
            CheckTask(20, false);
            Set("codex", Status("Working", 12, badge));
            for (int i = 0; i < 40; i++)
            {
                Run(1);
                if (codexSlot.Opacity != 1 || Math.Abs(Left(Part<Grid>("CodexGlyphs")) - Left(codexSlot)) > 0.1)
                    throw new Exception("Adding a count hid or clipped the working mark.");
            }
            CheckTask(badge ? 30 : 40, false);
            Set("battery", Battery(17));
            Run(45);
            CheckTask(badge ? 30 : 40, true);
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
                ("Failed", 0, "", "NotchCritical"), ("Working", 1, "", "NotchPrimary") })
            {
                Set("codex", Status(glyph, value, badge), 0);
                CheckTask(label.Length == 0 ? 20 : badge ? 26 : 32, true);
                var icon = Part<FrameworkElement>(glyph);
                var part = icon is Grid group ? (System.Windows.Shapes.Shape)group.Children[0] : (System.Windows.Shapes.Shape)icon;
                if (icon.Opacity != 1 || (part.Fill ?? part.Stroke) != surface.FindResource(brush) ||
                    Part<TextBlock>("Count").Text != label ||
                    (Part<Border>("CountBack").Visibility == Visibility.Visible) != (label.Length != 0))
                    throw new Exception($"Unexpected Codex state {glyph} / {label}.");
            }
            foreach (var (kind, oldCount, left, expected) in new[] {
                ("Working", 0, 3, "3"), ("Done", 3, 2, "3"), ("Working", 3, 2, "2"), ("Done", 2, 1, "2"),
                ("Working", 2, 1, ""), ("Done", 1, 0, ""), ("Working", 0, 3, "3"), ("Done", 3, 0, "3"),
                ("Stopped", 3, 2, "2"), ("Failed", 3, 2, "2") })
            {
                Set("codex", Status(kind, left, badge, before: oldCount));
                if (kind == "Done" && (bool)layoutType.GetProperty("Animating")!.GetValue(layout)!)
                    throw new Exception("Checkmark changed the slot width before the count changed.");
                Run(40);
                CheckTask(expected.Length == 0 ? 20 : badge ? 26 : 32, true);
                if (Part<TextBlock>("Count").Text != expected)
                    throw new Exception($"Incorrect count for {kind}, {left} remaining.");
            }
            Set("codex", null);
            Set("battery", null);
            Run(40);
            Check(88, 0, null, 0);
        }
        var selectQuota = Model("CodexQuota").GetMethod("Select")!;
        object? SelectQuota(int? hours, int? week) => selectQuota.Invoke(null, [hours, week, Type.Missing, Type.Missing]);
        if (SelectQuota(null, null) != null || SelectQuota(21, 80) != null || SelectQuota(-1, null) != null)
            throw new Exception("Unknown or healthy quota produced a warning.");
        void SetQuota(int? hours, int? week, double speed = 1)
        {
            var quota = SelectQuota(hours, week)!;
            int remaining = (int)quota.GetType().GetProperty("Remaining")!.GetValue(quota)!;
            var status = Status("Quota", remaining, true);
            status.GetType().GetProperty("Quota")!.SetValue(status, quota);
            Set("codex", status, speed);
            Set("codexWindow", quota, speed);
        }
        var alert = Status("Quota", 18, false, 1);
        var warning = SelectQuota(18, null);
        alert.GetType().GetProperty("Quota")!.SetValue(alert, warning);
        alert.GetType().GetProperty("ReminderStart")!.SetValue(alert, 1L);
        Set("codex", alert, 0);
        Set("codexWindow", warning, 0);
        Frame();
        if (!codexSlot.HasAnimatedProperties || !slots[4].HasAnimatedProperties || time.HasAnimatedProperties ||
            slots.Single(slot => slot.ContentTemplate == surface.FindResource("NotchBatteryTemplate")).HasAnimatedProperties)
            throw new Exception("Pulse should target both parts of the quota reminder only.");
        Set("codex", Status("Working", 1, false), 0);
        Set("codexWindow", null, 0);
        Frame();
        if (codexSlot.HasAnimatedProperties || slots[4].HasAnimatedProperties)
            throw new Exception("Pulse continued during work.");
        Set("codex", null, 0);
        Frame();
        foreach (var (hours, week, expected, label, brush) in new (int?, int?, string, string, string)[] {
            (18, null, "5h", "18%", "NotchWarning"), (null, 5, "week", "5%", "NotchCritical"),
            (8, 16, "5h", "8%", "NotchCritical"), (18, 11, "week", "11%", "NotchWarning"),
            (10, 10, "5h", "10%", "NotchCritical"), (21, 20, "week", "20%", "NotchWarning"),
            (null, 0, "week", "0%", "NotchCritical") })
        {
            SetQuota(hours, week);
            Run(45);
            var compact = expected == "5h";
            Check(compact ? 154 : 168, compact ? 33 : 40, null, 2);
            var title = (TextBlock)slots[4].ContentTemplate.FindName("QuotaWindow", slots[4]);
            var gauge = Part<System.Windows.Shapes.Path>("Quota");
            var count = Part<TextBlock>("Count");
            if (title.Text != expected || title.FontSize != 11 || count.Text != label || count.FontSize != 12 ||
                title.Foreground != surface.FindResource(brush) || gauge.Stroke != title.Foreground ||
                count.Foreground != title.Foreground || gauge.Opacity != 1 || Left(title) + title.ActualWidth >= Left(gauge))
                throw new Exception($"Incorrect quota display for {hours} / {week}.");
            var inset = Left(title) - (hostWidth - shape.Data.Bounds.Width) / 2;
            var gap = Left(gauge) - Left(title) - title.ActualWidth;
            if (Math.Abs(inset - 23) > 0.6 || Math.Abs(gap - 5) > 0.6)
                throw new Exception($"Uneven spacing for {expected} {label}: inset={inset}, gap={gap}.");
            Set("battery", Battery(17));
            Run(45);
            Check(compact ? 210 : 224, compact ? 4 : 11, 17, 2);
            Set("codex", null);
            Set("codexWindow", null);
            Set("battery", null);
            Run(40);
            Check(88, 0, null, 0);
        }
        foreach (var strength in new[] { 0d, 0.25, 0.4 })
        {
            bounce = strength;
            SetQuota(null, 5, 0);
            Check(168, 40, null, 2);
            var quotaReservation = Reservation();
            Set("codex", Status("Working", 1, false));
            Set("codexWindow", null);
            Run(45);
            CheckTask(20, false);
            if (Reservation() >= quotaReservation) throw new Exception("Quota space not released during work.");
            Set("codex", Status("Done", 0, false, before: 1));
            Run(45);
            CheckTask(20, false);
            SetQuota(null, 5);
            Run(45);
            Check(168, 40, null, 2);
            Set("codex", Status("Stopped", 0, false));
            Set("codexWindow", null);
            Set("battery", Battery(17));
            Run(45);
            CheckTask(20, true);
            SetQuota(18, null);
            Run(45);
            Check(210, 4, 17, 2);
            Set("battery", null, 0);
            Set("codexWindow", null, 0);
            Set("codex", Status("Working", 3, false), 0);
            SetQuota(18, null);
            Set("battery", Battery(17));
            Run(12);
            SetQuota(18, 5);
            Run(40);
            Check(224, 11, 17, 2);
            SetQuota(18, null);
            Frame();
            if (shape.Data.Bounds.Width != 224 || (double)layoutType.GetProperty("TargetWidth")!.GetValue(layout)! != 210)
                throw new Exception("Resizing must preserve the current width and update the avoidance target immediately.");
            Run(15);
            var midway = shape.Data.Bounds.Width;
            SetQuota(null, 5);
            Frame();
            if (midway is <= 210 or >= 224 || Math.Abs(shape.Data.Bounds.Width - midway) > 0.001)
                throw new Exception("Quota width jumped during a reversal.");
            Run(45);
            Check(224, 11, 17, 2);
            SetQuota(8, 16);
            Run(45);
            Check(210, 4, 17, 2);
            SetQuota(null, 20);
            Run(45);
            Check(224, 11, 17, 2);
            SetQuota(18, null, 0);
            Check(210, 4, 17, 2);
            Set("codexWindow", null);
            Set("codex", Status("Working", 3, true));
            Run(40);
            CheckTask(26, true);
            Set("battery", null);
            Set("codex", null);
            Run(40);
            foreach (var frames in new[] { 1, 5, 9, 13 })
            {
                SetQuota(18, null);
                Run(frames);
                SetQuota(null, 5);
                Run(45);
                Check(168, 40, null, 2);
                Set("codex", null, 0);
                Set("codexWindow", null, 0);
            }
            SetQuota(null, 20);
            Set("battery", Battery(17));
            Run(45);
            Check(224, 11, 17, 2);
            Set("codex", null);
            Set("codexWindow", null);
            Set("battery", null);
            Run(40);
            Check(88, 0, null, 0);
        }
        move.Invoke(view, [1d]);
        Set("codex", Status("Working", 3, false, 1), 0);
        CheckTask(32, false);
        if (Reservation() <= normalReservation || Reservation() >= hostWidth)
            throw new Exception("Live Codex should reserve only its own space.");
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
        var pageType = Model("QuotaPage");
        object[] Pages(int hours, int week, string mode) =>
            ((System.Collections.IEnumerable)pageType.GetMethod("Sequence")!
                .Invoke(null, [hours, week, Enum.Parse(Model("ResetPreview"), mode)])!).Cast<object>().ToArray();
        string Sequence(int hours, int week, string mode) => string.Join("/", Pages(hours, week, mode)
            .Select(page => $"{pageType.GetProperty("Window")!.GetValue(page)} {pageType.GetProperty("Label")!.GetValue(page)}"));
        if (Sequence(68, 8, "Never") != "5h 68%/week 8%" ||
            Sequence(68, 8, "Always") != "5h 68%/5h 1小时25分/week 8%/week 2天4小时" ||
            Sequence(68, 8, "LowOnly") != "5h 68%/week 8%/week 2天4小时" ||
            Sequence(20, 21, "LowOnly") != "5h 20%/5h 1小时25分/week 21%" ||
            Pages(68, 42, "LowOnly").Length != 2 || Pages(18, 5, "LowOnly").Length != 4)
            throw new Exception("Unexpected quota preview order or reset policy.");
        var samplePage = Pages(18, 5, "LowOnly")[0];
        DoubleAnimation? Transition(object page) => (DoubleAnimation?)pageType.GetMethod("Transition")!.Invoke(page, null);
        var enterPage = Transition(samplePage)!;
        pageType.GetProperty("Leaving")!.SetValue(samplePage, true);
        var leavePage = Transition(samplePage)!;
        if (enterPage.BeginTime != TimeSpan.FromMilliseconds(190) || SampleAt(enterPage, 190) != 1 ||
            SampleAt(leavePage, 0) != 1 || SampleAt(leavePage, 120) != 0)
            throw new Exception("Quota page did not fade in and out.");
        var pageSlot = slots[5];
        T PagePart<T>(string name) where T : FrameworkElement => (T)pageSlot.ContentTemplate.FindName(name, pageSlot);
        var pageMotion = pageType.GetProperty("Motion")!;
        DoubleAnimation? Slide(object page) => (DoubleAnimation?)pageType.GetMethod("Slide")!.Invoke(page, null);
        foreach (var (style, exitX) in new[] { ("RightOutLeftIn", 6), ("LeftOutLeftIn", -6), ("Fade", 0) })
        {
            var motionPage = Pages(68, 8, "LowOnly")[0];
            pageMotion.SetValue(motionPage, Enum.Parse(pageMotion.PropertyType, style));
            foreach (var leaving in new[] { false, true })
            {
                pageType.GetProperty("Leaving")!.SetValue(motionPage, leaving);
                var slide = Slide(motionPage);
                if (exitX == 0)
                {
                    if (slide != null) throw new Exception("Fade-only mode moved the row.");
                    continue;
                }
                var fade = Transition(motionPage)!;
                var duration = leaving ? 120 : 190;
                if (slide == null || slide.BeginTime != fade.BeginTime || slide.Duration != fade.Duration ||
                    SampleAt(slide, 0) != (leaving ? 0 : -6) || SampleAt(slide, duration) != (leaving ? exitX : 0) ||
                    Math.Abs(SampleAt(slide, duration / 2) - (leaving ? exitX : -6) / 2d) > 0.001)
                    throw new Exception($"Incorrect quota slide for {style}, leaving={leaving}.");
            }
            pageType.GetProperty("Speed")!.SetValue(motionPage, 0d);
            if (Slide(motionPage) != null) throw new Exception("Slide remained active with animations disabled.");
        }
        // Check a fresh entry and replay after the previous row held its last animated value.
        foreach (var (strength, speed) in new[] { (0.25, 0.75), (0.25, 1d), (0d, 1d), (0.4, 1d) })
        {
            bounce = strength;
            var lookup = Pages(68, 8, "LowOnly");
            var style = Enum.Parse(pageMotion.PropertyType, "RightOutLeftIn");
            foreach (var page in lookup)
            {
                pageType.GetProperty("Speed")!.SetValue(page, speed);
                pageMotion.SetValue(page, style);
            }
            Set("quotaLookup", lookup[0], speed);
            var previousOpacity = 0d;
            for (var frame = 0; frame < 60; frame++)
            {
                Run(1);
                var firstRow = PagePart<StackPanel>("QuotaPage");
                if (firstRow.HasAnimatedProperties || firstRow.RenderTransform != Transform.Identity ||
                    firstRow.Opacity != 1 || pageSlot.Opacity < previousOpacity)
                    throw new Exception($"First quota page flickered at bounce={bounce}, frame={frame}, " +
                        $"rowAnimated={firstRow.HasAnimatedProperties}, row={firstRow.Opacity}, slot={previousOpacity} -> {pageSlot.Opacity}.");
                previousOpacity = pageSlot.Opacity;
            }
            if (previousOpacity != 1) throw new Exception("First quota page never fully appeared.");
            var outgoing = Pages(68, 8, "LowOnly")[0];
            pageMotion.SetValue(outgoing, style);
            pageType.GetProperty("Speed")!.SetValue(outgoing, speed);
            pageType.GetProperty("Leaving")!.SetValue(outgoing, true);
            Set("quotaLookup", outgoing, speed);
            Frame();
            if (!PagePart<StackPanel>("QuotaPage").HasAnimatedProperties ||
                PagePart<StackPanel>("QuotaPage").RenderTransform is not TranslateTransform { HasAnimatedProperties: true })
                throw new Exception("The first quota page lost its fade-out.");
            if (Left(pageSlot) + pageSlot.ActualWidth + 6 > Left(time))
                throw new Exception("Rightward quota exit overlaps the clock.");
            Set("quotaLookup", lookup[1], speed);
            Run(60);
            if (!PagePart<StackPanel>("QuotaPage").HasAnimatedProperties || PagePart<TextBlock>("Period").Text != "week" ||
                PagePart<StackPanel>("QuotaPage").RenderTransform is not TranslateTransform { HasAnimatedProperties: true })
                throw new Exception("Subsequent quota pages lost their transition.");
            if (Left(pageSlot) + pageSlot.ActualWidth + 6 > Left(time))
                throw new Exception("Rightward week exit overlaps the clock.");
            Set("quotaLookup", null);
            Run(40);
        }
        Set("battery", Battery(17), 0);
        Set("codex", Status("Working", 1, false), 0);
        Frame();
        Set("codex", null);
        var previousColor = "";
        var usageType = Model("CodexUsageWindow");
        var liveLimits = Activator.CreateInstance(Model("CodexRateLimits"),
            Activator.CreateInstance(usageType, 100, 3_600_000L),
            Activator.CreateInstance(usageType, 8, 86_340_000L));
        var livePages = (object[])pageType.GetMethod("ForLookup")!.Invoke(null,
            [liveLimits, 0L, Activator.CreateInstance(Model("AppearanceSettings"))])!;
        foreach (var page in Pages(68, 15, "Always").Concat(Pages(18, 10, "LowOnly"))
                     .Concat(livePages)
                     .Append(pageType.GetProperty("Failed")!.GetValue(null)!))
        {
            pageType.GetProperty("Speed")!.SetValue(page, 0d);
            Set("quotaLookup", page);
            Run(45);
            var row = PagePart<StackPanel>("QuotaPage");
            var period = PagePart<TextBlock>("Period");
            var meter = PagePart<System.Windows.Shapes.Path>("Meter");
            var value = PagePart<TextBlock>("Value");
            // Both exit directions must fit even with the battery present and a long reset label.
            if (period.Text.Length > 0 && (Left(row) - 6 < (hostWidth - shape.Data.Bounds.Width) / 2 + 8 ||
                Left(row) + row.ActualWidth + 6 > Left(time)))
                throw new Exception($"Insufficient slide clearance for {period.Text} {value.Text}.");
            var color = value.Text switch
            {
                "68%" or "100%" => "NotchSuccess", "10%" or "8%" or "23小时59分" => "NotchCritical", "--%" => "NotchSecondary",
                "1小时25分" or "2天4小时" => previousColor,
                _ => "NotchWarning"
            };
            previousColor = color;
            if (Transition(page) != null || row.Opacity != 1 || row.RenderTransform != Transform.Identity ||
                value.Foreground != surface.FindResource(color) ||
                meter.Stroke != value.Foreground || period.Foreground != value.Foreground ||
                (period.Visibility == Visibility.Visible) != (value.Text != "--%") ||
                (meter.Data == surface.FindResource("QuotaMeter")) == (bool)pageType.GetProperty("Reset")!.GetValue(page)!)
                throw new Exception($"Incorrect quota preview for {period.Text} {value.Text}.");
        }
        Set("quotaLookup", null);
        Set("battery", null);
        Run(40);
        Check(88, 0, null, 0);
        if (Reservation() != normalReservation) throw new Exception("Quota preview reserved space after exit.");
        Console.WriteLine("Clock template, content, side ordering, reversals and animation checks passed.");
    }
}
