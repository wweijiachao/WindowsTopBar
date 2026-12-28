#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false

using System;
using System.IO;
using System.Reflection;

// Only invoke the scheduling predicate. No windows, input or dispatcher timers.
var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
var canCollapse = assembly.GetType("WindowsTopBar.MainWindow", true)!
    .GetMethod("CanAutoCollapse", BindingFlags.Static | BindingFlags.NonPublic)!;

Check("pointer left", true);
Check("pointer returned", false, mouseOver: true);
Check("manual mode", false, enabled: false);
Check("already collapsed", false, expanded: false);
Check("button press or drag", false, interacting: true);
Check("menu outside window", false, menuOpen: true);
Check("fullscreen", false, hidden: true);
Check("menu closed while still hidden", false, menuOpen: false, hidden: true);
Check("restored under pointer", false, hidden: false, mouseOver: true);
Check("restored away from pointer", true, hidden: false, mouseOver: false);
Console.WriteLine("Auto-collapse eligibility checks passed.");

void Check(string scenario, bool expected, bool enabled = true, bool expanded = true,
    bool mouseOver = false, bool interacting = false, bool menuOpen = false, bool hidden = false)
{
    var actual = (bool)canCollapse.Invoke(null, [enabled, expanded, mouseOver, interacting, menuOpen, hidden])!;
    if (actual != expected) throw new Exception($"Unexpected auto-collapse decision for {scenario}.");
}
