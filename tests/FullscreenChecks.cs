#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false

using System;
using System.IO;
using System.Reflection;

// Synthetic client and monitor rectangles only. No native queries or windows.
var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
var type = assembly.GetType("WindowsTopBar.FloatingWindow", true)!;
var covers = type.GetMethod("CoversMonitor", BindingFlags.NonPublic | BindingFlags.Static)!;

Check("F11", true, 0, 0, 1920, 1080);
Check("borderless game", true, 0, 0, 1920, 1080, workAreaFillsMonitor: true);
Check("maximized with taskbar", false, 0, 0, 1920, 1040, maximized: true);
Check("maximized with hidden taskbar", false, 0, 0, 1920, 1080, true, true);
Check("F11 retaining maximized state", true, 0, 0, 1920, 1080, maximized: true);
Check("one pixel taskbar gap", false, 0, 0, 1920, 1079);
Check("top gap", false, 0, 1, 1920, 1080);
Check("snapped", false, 960, 0, 960, 1080);
Check("other display", false, 1920, 0, 1920, 1080);
Check("negative coordinates", true, -1920, -100, 1920, 1080, left: -1920, top: -100);
Check("empty surface", false, 0, 0, 0, 0);
Console.WriteLine("Fullscreen geometry checks passed.");

void Check(string scenario, bool expected, int x, int y, int width, int height,
    bool maximized = false, bool workAreaFillsMonitor = false, int left = 0, int top = 0)
{
    var actual = (bool)covers.Invoke(null,
        [x, y, width, height, left, top, left + 1920, top + 1080, maximized, workAreaFillsMonitor])!;
    if (actual != expected) throw new Exception($"Unexpected fullscreen result for {scenario}.");
}
