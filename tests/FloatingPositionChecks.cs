#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false
#:property Nullable=enable

using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;

var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
var position = assembly.GetType("WindowsTopBar.FloatingPosition", throwOnError: true)!;
var place = position.GetMethod("Place")!;
var settings = assembly.GetType("WindowsTopBar.AppearanceSettings", throwOnError: true)!;
var save = settings.GetMethod("TrySavePosition")!;
var load = settings.GetMethod("LoadPosition")!;
var drag = assembly.GetType("WindowsTopBar.MainWindow", throwOnError: true)!
    .GetMethod("ExceedsDragThreshold", BindingFlags.NonPublic | BindingFlags.Static)!;

if (IsDrag(0, 0) || IsDrag(-3, 5) || !IsDrag(4, 0) || !IsDrag(0, -6) || !IsDrag(-10, 2))
    throw new Exception("Click and drag thresholds must be independent on both axes.");

Check(null, 36, 0, 0, 1920, 1040, 942, 0);
Check(null, 54, 48, 60, 2560, 1440, 1277, 60);
Check(Point(-1400, -30), 45, -1920, -200, 0, 880, -1400, -30);
Check(Point(-10, 878), 72, -1920, -200, 0, 880, -72, 808);
Check(Point(int.MinValue, int.MaxValue), 36, 40, 0, 1920, 1040, 40, 1004);
Check(Point(1920, 0), 54, 1920, 40, 1930, 60, 1920, 40);

// Check the decorative layer with synthetic rectangles only. No HWND or test window.
var floating = assembly.GetType("WindowsTopBar.FloatingWindow", throwOnError: true)!;
var rect = floating.GetNestedType("Rect", BindingFlags.NonPublic)!;
var bounds = floating.GetMethod("ShadowBounds", BindingFlags.NonPublic | BindingFlags.Static)!;
var clip = floating.GetMethod("CreateShadowClip", BindingFlags.NonPublic | BindingFlags.Static)!;
foreach (var (dpi, margin, side) in new[] { (96u, 12, 36), (120u, 15, 45), (144u, 18, 54), (192u, 24, 72) })
{
    var owner = Box(-200, 0, -200 + side, side);
    var expected = Box(-200 - margin, -margin, -200 + side + margin, side + margin);
    if (!expected.Equals(bounds.Invoke(null, [owner, 12d, dpi])))
        throw new Exception($"Shadow is misaligned at {dpi} DPI.");
}
foreach (var width in new[] { 36d, 300d })
{
    var mask = (Geometry)clip.Invoke(null, [new Size(width + 24, 60), 12d, 10d])!;
    bool Contains(double x, double y) => mask.FillContains(new System.Windows.Point(x, y));
    if (Contains(12 + width / 2, 30) || Contains(13, 30) || !Contains(13, 13) ||
        !Contains(12 + width / 2, 50) || !Contains(14 + width, 30) || Contains(-1, 30))
        throw new Exception("Shadow must be clipped around the rounded face.");
}

var folder = Directory.CreateTempSubdirectory("floating-position-");
var path = Path.Combine(folder.FullName, "position.json");
try
{
    if (Load() is not null) throw new Exception("A missing file should use the default position.");
    foreach (var invalid in new[] { "{", "{}", "null", """{"X":99}""", """{"X":"wrong","Y":21}""" })
    {
        File.WriteAllText(path, invalid);
        if (Load() is not null) throw new Exception("An incomplete or invalid position was accepted.");
    }
    foreach (var point in new[] { Point(-800, 100), Point(2500, -80), Point(0, 0) })
    {
        if (save.Invoke(null, [path, point]) is not true || !point.Equals(Load()))
            throw new Exception("Position did not survive a save and reload.");
    }
}
finally
{
    File.Delete(path);
    folder.Delete();
}
Console.WriteLine("Floating window drag, placement, shadow and persistence checks passed.");

object Box(int left, int top, int right, int bottom) => Activator.CreateInstance(rect, left, top, right, bottom)!;
bool IsDrag(double x, double y) => (bool)drag.Invoke(null, [new Vector(x, y), 4d, 6d])!;
object? Load() => load.Invoke(null, [path]);
object Point(int x, int y) => Activator.CreateInstance(position, x, y)!;
void Check(object? saved, int size, int left, int top, int right, int bottom, int x, int y)
{
    var actual = place.Invoke(null, [saved, size, size, left, top, right, bottom]);
    if (!Point(x, y).Equals(actual)) throw new Exception($"Expected ({x}, {y}), got {actual}.");
}
