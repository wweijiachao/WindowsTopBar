using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace WindowsTopBar;

[JsonConverter(typeof(JsonStringEnumConverter<TopBarTheme>))]
internal enum TopBarTheme { System, Dark, Light }

internal sealed record AppearanceSettings
{
    public const string DefaultShortcutFolder = "Shortcuts";
    public const int DefaultAutoCollapseDelaySeconds = 3;
    public const int DefaultLowBatteryThreshold = 20;
    public const int DefaultCriticalBatteryThreshold = 10;
    public const int DefaultLowCodexQuotaThreshold = 20;
    public const int DefaultCriticalCodexQuotaThreshold = 10;
    public const int DefaultUsageReminderFirstMinutes = 60;
    public const int DefaultUsageReminderSecondMinutes = 90;
    private const string DefaultQqOpenShortcut = "Ctrl+Alt+X";
    private const string DefaultWeChatOpenShortcut = "Ctrl+Alt+W";

    public TopBarTheme Theme { get; init; } = TopBarTheme.System;
    // Keep the existing preference across the switch from native acrylic to WPF.
    [JsonPropertyName("AcrylicEnabled")]
    public bool TranslucentBackground { get; init; } = true;
    public bool UsageReminderEnabled { get; init; } = true;
    public bool AutoHideOnFullscreen { get; init; } = true;
    [JsonConverter(typeof(AnimationNumberConverter))]
    public double TopClockAnimationSpeed { get; init; } = 1;
    [JsonConverter(typeof(AnimationNumberConverter))]
    public double TopClockAnimationBounce { get; init; } = 0.25;
    public bool TopClockEnabled { get; init; } = true;
    public bool TopClockHideNearPointer { get; init; } = true;
    public bool TopClockAvoidTopmost { get; init; } = true;
    public bool TopClockHideOnFullscreen { get; init; } = true;
    public bool AutoCollapseEnabled { get; init; } = true;
    public bool LowBatteryReminderEnabled { get; init; } = true;
    public bool CollapsedMessengerFlashEnabled { get; init; } = true;

    [JsonConverter(typeof(IntervalConverter))]
    public int LowBatteryThreshold { get; init; } = DefaultLowBatteryThreshold;

    [JsonConverter(typeof(IntervalConverter))]
    public int CriticalBatteryThreshold { get; init; } = DefaultCriticalBatteryThreshold;

    [JsonConverter(typeof(IntervalConverter))]
    public int LowCodexQuotaThreshold { get; init; } = DefaultLowCodexQuotaThreshold;

    [JsonConverter(typeof(IntervalConverter))]
    public int CriticalCodexQuotaThreshold { get; init; } = DefaultCriticalCodexQuotaThreshold;

    [JsonConverter(typeof(IntervalConverter))]
    public int AutoCollapseDelaySeconds { get; init; } = DefaultAutoCollapseDelaySeconds;

    [JsonConverter(typeof(IntervalConverter))]
    public int UsageReminderFirstMinutes { get; init; } = DefaultUsageReminderFirstMinutes;

    [JsonConverter(typeof(IntervalConverter))]
    public int UsageReminderSecondMinutes { get; init; } = DefaultUsageReminderSecondMinutes;

    public string? ShortcutFolder { get; init; } = DefaultShortcutFolder;

    [JsonConverter(typeof(ShortcutStringConverter))]
    public string? QqOpenShortcut { get; init; } = DefaultQqOpenShortcut;

    [JsonConverter(typeof(ShortcutStringConverter))]
    public string? WeChatOpenShortcut { get; init; } = DefaultWeChatOpenShortcut;

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowsTopBar");

