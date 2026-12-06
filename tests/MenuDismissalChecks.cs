#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false

using System;
using System.IO;
using System.Reflection;

// Pure event-timeline checks: fake handles and timestamps, no windows or native calls.
var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
var shouldDismiss = assembly.GetType("WindowsTopBar.MainWindow", throwOnError: true)!
    .GetMethod("ShouldDismissMenu", BindingFlags.Static | BindingFlags.NonPublic)!;

Check("queued event predating menu opening", 10, 10, 90, 100, false);
Check("event generated during menu opening", 10, 10, 100, 100, false);
Check("event targets an application that is no longer foreground", 10, 20, 110, 100, false);
Check("menu popup now has foreground instead of the event target", 10, 30, 110, 100, false);
Check("foreground temporarily unavailable", 10, 0, 110, 100, false);
Check("no event window", 0, 0, 110, 100, false);
Check("user switches to another application", 20, 20, 110, 100, true);
Check("user returns to the application active before menu opening", 10, 10, 110, 100, true);

// The same notification must not close a newer instance of the menu.
Check("event closes the first menu", 20, 20, 110, 100, true);
Check("duplicate notification cannot close a reopened menu", 20, 20, 110, 120, false);
Check("a later switch still closes the reopened menu", 10, 10, 130, 120, true);

// Native event times use a wrapping 32-bit tick count.
Check("switch after tick-count wrap", 20, 20, 5, uint.MaxValue - 5, true);
Check("queued event before tick-count wrap", 20, 20, uint.MaxValue - 5, 5, false);
Check("switch across signed tick-count boundary", 20, 20, 0x80000005, 0x7FFFFFFF, true);

Console.WriteLine("Menu dismissal timeline checks passed (14 scenarios).");

void Check(string scenario, int eventWindow, int foregroundWindow, uint eventTime, uint openedAt, bool expected)
{
    var actual = (bool)shouldDismiss.Invoke(null, [(nint)eventWindow, (nint)foregroundWindow, eventTime, openedAt])!;
    if (actual != expected)
    {
        throw new InvalidOperationException($"{scenario}: expected {expected}, got {actual}.");
    }
}
