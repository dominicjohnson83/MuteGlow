using System.Text.Json;
using System.Text.Json.Serialization;

namespace MuteGlow.Core;

/// <summary>User preferences, persisted as JSON. Defaults are safe: glow on, hidden from screen sharing.</summary>
public sealed class AppSettings
{
    public bool GlowEnabled { get; set; } = true;

    /// <summary>When true the glow is excluded from screen capture and screen sharing (Windows 10 2004+).</summary>
    public bool HideGlowFromScreenSharing { get; set; } = true;

    /// <summary>Set once the first-run "MuteGlow is in your notification area" tip has been shown.</summary>
    public bool HasSeenWelcome { get; set; }

    /// <summary>Extra mic-button names for non-English Teams, shown while the mic is muted.</summary>
    public List<string> ExtraMutedLabels { get; set; } = [];

    /// <summary>Extra mic-button names for non-English Teams, shown while the mic is live.</summary>
    public List<string> ExtraUnmutedLabels { get; set; } = [];

    public MicLabelMatcher CreateMatcher() => new(ExtraMutedLabels, ExtraUnmutedLabels);
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

/// <summary>Loads and saves <see cref="AppSettings"/>. A missing or corrupt file yields defaults; it never throws.</summary>
public sealed class SettingsStore
{
    private readonly string? _path;

    /// <param name="path">JSON file path, or null for an in-memory store (tests).</param>
    public SettingsStore(string? path)
    {
        _path = path;
        Current = Load(path);
    }

    public AppSettings Current { get; }

    public static string DefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MuteGlow", "settings.json");

    public void Save()
    {
        if (_path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, SettingsJsonContext.Default.AppSettings));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Preferences are a convenience; failing to persist must never affect detection.
        }
    }

    /// <summary>A settings file larger than this is ignored (the real file is a few hundred bytes).</summary>
    public const long MaxFileBytes = 64 * 1024;

    private static AppSettings Load(string? path)
    {
        if (path is null) return new AppSettings();
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxFileBytes) return new AppSettings();
            return JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJsonContext.Default.AppSettings)
                   ?? new AppSettings();
        }
        catch (Exception)
        {
            // Hand-edited, corrupt, locked or hostile settings must never stop MuteGlow from starting.
            return new AppSettings();
        }
    }
}
