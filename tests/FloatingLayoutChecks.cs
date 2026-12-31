#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false
#:property Nullable=enable

using System;
using System.IO;
using System.Reflection;
using System.Windows;

// All coordinates and control sizes are synthetic. No windows or native calls.
var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
var panelDate = assembly.GetType("WindowsTopBar.MainWindow", true)!
    .GetMethod("PanelDate", BindingFlags.Static | BindingFlags.NonPublic)!;
(string, string) DateLabels(DateTime now) => ((string, string))panelDate.Invoke(null, [now])!;
var yearEnd = new DateTime(2026, 12, 31, 23, 59, 0);
Check(DateLabels(yearEnd) == ("12/31", "THU") &&
    DateLabels(yearEnd.AddMinutes(1)) == ("01/01", "FRI"), "Panel date across midnight");
Check(DateLabels(new DateTime(2024, 2, 29)) == ("02/29", "THU"), "Leap day");
var position = assembly.GetType("WindowsTopBar.FloatingPosition", true)!;
var layout = assembly.GetType("WindowsTopBar.FloatingLayout", true)!;
var calculate = layout.GetMethod("Calculate")!;
var dragged = layout.GetMethod("DraggedHubX")!;
var origin = assembly.GetType("WindowsTopBar.SystemShortcuts", true)!
    .GetMethod("PanelOrigin", BindingFlags.Static | BindingFlags.NonPublic)!;

Check(Layout(100, false, false) == (100, 36, false, 0), "Collapsed hub");
Check(Layout(100, false, false, battery: true) == (46, 90, false, 0), "Battery left of the hub");
Check(Layout(100, true, false, battery: true) == (46, 112, false, 0), "Toggle after hub");
Check(Layout(100, true, false, battery: true, warning: false) == (100, 58, false, 0), "Normal battery hidden");
Check(Layout(100, true, true, battery: true) == (46, 378, false, 2), "Right strip beside battery");
Check(Layout(10, false, false, battery: true) == (0, 90, false, 0), "Shift away from left edge");
Check(Layout(10, false, false) == (10, 36, false, 0), "Restore left edge anchor");
Check(Layout(964, false, false, battery: true) == (910, 90, false, 0), "Battery at right edge");
Check(Layout(964, true, false, battery: true) == (888, 112, true, 0), "Right-edge toggle points left");
Check(Layout(964, true, true, battery: true) == (622, 378, true, 2), "Left strip before battery");
Check(Layout(964, true, true, battery: true, warning: false) == Layout(964, true, true, battery: true),
    "Battery level cannot change expanded geometry");
Check(Layout(-54, true, false, dpi: 144, start: -1500, end: 0, battery: true) == (-168, 168, true, 0),
    "Battery on scaled secondary monitor");
Check(Layout(100, true, false) == (100, 58, false, 0), "Right hover");
Check(Layout(100, true, true) == (100, 324, false, 2), "Right expansion");
Check(Layout(964, true, false) == (942, 58, true, 0), "Left hover");
Check(Layout(964, true, true) == (676, 324, true, 2), "Left expansion");
Check(Layout(964, false, false) == (964, 36, false, 0), "Anchor after collapse");
Check(Layout(676, true, true) == (676, 324, false, 2), "Exact right fit");
Check(Layout(677, true, true) == (411, 324, true, 2), "One pixel short");
Check(Layout(900, true, false) == (900, 58, true, 0), "Left hover with space for the toggle");
Check(Layout(900, true, true) == (634, 324, true, 2), "Only the content extends left");
Check(Layout(950, true, false) == (942, 58, true, 0), "Shift only the missing eight pixels");
Check(Layout(950, false, false) == (950, 36, false, 0), "Remove temporary shift");
Check(Layout(100, true, true, 0, 200.2) == (100, 259, false, 0), "Fractional content rounding");
Check(Layout(100, true, true, 2, 236) == (100, 360, false, 2), "One more running app");
Check(Layout(100, true, true, 2, 200, 144) == (100, 486, false, 2), "Scaled width");
Check(Layout(-100, true, true, 2, 200, 96, -1000, 0) == (-366, 324, true, 2), "Negative monitor");
Check(Layout(482, true, true, 100) == (482, 489, false, 7), "Only whole pins fit");
Check(Layout(185, true, true, 12, 200, 96, 0, 400) == (0, 258, true, 0), "Shift strip in narrow workspace");
Check(Layout(0, true, true, 12, 200, 96, 0, 220) == (0, 220, false, 0), "Scale fixed controls as last resort");

