#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false
#:property Nullable=enable

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Threading;

// Isolated files and a queue in place of the UI dispatcher. No window or user settings.
var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
var type = assembly.GetType("WindowsTopBar.SettingsWatcher", true)!;
var settings = assembly.GetType("WindowsTopBar.AppearanceSettings", true)!;
var queue = new TestContext();
var folder = Directory.CreateTempSubdirectory("topbar-watch-");
var path = Path.Combine(folder.FullName, "settings.json");
var temp = path + ".tmp";
var delay = 3;
var updates = 0;
var quota = (Low: 20, Critical: 10);
Action<object> apply = value =>
{
    delay = (int)settings.GetProperty("AutoCollapseDelaySeconds")!.GetValue(value)!;
    quota = ((int)settings.GetProperty("LowCodexQuotaThreshold")!.GetValue(value)!,
             (int)settings.GetProperty("CriticalCodexQuotaThreshold")!.GetValue(value)!);
    updates++;
};

try
{
    using var watcher = (IDisposable)Activator.CreateInstance(type, path, queue, apply)!;
    File.WriteAllText(path, """{"AutoCollapseDelaySeconds":4}""");
    File.WriteAllText(path, """{"AutoCollapseDelaySeconds":7}""");
    Expect(7, 1);

    File.WriteAllText(path, "{");
    if (queue.RunOne(1100)) throw new Exception("Malformed JSON applied.");
    File.WriteAllText(temp, """{"AutoCollapseDelaySeconds":9,"LowCodexQuotaThreshold":30,"CriticalCodexQuotaThreshold":15}""");
    File.Move(temp, path, overwrite: true);
    Expect(9, 2);
    if (quota != (30, 15)) throw new Exception("Quota limits not reloaded.");

    File.WriteAllText(path, """{"AutoCollapseDelaySeconds":11}""");
    var stale = queue.Take();
    type.GetMethod("InvalidatePendingRead")!.Invoke(watcher, null);
    stale();
    if (updates != 2) throw new Exception("An old read overwrote a newer menu save.");

    File.WriteAllText(path, """{"AutoCollapseDelaySeconds":13}""");
    var pending = queue.Take();
    watcher.Dispose();
    pending();
    if (updates != 2) throw new Exception("Delivered settings after shutdown.");
}
finally
{
    File.Delete(temp);
    File.Delete(path);
    folder.Delete();
}
Console.WriteLine("Settings watcher checks passed.");

void Expect(int expected, int count)
{
    queue.Take()();
    if (delay != expected || updates != count)
        throw new Exception($"Expected delay {expected} after {count} updates, got {delay} after {updates}.");
}

sealed class TestContext : SynchronizationContext
{
    private readonly BlockingCollection<Action> _posted = new();
    public override void Post(SendOrPostCallback callback, object? state) => _posted.Add(() => callback(state));
    public Action Take() => _posted.TryTake(out var action, 5000) ? action : throw new TimeoutException();
    public bool RunOne(int timeout)
    {
        if (!_posted.TryTake(out var action, timeout)) return false;
        action();
        return true;
    }
}
