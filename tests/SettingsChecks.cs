#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property Nullable=enable

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
var settings = assembly.GetType("WindowsTopBar.AppearanceSettings", throwOnError: true)!;
var shortcuts = assembly.GetType("WindowsTopBar.SystemShortcuts", throwOnError: true)!;
var parse = shortcuts.GetMethod("ParseShortcut", BindingFlags.NonPublic | BindingFlags.Static)!;

CheckKeys("Ctrl+Alt+X", [0x11, 0x12, 0x58]);
CheckKeys("Ctrl+Alt+W", [0x11, 0x12, 0x57]);
CheckKeys("  shift + ctrl + q  ", [0x11, 0x10, 0x51]);
CheckKeys("Alt+F8", [0x12, 0x77]);
CheckKeys("Ctrl+9", [0x11, 0x39]);
CheckKeys("Ctrl+Right", [0x11, 0x27]);
CheckKeys("F9", [0x78]);
foreach (var invalid in new[] { null, "", "Ctrl++Alt+X", "Ctrl+Shift+", "Opt+R", "Ctrl+LeftShift", "Ctrl+F55", "X" })
{
    Require(Parse(invalid) is null, $"Accepted invalid shortcut '{invalid}'.");
}

var folder = Directory.CreateTempSubdirectory("topbar-settings-");
var path = Path.Combine(folder.FullName, "settings.json");
var load = settings.GetMethod("Load")!;
var reload = settings.GetMethod("TryReload")!;
var prepare = settings.GetMethod("PrepareForEditing")!;
try
{
    string[] clockOptions = ["TopClockEnabled", "TopClockHideNearPointer", "TopClockAvoidTopmost", "TopClockHideOnFullscreen"];
    var defaults = load.Invoke(null, [path])!;
    Require(Value(defaults, "CollapsedMessengerFlashEnabled") is true, "Collapsed message flash should default to enabled.");
    Require(Value(defaults, "LowBatteryReminderEnabled") is true && Value(defaults, "LowBatteryThreshold") is 20 &&
        Value(defaults, "CriticalBatteryThreshold") is 10, "Missing low battery defaults.");
    Require(reload.Invoke(null, [path]) is null, "A missing file must not reset active settings.");
    Require(Value(defaults, "AutoCollapseEnabled") is true && Value(defaults, "AutoCollapseDelaySeconds") is 3,
        "Auto-collapse should default to three seconds.");
    Require(Value(defaults, "AutoHideOnFullscreen") is true, "Fullscreen hiding should default to enabled.");
    Require(Value(defaults, "TranslucentBackground") is true, "The floating background should default to translucent.");
    Require(Value(defaults, "UsageReminderEnabled") is true && Value(defaults, "UsageReminderFirstMinutes") is 60 &&
        Value(defaults, "UsageReminderSecondMinutes") is 90, "Missing reminder defaults.");
    Require(Value(defaults, "QqOpenShortcut") as string == "Ctrl+Alt+X", "Missing QQ default.");
    Require(Value(defaults, "WeChatOpenShortcut") as string == "Ctrl+Alt+W", "Missing WeChat default.");
    prepare.Invoke(null, [path]);
    Require((string?)ReadSettings()["QqOpenShortcut"] == "Ctrl+Alt+X", "New settings omitted the QQ shortcut.");
    Require((string?)ReadSettings()["WeChatOpenShortcut"] == "Ctrl+Alt+W", "New settings omitted the WeChat shortcut.");
    Require((int?)ReadSettings()["UsageReminderSecondMinutes"] == 90, "New settings omitted the second reminder threshold.");

    File.WriteAllText(path, """{"Theme":"Dark","ShortcutFolder":"Apps","QqOpenShortcut":"Ctrl+Shift+Q","UsageReminderEnabled":false,"UsageReminderFirstMinutes":40}""");
    prepare.Invoke(null, [path]);
    var migrated = ReadSettings();
    Require((double?)migrated["TopClockAnimationSpeed"] == 1 && (double?)migrated["TopClockAnimationBounce"] == 0.25,
        "Missing clock motion defaults.");
    migrated["TopClockAnimationSpeed"] = 0.75;
    migrated["TopClockAnimationBounce"] = 0.35;
    Require((bool?)migrated["CollapsedMessengerFlashEnabled"] is true, "Migration omitted collapsed message flash.");
    migrated["CollapsedMessengerFlashEnabled"] = false;
    foreach (var key in clockOptions)
    {
        Require(Value(defaults, key) is true && (bool?)migrated[key] is true, $"Missing default for {key}.");
        migrated[key] = false;
    }
    Require((bool?)migrated["LowBatteryReminderEnabled"] is true && (int?)migrated["LowBatteryThreshold"] == 20 &&
        (int?)migrated["CriticalBatteryThreshold"] == 10, "Missing low battery migration.");
    Require((int?)migrated["LowCodexQuotaThreshold"] == 20 && (int?)migrated["CriticalCodexQuotaThreshold"] == 10,
        "Missing Codex quota migration.");
    migrated["LowCodexQuotaThreshold"] = 40;
    migrated["CriticalCodexQuotaThreshold"] = 12;
    migrated["LowBatteryReminderEnabled"] = false;
    migrated["LowBatteryThreshold"] = 35;
    migrated["CriticalBatteryThreshold"] = 15;
    Require((bool?)migrated["AutoCollapseEnabled"] is true && (int?)migrated["AutoCollapseDelaySeconds"] == 3,
        "Missing auto-collapse defaults after migration.");
    Require((bool?)migrated["AutoHideOnFullscreen"] is true, "Migration omitted fullscreen hiding.");
    Require((string?)migrated["Theme"] == "Dark" && (string?)migrated["ShortcutFolder"] == "Apps",
        "Migration changed existing settings.");
    Require((string?)migrated["QqOpenShortcut"] == "Ctrl+Shift+Q", "Migration overwrote the customized QQ shortcut.");
    Require((string?)migrated["WeChatOpenShortcut"] == "Ctrl+Alt+W", "Migration omitted the missing WeChat shortcut.");
    Require((bool?)migrated["UsageReminderEnabled"] == false && (int?)migrated["UsageReminderFirstMinutes"] == 40 &&
        (int?)migrated["UsageReminderSecondMinutes"] == 90, "Migration changed existing reminder preferences.");

    migrated["WeChatOpenShortcut"] = "Alt+F8";
    migrated["AcrylicEnabled"] = false;
    migrated["AutoHideOnFullscreen"] = false;
    migrated["AutoCollapseEnabled"] = false;
    migrated["AutoCollapseDelaySeconds"] = 7;
    File.WriteAllText(path, migrated.ToJsonString());
    prepare.Invoke(null, [path]);
    var updated = load.Invoke(null, [path])!;
    Require(Value(updated, "AutoHideOnFullscreen") is false, "Disabled fullscreen hiding was reset.");
    Require(Value(updated, "TranslucentBackground") is false, "Lost the existing solid background preference.");
    Require(Value(updated, "WeChatOpenShortcut") as string == "Alt+F8", "Did not reload the edited WeChat shortcut.");
    Require(settings.GetMethod("TrySave")!.Invoke(updated, [path]) is true, "Settings save failed.");
    var saved = ReadSettings();
    Require((double?)saved["TopClockAnimationSpeed"] == 0.75 && (double?)saved["TopClockAnimationBounce"] == 0.35,
        "Clock motion preferences lost.");
    foreach (var json in new[] { """{"TopClockAnimationSpeed":0.1}""", """{"TopClockAnimationSpeed":4}""",
        """{"TopClockAnimationBounce":0.5}""", """{"TopClockAnimationBounce":"bad"}""" })
    {
        File.WriteAllText(path, json);
        Require(reload.Invoke(null, [path]) is null, "Accepted invalid clock animation settings.");
    }
    File.WriteAllText(path, """{"TopClockAnimationSpeed":0,"TopClockAnimationBounce":0}""");
    Require(reload.Invoke(null, [path]) is not null, "Disabling clock animations failed.");
    Require(Value(updated, "CollapsedMessengerFlashEnabled") is false &&
        (bool?)saved["CollapsedMessengerFlashEnabled"] is false, "Lost disabled collapsed message flash preference.");
    foreach (var key in clockOptions)
        Require(Value(updated, key) is false && (bool?)saved[key] is false, $"Lost {key} setting.");
    Require((bool?)saved["LowBatteryReminderEnabled"] is false && (int?)saved["LowBatteryThreshold"] == 35 &&
        (int?)saved["CriticalBatteryThreshold"] == 15, "Lost low battery settings.");
    Require((bool?)saved["AutoCollapseEnabled"] is false && (int?)saved["AutoCollapseDelaySeconds"] == 7,
        "Save lost custom auto-collapse preferences.");
    Require((bool?)saved["AutoHideOnFullscreen"] is false, "Save lost the fullscreen preference.");
    Require((bool?)saved["AcrylicEnabled"] is false && !saved.ContainsKey("TranslucentBackground"),
        "The existing background preference must round-trip under its original key.");
    Require((string?)saved["QqOpenShortcut"] == "Ctrl+Shift+Q" && (string?)saved["WeChatOpenShortcut"] == "Alt+F8",
        "Save lost a customized shortcut.");
    Require((bool?)saved["UsageReminderEnabled"] == false, "Save lost the disabled reminder preference.");

    Require((int?)saved["LowCodexQuotaThreshold"] == 40 && (int?)saved["CriticalCodexQuotaThreshold"] == 12,
        "Lost Codex quota settings.");
    foreach (var (low, critical) in new[] { (101, 10), (20, 20), (8, 15), (20, 0) })
    {
        saved["LowCodexQuotaThreshold"] = low;
        saved["CriticalCodexQuotaThreshold"] = critical;
        File.WriteAllText(path, saved.ToJsonString());
        foreach (var read in new[] { load, reload })
        {
            var fallback = read.Invoke(null, [path])!;
            Require(Value(fallback, "LowCodexQuotaThreshold") is 20 && Value(fallback, "CriticalCodexQuotaThreshold") is 10 &&
                Value(fallback, "LowBatteryThreshold") is 35, "Invalid Codex quota fallback.");
        }
    }
    foreach (var (low, critical) in new[] { (101, 10), (20, 20), (8, 15), (20, 0) })
    {
        saved["LowBatteryThreshold"] = low;
        saved["CriticalBatteryThreshold"] = critical;
        File.WriteAllText(path, saved.ToJsonString());
        Require(reload.Invoke(null, [path]) is null, "Reload accepted invalid battery thresholds.");
        var fallback = load.Invoke(null, [path])!;
        Require(Value(fallback, "LowBatteryThreshold") is 20 && Value(fallback, "CriticalBatteryThreshold") is 10 &&
            Value(fallback, "LowBatteryReminderEnabled") is false, "Battery fallback reset unrelated preferences.");
    }
    foreach (var delay in new[] { "0", "-1", "2147483647", "1.5", "null", "{}", "\"bad\"" })
    {
        File.WriteAllText(path, "{\"AutoCollapseEnabled\":false,\"AutoCollapseDelaySeconds\":" + delay + "}");
        var invalid = load.Invoke(null, [path])!;
        Require(reload.Invoke(null, [path]) is null, "Reload accepted an invalid delay.");
        Require(Value(invalid, "AutoCollapseEnabled") is false && Value(invalid, "AutoCollapseDelaySeconds") is 3,
            $"Invalid delay {delay} should reset only the delay.");
    }

    File.WriteAllText(path, """{"Theme":"Dark","QqOpenShortcut":{"bad":true},"WeChatOpenShortcut":"Alt+F8"}""");
    var malformed = load.Invoke(null, [path])!;
    Require(Value(malformed, "QqOpenShortcut") is null, "Invalid QQ shortcut type was not ignored.");
    Require(Value(malformed, "WeChatOpenShortcut") as string == "Alt+F8" &&
        Value(malformed, "Theme")?.ToString() == "Dark", "Invalid QQ shortcut discarded other settings.");

    File.WriteAllText(path, """{"Theme":"Dark","UsageReminderEnabled":false,"UsageReminderFirstMinutes":"invalid","UsageReminderSecondMinutes":3}""");
    var invalidMinutes = load.Invoke(null, [path])!;
    Require(reload.Invoke(null, [path]) is null, "Reload accepted invalid reminder thresholds.");
    Require(Value(invalidMinutes, "UsageReminderFirstMinutes") is 60 && Value(invalidMinutes, "UsageReminderSecondMinutes") is 90 &&
        Value(invalidMinutes, "UsageReminderEnabled") is false && Value(invalidMinutes, "Theme")?.ToString() == "Dark",
        "Invalid times should only reset the timing thresholds.");
}
finally
{
    File.Delete(path);
    folder.Delete();
}

Console.WriteLine("Settings and shortcut checks passed.");

ushort[]? Parse(string? shortcut) => (ushort[]?)parse.Invoke(null, [shortcut]);
JsonObject ReadSettings() => JsonNode.Parse(File.ReadAllText(path))!.AsObject();
object? Value(object record, string name) => settings.GetProperty(name)!.GetValue(record);

void CheckKeys(string shortcut, ushort[] expected) =>
    Require(Parse(shortcut) is { } actual && actual.SequenceEqual(expected), $"Unexpected keys for '{shortcut}'.");

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