foreach (var dpi in new uint[] { 96, 120, 144, 192 })
foreach (var pins in new[] { 0, 1, 4, 50 })
for (var x = -1920; x <= -72; x += 19)
{
    var result = Layout(x, true, true, pins, 320.3, dpi, -1920, 0);
    var group = (int)Math.Ceiling(58 * dpi / 96d);
    var actual = result.left ? result.x + result.width - group : result.x;
    Check(actual == Math.Min(x, -group) && result.x >= -1920 && result.x + result.width <= 0, "Anchor or screen boundary");
    Check(result.pins >= 0 && result.pins <= pins, "Pin count");
    Check(result.width == (int)Math.Ceiling((378.3 + 33 * result.pins) * dpi / 96d), "Unused or clipped space");
    var leftLimit = -1920 + (int)(54 * dpi / 96);
    foreach (var expanded in new[] { false, true })
    {
        var frame = Layout(x, true, expanded, pins, 320.3, dpi, -1920, 0, battery: true);
        var anchor = (int)dragged.Invoke(null, [frame.x, frame.x + frame.width, dpi, expanded && frame.left, true])!;
        Check(anchor == Math.Clamp(x, leftLimit, -group), "Battery changed hub or drag anchor");
        Check(frame.x >= -1920 && frame.x + frame.width <= 0, "Battery outside work area");
        Check(frame.left == Layout(x, true, false, pins, 320.3, dpi, -1920, 0, true, false).left,
            "Hover direction differs from expansion");
    }
}

var floating = assembly.GetType("WindowsTopBar.FloatingWindow", true)!;
var obstacleStyle = floating.GetMethod("IsClockObstacleStyle", BindingFlags.NonPublic | BindingFlags.Static)!;
bool Obstacle(int style) => (bool)obstacleStyle.Invoke(null, [style])!;
Check(Obstacle(0x80088), "Snipaste pinned image should displace the clock");
Check(!Obstacle(0x800A8), "WPS transparent overlay must not block the clock's return");
Check(Obstacle(0x8) && !Obstacle(0x28) && !Obstacle(0x80080) && !Obstacle(0),
    "Require topmost and exclude transparent windows regardless of tool window style");
var clockLeft = floating.GetMethod("ClockLeft", BindingFlags.NonPublic | BindingFlags.Static)!;
int ClockX(int x, int y, int width, int clockWidth = 88) => (int)clockLeft.Invoke(null,
    [1000, clockWidth, 24, 6, Activator.CreateInstance(layout, x, y, width, 36, false, 0, false)])!;
Check(ClockX(482, 30, 36) == 456, "Clock above default hub");
Check(ClockX(482, 0, 36) == 388, "Clock avoids saved hub");
Check(ClockX(100, 0, 400) == 506, "Clock avoids expanded panel");
Check(ClockX(-500, 0, 490) == 456, "Secondary monitor cannot displace clock");
Check(ClockX(482, 30, 36, 160) == 420, "Animation surface stays centered");
Check(ClockX(430, 0, 25, 160) == 461, "Animation surface avoids panel throughout motion");
Check(ClockX(482, 30, 36, 144) == 428, "Battery clock stays centered above default hub");
Check(ClockX(430, 0, 25, 144) == 461, "Battery clock avoids an overlap outside its normal width");

var avoidance = assembly.GetType("WindowsTopBar.ClockAvoidance", true)!;
var watch = Activator.CreateInstance(avoidance)!;
string Decision() => (string)avoidance.GetProperty("Decision")!.GetValue(watch)!;
string Motion() => avoidance.GetProperty("Move")!.GetValue(watch)!.ToString()!;
int Avoid(long now, (int, int)[] windows, int width = 100, (int, int)? panel = null, int? home = null) =>
    (int)avoidance.GetMethod("Place")!.Invoke(watch, [1000, width, home ?? (1000 - width) / 2, 8, panel, windows, now])!;
Check(Avoid(0, [(400, 600)]) == 450 && Avoid(199, []) == 450, "Ignore a brief obstruction");
Check(Avoid(200, [(390, 590)]) == 450 && Decision() == "confirm-obstruction" &&
    Avoid(399, [(400, 600)]) == 450 && Avoid(400, [(400, 600)]) == 292 && Decision() == "avoid",
    "Continuous drag, 200 ms confirmation and left tie");