    public static string FilePath { get; } = Path.Combine(Folder, "settings.json");
    public static string PositionPath { get; } = Path.Combine(Folder, "position.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static AppearanceSettings Load(string path) => Read(path, strict: false) ?? new();

    // An editor may briefly remove, lock or truncate the file while saving.
    public static AppearanceSettings? TryReload(string path) => Read(path, strict: true);

    private static AppearanceSettings? Read(string path, bool strict)
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var settings = JsonSerializer.Deserialize<AppearanceSettings>(file, JsonOptions);
            if (settings is null || !Enum.IsDefined(settings.Theme))
            {
                return null;
            }

            if (!double.IsFinite(settings.TopClockAnimationSpeed) ||
                (settings.TopClockAnimationSpeed != 0 && settings.TopClockAnimationSpeed is < 0.25 or > 3))
            {
                if (strict) return null;
                settings = settings with { TopClockAnimationSpeed = 1 };
            }
            if (!double.IsFinite(settings.TopClockAnimationBounce) || settings.TopClockAnimationBounce is < 0 or > 0.4)
            {
                if (strict) return null;
                settings = settings with { TopClockAnimationBounce = 0.25 };
            }
            if (settings.LowBatteryThreshold is < 1 or > 100 || settings.CriticalBatteryThreshold < 1 ||
                settings.CriticalBatteryThreshold >= settings.LowBatteryThreshold)
            {
                if (strict) return null;
                settings = settings with
                {
                    LowBatteryThreshold = DefaultLowBatteryThreshold,
                    CriticalBatteryThreshold = DefaultCriticalBatteryThreshold
                };
            }
            if (settings.LowCodexQuotaThreshold > 100 || settings.CriticalCodexQuotaThreshold < 1 ||
                settings.CriticalCodexQuotaThreshold >= settings.LowCodexQuotaThreshold)
            {
                settings = settings with
                {
                    LowCodexQuotaThreshold = DefaultLowCodexQuotaThreshold,
                    CriticalCodexQuotaThreshold = DefaultCriticalCodexQuotaThreshold
                };
            }
            if (settings.AutoCollapseDelaySeconds is <= 0 or > int.MaxValue / 1000)
            {
                if (strict) return null;
                settings = settings with { AutoCollapseDelaySeconds = DefaultAutoCollapseDelaySeconds };
            }
            if (settings.UsageReminderFirstMinutes <= 0 || settings.UsageReminderSecondMinutes <= settings.UsageReminderFirstMinutes)
            {
                if (strict) return null;
                settings = settings with
                {
                    UsageReminderFirstMinutes = DefaultUsageReminderFirstMinutes,
                    UsageReminderSecondMinutes = DefaultUsageReminderSecondMinutes
                };
            }
            return settings;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Could not load WindowsTopBar settings: {0}", error.Message);
            return null;
        }
    }

    public static void PrepareForEditing(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                new AppearanceSettings().TrySave(path);
                return;
            }

            if (JsonNode.Parse(File.ReadAllText(path)) is JsonObject settings)
            {
                var addedDefaults = settings.TryAdd(nameof(ShortcutFolder), DefaultShortcutFolder);
                addedDefaults |= settings.TryAdd(nameof(QqOpenShortcut), DefaultQqOpenShortcut);
                addedDefaults |= settings.TryAdd(nameof(WeChatOpenShortcut), DefaultWeChatOpenShortcut);
                addedDefaults |= settings.TryAdd(nameof(UsageReminderEnabled), true);
                addedDefaults |= settings.TryAdd(nameof(AutoHideOnFullscreen), true);
                addedDefaults |= settings.TryAdd(nameof(TopClockAnimationSpeed), 1);
                addedDefaults |= settings.TryAdd(nameof(TopClockAnimationBounce), 0.25);
                addedDefaults |= settings.TryAdd(nameof(TopClockEnabled), true);
                addedDefaults |= settings.TryAdd(nameof(TopClockHideNearPointer), true);
                addedDefaults |= settings.TryAdd(nameof(TopClockAvoidTopmost), true);
                addedDefaults |= settings.TryAdd(nameof(TopClockHideOnFullscreen), true);
                addedDefaults |= settings.TryAdd(nameof(AutoCollapseEnabled), true);
                addedDefaults |= settings.TryAdd(nameof(LowBatteryReminderEnabled), true);
                addedDefaults |= settings.TryAdd(nameof(CollapsedMessengerFlashEnabled), true);
                addedDefaults |= settings.TryAdd(nameof(LowBatteryThreshold), DefaultLowBatteryThreshold);
                addedDefaults |= settings.TryAdd(nameof(CriticalBatteryThreshold), DefaultCriticalBatteryThreshold);
                addedDefaults |= settings.TryAdd(nameof(LowCodexQuotaThreshold), DefaultLowCodexQuotaThreshold);
                addedDefaults |= settings.TryAdd(nameof(CriticalCodexQuotaThreshold), DefaultCriticalCodexQuotaThreshold);
                addedDefaults |= settings.TryAdd(nameof(AutoCollapseDelaySeconds), DefaultAutoCollapseDelaySeconds);
                addedDefaults |= settings.TryAdd(nameof(UsageReminderFirstMinutes), DefaultUsageReminderFirstMinutes);
                addedDefaults |= settings.TryAdd(nameof(UsageReminderSecondMinutes), DefaultUsageReminderSecondMinutes);
                if (addedDefaults)
                {
                    TryWrite(path, JsonSerializer.SerializeToUtf8Bytes(settings, JsonOptions));
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Could not prepare WindowsTopBar settings for editing: {0}", error.Message);
        }
    }

    public bool TrySave(string path) => TryWrite(path, JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions));

    // Dragging must not rewrite user-edited preferences, even if settings.json is incomplete.
    public static FloatingPosition? LoadPosition(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<FloatingPosition>(File.ReadAllBytes(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static bool TrySavePosition(string path, FloatingPosition position) =>
        TryWrite(path, JsonSerializer.SerializeToUtf8Bytes(position, JsonOptions));

    private static bool TryWrite(string path, byte[] content)
    {
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(temporaryPath, content);
            File.Move(temporaryPath, path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not save WindowsTopBar settings: {0}", error.Message);
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning("Could not remove temporary settings: {0}", cleanupError.Message);
            }

            return false;
        }
    }

    private sealed class AnimationNumberConverter : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var value)) return value;
            reader.Skip();
            return double.NaN;
        }

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }

    private sealed class IntervalConverter : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var value))
            {
                return value;
            }

            reader.Skip();
            return 0;
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }

    private sealed class ShortcutStringConverter : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                return reader.GetString();
            }

            // Ignore a malformed shortcut without discarding the other settings.
            reader.Skip();
            return null;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }
}
