#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false
#:property Nullable=enable

using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Default checks are offline. --live explicitly runs the same read-only query as the app.
var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
Type Model(string name) => assembly.GetType("WindowsTopBar." + name, true)!;
var limits = Model("CodexRateLimits");
var monitor = Model("CodexQuotaMonitor");
var instance = Activator.CreateInstance(monitor)!;
var preferences = Model("AppearanceSettings");
var settings = Activator.CreateInstance(preferences)!;
void Thresholds(int low, int critical)
{
    preferences.GetProperty("LowCodexQuotaThreshold")!.SetValue(settings, low);
    preferences.GetProperty("CriticalCodexQuotaThreshold")!.SetValue(settings, critical);
}
const long utc = 1_800_000_000_000;
object? Parse(string json) =>
    limits.GetMethod("Parse")!.Invoke(null, [JsonSerializer.Deserialize<JsonElement>(json), utc]);
void Request(long now) => monitor.GetMethod("Request")!.Invoke(instance, [now]);
bool Begin(long now) => (bool)monitor.GetMethod("TryBegin")!.Invoke(instance, [now])!;
void Complete(object? value, long now = 0) => monitor.GetMethod("Complete")!.Invoke(instance, [value, now]);
long? Deadline(long now) => (long?)monitor.GetMethod("NextDeadline")!.Invoke(instance, [now, utc + now]);
void Expect(long now, string? period = null, int? remaining = null, bool? critical = null)
{
    var status = monitor.GetMethod("Status")!.Invoke(instance, [utc + now, settings]);
    var quota = status?.GetType().GetProperty("Quota")!.GetValue(status);
    if ((string?)quota?.GetType().GetProperty("Window")!.GetValue(quota) != period ||
        (int?)status?.GetType().GetProperty("Remaining")!.GetValue(status) != remaining ||
        (critical != null && (bool?)status?.GetType().GetProperty("CriticalQuota")!.GetValue(status) != critical))
        throw new Exception($"Unexpected quota at {now}.");
}
var both = Parse("""
    {"rateLimitsByLimitId":{
      "other":{"primary":{"windowDurationMins":300,"usedPercent":100,"resetsAt":1800001000}},
      "codex":{"secondary":{"windowDurationMins":300,"usedPercent":90,"resetsAt":1800000100},
               "primary":{"windowDurationMins":10080,"usedPercent":80,"resetsAt":1800000900}}},
     "rateLimits":{"primary":{"windowDurationMins":300,"usedPercent":100,"resetsAt":1800000100}}}
    """);
if (Deadline(0) != null || Begin(0)) throw new Exception("Unexpected startup query.");
Request(0);
Request(450);
if (Deadline(450) != 500 || Begin(499) || !Begin(500) || Begin(501)) throw new Exception("Burst coalescing failed.");
Request(550);
if (Begin(600) || Deadline(601) != null) throw new Exception("Overlapping query.");
Complete(both);
Expect(750, "5h", 10, true);
Thresholds(9, 5);
Expect(750);
Thresholds(10, 5);
Expect(750, "5h", 10, false);
Thresholds(30, 20);
Expect(100_000, "week", 20, true);
Thresholds(20, 10);
if (Deadline(750) != 100_000) throw new Exception("Wrong reset deadline.");
Expect(99_999, "5h", 10);
Expect(100_000, "week", 20);
Request(250_000);
if (Deadline(250_000) != 300_500 || Begin(300_499) || !Begin(300_500)) throw new Exception("Throttle failed.");
Complete(null);
Expect(300_501);
if (Deadline(300_501) != null) throw new Exception("Retry without activity.");
Complete(both);
Expect(900_000);
if (Deadline(900_000) != null) throw new Exception("Expired window rescheduled.");
Complete(Parse("""{"rateLimits":{"primary":{"usedPercent":100,"windowDurationMins":300,"resetsAt":1800000010}}}"""));
Expect(0, "5h", 0);
Complete(Parse("""{"rateLimits":{"primary":{"usedPercent":79,"windowDurationMins":300,"resetsAt":1800000010}}}"""));
Expect(0);
Thresholds(21, 10);
Expect(0, "5h", 21, false);
if (Begin(1_000_000)) throw new Exception("Threshold change triggered a query.");