Check(Avoid(500, [(420, 550)]) == 292 && Decision() == "wait-inward",
    "Do not follow a moving edge immediately");
Check(Avoid(550, [(420, 550)], 140) == 272, "Widen without moving the time container center");
Check(Avoid(600, []) == 292 && Decision() == "wait-return" && Avoid(1099, [(420, 550)]) == 292 &&
    Avoid(1100, []) == 292 && Avoid(1599, []) == 292 && Avoid(1600, []) == 450 && Decision() == "return",
    "Interrupted restore delay");
Check(Avoid(1700, [(0, 550), (500, 1000)]) == 450 && Decision() == "no-room" &&
    avoidance.GetProperty("Deadline")!.GetValue(watch) is null, "No room: stay put without repeated retries");
Check(Avoid(1800, [(400, 600), (240, 350)]) == 450 &&
    Avoid(2000, [(240, 350), (400, 600)]) == 608, "Multiple obstacles and narrow gap");
Check(Avoid(2010, [], panel: (550, 950)) == 450, "Own panel takes priority immediately");
Check(Avoid(2100, [(500, 650)], panel: (300, 500), home: 500) == 500 &&
    Avoid(2300, [(500, 650)], panel: (300, 500), home: 500) == 658, "Avoid panel and topmost together");
Check(Avoid(2400, [], panel: (300, 500), home: 500) == 658 &&
    Avoid(2900, [], panel: (300, 500), home: 500) == 500, "Return to panel-safe home");
Check(Avoid(3000, [(0, 450), (550, 1000)]) == 450 &&
    avoidance.GetProperty("Deadline")!.GetValue(watch) is null, "Adjacent windows do not trigger a move");

// Three overlapping pins on a 3120 px display. Keep the right side even though the left is slightly closer.
watch = Activator.CreateInstance(avoidance)!;
int Pins(long now, params (int, int)[] windows) =>
    (int)avoidance.GetMethod("Place")!.Invoke(watch, [3120, 176, 1472, 16, null, windows, now])!;
var middle = (1190, 1980);
Check(Pins(0, (100, 1400), middle, (1800, 2837)) == 1472 &&
    Pins(200, (100, 1400), middle, (1800, 2837)) == 2853 && Motion() == "Avoid",
    "Three pins force the clock to the right edge");
Check(Pins(300, middle, (1800, 2837)) == 2853 && Decision() == "stay-home-blocked",
    "Removing the opposite pin must not flip the clock");
Check(Pins(400, middle) == 2853 && Pins(899, middle) == 2853 &&
    Pins(900, middle) == 1996 && Decision() == "inward" && Motion() == "Inward",
    "Move beside the remaining pin after 500 ms");
Check(Pins(1000, middle) == 1996 && Motion() == "None" && avoidance.GetProperty("Deadline")!.GetValue(watch) is null,
    "Remain on the right without scheduling further moves");
Check(Pins(1100) == 1996 && Pins(1600) == 1472 && Motion() == "Return",
    "Return to center when the final pin leaves");

watch = Activator.CreateInstance(avoidance)!;
Check(Avoid(0, [(300, 720)]) == 450 && Avoid(200, [(300, 720)]) == 192, "Start on left");
Check(Avoid(300, [(350, 720)]) == 192 && Avoid(790, [(380, 720)]) == 192 &&
    Avoid(800, [(380, 720)]) == 192 && Avoid(1290, [(380, 720)]) == 272,
    "Changing the inward destination resets the stability delay");
Check(Avoid(1300, [(400, 720)]) == 272 && Avoid(1400, [(260, 800)]) == 272 &&
    Avoid(1600, [(260, 800)]) == 152, "New obstruction overrides a pending inward move after 200 ms");

var slideType = assembly.GetType("WindowsTopBar.NotchSlide", true)!;
var motionType = assembly.GetType("WindowsTopBar.ClockMove", true)!;
var slide = Activator.CreateInstance(slideType)!;
void Slide(int x, string move, double at, double speed = 1, double bounce = 0.25, double limit = 6) =>
    slideType.GetMethod("Set")!.Invoke(slide, [x, Enum.Parse(motionType, move), at, speed, bounce, limit]);
