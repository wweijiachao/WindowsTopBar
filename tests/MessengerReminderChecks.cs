#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false
#:property Nullable=enable

using System;
using System.IO;
using System.Reflection;

// Exercise only the in-memory reminder state, without registering Windows hooks.
var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
var messenger = assembly.GetType("WindowsTopBar.Messenger", true)!;
var qq = Enum.Parse(messenger, "QQ");
var weChat = Enum.Parse(messenger, "WeChat");
var type = assembly.GetType("WindowsTopBar.MessengerReminders", true)!;
var state = Activator.CreateInstance(type)!;
void Notify(object app) => type.GetMethod("Notify")!.Invoke(state, [app]);
void Clear(object app) => type.GetMethod("Clear")!.Invoke(state, [app]);
long Version(object app) => (long)type.GetMethod("Version")!.Invoke(state, [app])!;
void Expect(object? app)
{
    var actual = type.GetProperty("Current")!.GetValue(state);
    if (!Equals(actual, app)) throw new Exception($"Expected {app ?? "usage"}, got {actual ?? "usage"}.");
}

Expect(null);
foreach (var (first, second) in new[] { (qq, weChat), (weChat, qq) })
{
    Notify(first);
    Expect(first);
    var snapshot = Version(first);
    Notify(second);
    Expect(second);
    Notify(first);
    Expect(first);
    if (Version(first) == snapshot) throw new Exception("Repeated flash did not invalidate the old snapshot.");
    Clear(first);
    Expect(second);
    Clear(first);
    Expect(second);
    Notify(first);
    Clear(second);
    Expect(first);
    Clear(first);
    Expect(null);
    if (Version(first) != 0 || Version(second) != 0) throw new Exception("Pending state leaked.");
}
Console.WriteLine("Messenger reminder checks passed.");
