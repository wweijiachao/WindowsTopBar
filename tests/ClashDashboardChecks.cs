#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false

using System;
using System.IO;
using System.Reflection;

// Fake handles and process IDs only. Do not create windows or call native APIs.
var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
var shouldClose = assembly.GetType("WindowsTopBar.ClashVergeTray", throwOnError: true)!
    .GetMethod("ShouldCloseDashboard", BindingFlags.Static | BindingFlags.NonPublic)!;

Check("Clash main panel is foreground", 10, 10, 1, 1, true);
Check("another application is foreground", 20, 10, 2, 1, false);
Check("another Clash dialog is foreground", 11, 10, 1, 1, false);
Check("a WebView child is not the main panel", 12, 10, 1, 1, false);
Check("matching handles without a matching process are insufficient", 10, 10, 2, 1, false);
Check("missing foreground", 0, 10, 0, 1, false);
Check("main panel is unavailable", 10, 0, 1, 1, false);
Check("missing windows must not match", 0, 0, 1, 1, false);
Check("missing process must not match", 10, 10, 0, 0, false);

Console.WriteLine("Clash dashboard close selection checks passed (9 scenarios).");

void Check(string scenario, int foreground, int mainWindow, uint foregroundProcessId, uint clashProcessId, bool expected)
{
    var actual = (bool)shouldClose.Invoke(null, [(nint)foreground, (nint)mainWindow, foregroundProcessId, clashProcessId])!;
    if (actual != expected)
        throw new InvalidOperationException($"{scenario}: expected {expected}, got {actual}.");
}
