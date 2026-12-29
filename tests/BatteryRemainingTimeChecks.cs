#:property TargetFramework=net10.0-windows
#:property PublishAot=false
#:property UseAppHost=false
#:property Nullable=enable

using System;
using System.IO;
using System.Reflection;

// Pure checks with synthetic power states: no power APIs, device queries, or desktop interaction.
var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
var format = assembly.GetType("WindowsTopBar.SystemStatus", true)!
    .GetMethod("FormatBatteryRemainingTime", BindingFlags.Static | BindingFlags.NonPublic)!;

Check("hours and minutes", 0, 1, 12000, "3 小时 20 分钟");
Check("minutes only", 0, 2, 3540, "59 分钟");
Check("whole hour", 0, 1, 3600, "1 小时");
Check("seconds truncated", 0, 1, 3659, "1 小时");
Check("under a minute", 0, 4, 59, "不足 1 分钟");
Check("zero remaining", 0, 4, 0, "不足 1 分钟");
Check("over a day", 0, 1, 90060, "25 小时 1 分钟");
Check("unknown estimate", 0, 1, uint.MaxValue, null);
Check("plugged in, not charging", 1, 1, 12000, null);
Check("charging", 1, 9, 12000, null);
Check("charging flag during transition", 0, 8, 12000, null);
Check("unknown AC state", 255, 1, 12000, null);
Check("no battery", 0, 128, 12000, null);
Check("unknown battery flags", 0, 255, 12000, null);
Check("unclassified battery level", 0, 0, 600, "10 分钟");
Console.WriteLine("Battery remaining-time checks passed (15 cases).");

var batteryType = assembly.GetType("WindowsTopBar.BatteryStatus", true)!;
void Warning(int? percentage, string expected, bool enabled = true, bool onBattery = true,
    bool charging = false, bool present = true, int low = 20, int critical = 10)
{
    var status = Activator.CreateInstance(batteryType, percentage, charging, present, onBattery, null)!;
    var progress = (double)batteryType.GetProperty("Progress")!.GetValue(status)!;
    if (Math.Abs(progress * 100 - (percentage ?? 0)) > 0.0001)
        throw new Exception($"Unexpected edge progress for {percentage}: {progress}.");
    var result = batteryType.GetMethod("Warning")!.Invoke(status, [enabled, low, critical])!.ToString();
    if (result != expected) throw new Exception($"Battery {percentage}: expected {expected}, got {result}.");
}
Warning(21, "None");
Warning(100, "None");
Warning(53, "None");
Warning(67, "None", onBattery: false, charging: true);
Warning(20, "Low");
Warning(11, "Low");
Warning(10, "Critical");
Warning(0, "Critical");
Warning(null, "None");
Warning(5, "None", enabled: false);
Warning(5, "None", present: false);
Warning(5, "None", onBattery: false);
Warning(5, "None", charging: true);
Warning(30, "Low", low: 30);
Warning(15, "Critical", low: 30, critical: 15);
Console.WriteLine("Battery warning and progress checks passed (15 cases).");

void Check(string name, byte ac, byte flags, uint seconds, string? expected)
{
    var actual = (string?)format.Invoke(null, [ac, flags, seconds]);
    if (actual != expected)
        throw new InvalidOperationException($"{name}: expected '{expected ?? "<none>"}', got '{actual ?? "<none>"}'.");
}