instance = Activator.CreateInstance(monitor)!;
Thresholds(20, 10);
void Notice(long now, long? start, bool busy = false)
{
    monitor.GetMethod("UpdateReminder")!.Invoke(instance, [now, utc + now, settings, busy]);
    var status = monitor.GetProperty("Reminder")!.GetValue(instance);
    if ((long?)status?.GetType().GetProperty("ReminderStart")!.GetValue(status) != start)
        throw new Exception($"Unexpected reminder at {now}, expected start {start}.");
}
var low = Parse("""{"rateLimits":{"primary":{"windowDurationMins":300,"usedPercent":82,"resetsAt":1800000100}}}""");
Complete(low);
Notice(0, null, busy: true);
Notice(1000, 1000);
if (Deadline(1000) != 18540) throw new Exception("Incorrect first low quota deadline.");
Notice(18539, 1000);
Notice(18540, null);
Complete(low);
Notice(19000, null);
Request(20000);
Notice(20000, null, busy: true);
Notice(22000, 22000);
Notice(29539, 22000);
Notice(29540, null);
Complete(both);
Notice(30000, 30000);
Notice(62539, 30000);
Notice(62540, null);
Request(63000);
Notice(65000, 65000);
Notice(77539, 65000);
Notice(77540, null);
Thresholds(9, 5);
Notice(78000, null);
Thresholds(20, 10);
preferences.GetProperty("TopClockAnimationSpeed")!.SetValue(settings, 0d);
Notice(79000, 79000);
Notice(79500, null, busy: true);
Request(80000);
Notice(82000, 82000);
Notice(91999, 82000);
Notice(92000, null);
Complete(null);
Notice(93000, null);
Complete(both);
Notice(94000, 94000);
Notice(100000, null);
Request(101000);
Notice(103000, 103000);
Notice(118000, null);

// Manual reads share the automatic cache and never introduce a warning by themselves.
void Lookup(long now, string expected)
{
    var actual = monitor.GetMethod("BeginLookup")!.Invoke(instance, [now, utc + now])!.ToString();
    if (actual != expected) throw new Exception($"Lookup at {now}: expected {expected}, got {actual}.");
}
var weekly = Parse("""{"rateLimits":{"primary":{"windowDurationMins":10080,"usedPercent":92,"resetsAt":1800000900}}}""");
instance = Activator.CreateInstance(monitor)!;
Lookup(0, "Start");
Lookup(50, "Join");
Complete(weekly, 1000);
Notice(1000, null);
Lookup(300999, "Cached");
Lookup(301000, "Start");
Complete(null, 301500);
Lookup(301600, "Start");
Request(301700);
if (Begin(302200)) throw new Exception("Automatic request overlapped a manual read.");
Complete(weekly, 302500);
if (Deadline(302500) != 602500 || Begin(602499) || !Begin(602500))
    throw new Exception("A successful manual read did not reset the automatic throttle.");
Lookup(602501, "Join");
Complete(weekly, 603000);
Notice(603001, null);
Lookup(603002, "Cached");

instance = Activator.CreateInstance(monitor)!;
Request(0);
if (!Begin(500)) throw new Exception("Missing automatic read.");
Complete(both, 1000);
Notice(1000, 1000);
Lookup(1500, "Cached");
Notice(1501, null);
Lookup(99999, "Cached");
Lookup(100000, "Start");
Complete(weekly, 101000);
Notice(101001, null);
Request(102000);
Notice(104000, 104000);