double SampleSlide(double at)
{
    slideType.GetMethod("Advance")!.Invoke(slide, [at]);
    return (double)slideType.GetProperty("Position")!.GetValue(slide)!;
}
bool Sliding() => (bool)slideType.GetProperty("Animating")!.GetValue(slide)!;
Slide(1472, "None", 0);
Slide(2853, "Avoid", 0);
Check(SampleSlide(0.05) is > 1472 and < 2853, "Avoidance starts smoothly");
Slide(2853, "None", 0.05);
Check(SampleSlide(0.249) <= 2853 && Sliding() && SampleSlide(0.25) == 2853 && !Sliding(),
    "Repeated geometry scan must not restart avoidance");
Slide(1996, "Inward", 1, limit: 3);
var minimum = 2853d;
for (var ms = 0; ms < 320; ms++) minimum = Math.Min(minimum, SampleSlide(1 + ms / 1000d));
Check(minimum is >= 1993 and < 1996 && SampleSlide(1.321) == 1996 && !Sliding(), "Bounded inward bounce");
Slide(1472, "Return", 2, speed: 0.5, bounce: 0.4, limit: 0);
for (var ms = 0; ms < 760; ms++)
    Check(SampleSlide(2 + ms / 1000d) >= 1472 && Sliding(), "Do not cross an adjacent window");
Check(SampleSlide(2.761) == 1472 && !Sliding(), "Slow return finishes");
Slide(2500, "Avoid", 3);
var mid = SampleSlide(3.04);
Slide(800, "Return", 3.04);
Check(Math.Abs(SampleSlide(3.04) - mid) < 0.001 && SampleSlide(3.0401) > mid &&
    SampleSlide(3.421) == 800 && !Sliding(), "Reversal carries position and velocity and settles exactly");
Slide(1800, "Return", 4, bounce: 0);
Check(SampleSlide(4.26) <= 1800, "Zero bounce");
Slide(400, "Avoid", 4.26, speed: 0);
Check(SampleSlide(4.26) == 400 && !Sliding(), "Disabled animation snaps to the destination");

var restore = floating.GetMethod("ClockRestoreTime", BindingFlags.NonPublic | BindingFlags.Static)!;
long? Tick(long? previous, bool near, long now) => (long?)restore.Invoke(null, [previous, near, now]);
Check(Tick(null, false, 0) is null, "Initially visible");
var waiting = Tick(null, true, 10);
var deadline = Tick(waiting, false, 20);
Check(waiting != null && deadline == 520 && Tick(deadline, false, 519) == deadline &&
    Tick(deadline, false, 520) is null, "Restore after 500 ms");
Check(Tick(Tick(deadline, true, 400), false, 600) == 1100, "Reentry restarts delay");

var workArea = new Rect(-1000, 0, 1000, 800);
Check(Panel(-950, 12, 300) == new Point(-1000, 56), "Quick settings near left edge");
Check(Panel(-350, 764, 300) == new Point(-408, 456), "Quick settings above strip");
Check(Panel(-350, 380, 600) is null, "Leave system placement if neither side fits");
Console.WriteLine("Floating layout, overflow, anchoring and quick settings checks passed.");

Point? Panel(int x, int y, int height) => (Point?)origin.Invoke(null,
    [new Rect(x, y, 350, 36), workArea, new Size(400, height), 8]);

(int x, int width, bool left, int pins) Layout(int x, bool hover, bool expanded,
    int pins = 2, double content = 200, uint dpi = 96, int start = 0, int end = 1000, bool battery = false, bool warning = true)
{
    var anchor = Activator.CreateInstance(position, x, 25)!;
    var result = calculate.Invoke(null, [anchor, start, 0, end, 800, dpi, hover, expanded, content, pins, battery, warning])!;
    T Get<T>(string name) => (T)layout.GetProperty(name)!.GetValue(result)!;
    Check(Get<bool>("ShowBattery") == (battery && (expanded || warning)), "Battery visibility");
    Check(Get<int>("Y") == 25, "Vertical drift");
    return (Get<int>("X"), Get<int>("Width"), Get<bool>("OpensLeft"), Get<int>("VisiblePins"));
}

static void Check(bool condition, string scenario)
{
    if (!condition) throw new InvalidOperationException(scenario);
}