var pageType = Model("QuotaPage");
void CheckPages(object? snapshot, long now, string expected)
{
    var pages = (object[])pageType.GetMethod("ForLookup")!.Invoke(null, [snapshot, utc + now, settings])!;
    string Read(object page, string key) => pageType.GetProperty(key)!.GetValue(page)!.ToString()!;
    var actual = string.Join("/", Array.ConvertAll(pages, page =>
        $"{Read(page, "Window")}:{Read(page, "Label")}:{Read(page, "Tone")}"));
    if (actual != expected) throw new Exception($"Unexpected lookup sequence {actual}.");
}
CheckPages(null, 0, ":--%:Unknown");
CheckPages(both, 0, "5h:10%:Critical/5h:2分钟:Critical/week:20%:Low/week:15分钟:Low");
Thresholds(15, 5);
CheckPages(both, 0, "5h:10%:Low/5h:2分钟:Low/week:20%:Normal");
CheckPages(both, 100000, "week:20%:Normal");
CheckPages(both, 900000, ":--%:Unknown");
CheckPages(Parse("""
    {"rateLimits":{"primary":{"windowDurationMins":300,"usedPercent":0,"resetsAt":1800003600},
        "secondary":{"windowDurationMins":10080,"usedPercent":100,"resetsAt":1800187200}}}
    """), 0, "5h:100%:Normal/week:0%:Critical/week:2天4小时:Critical");
Thresholds(20, 10);
// A replacement playback must not leave a pending fade-out that overwrites the new page.
using (var cancel = new CancellationTokenSource())
{
    var playbackPages = pageType.GetMethod("Sequence")!.Invoke(null,
        [68, 8, Enum.Parse(Model("ResetPreview"), "LowOnly")]);
    var count = 0;
    Action<object> show = _ => count++;
    var playback = (Task)pageType.GetMethod("PlayAsync")!.Invoke(null,
        [playbackPages, 1500, 1d, Enum.Parse(Model("QuotaPageMotion"), "RightOutLeftIn"), show, cancel.Token])!;
    cancel.Cancel();
    try { await playback; }
    catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
    if (count != 1 || !playback.IsCanceled) throw new Exception("Cancelled lookup continued playing.");
}
foreach (var invalid in new[] {
    """{"rateLimitsByLimitId":{"other":{}}}""",
    """{"rateLimits":{"limitId":"other","primary":{"windowDurationMins":300,"usedPercent":100,"resetsAt":1800000900}}}""",
    """{"rateLimits":{"primary":{"windowDurationMins":300,"usedPercent":101,"resetsAt":1800000900}}}""",
    """{"rateLimits":{"primary":{"windowDurationMins":300,"usedPercent":90}}}""",
    """{"rateLimits":{"primary":{"windowDurationMins":300,"usedPercent":90,"resetsAt":1800000000}}}""",
    """{"rateLimits":{"primary":{"windowDurationMins":60,"usedPercent":100,"resetsAt":1800000900}}}""",
    """{"rateLimits":{"primary":null,"secondary":false}}""", "{}" })
    if (Parse(invalid) != null) throw new Exception("Invalid or unrelated window was accepted.");
Console.WriteLine("Offline quota parsing, reminders, manual lookup, cache, expiry, failure and scheduling checks passed.");

if (args is [_, "--live"])
{
    var cli = Model("CodexCli");
    var exe = (string?)cli.GetMethod("Find")!.Invoke(null, null);
    if (exe == null) throw new Exception("CLI not found.");
    var packaged = (string?)cli.GetMethod("FindDesktopCli", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
    Console.WriteLine($"Using desktop package: {packaged == exe}.");
    var task = (Task)Model("CodexRateLimitClient").GetMethod("ReadAsync")!.Invoke(null, [CancellationToken.None])!;
    await task.WaitAsync(TimeSpan.FromSeconds(15));
    var result = task.GetType().GetProperty("Result")!.GetValue(task);
    if (result == null) throw new Exception("No valid rate-limit data.");
    Console.WriteLine($"Live read: 5h={limits.GetProperty("FiveHour")!.GetValue(result) != null}, " +
        $"week={limits.GetProperty("Week")!.GetValue(result) != null}.");
}
