using System.Text.Json;
using System.Text.Json.Serialization;
using Linkroute.Core;

namespace Linkroute;

internal enum RouteMode
{
    /// <summary>Open in whichever browser was last in front.</summary>
    Follow,
    /// <summary>Open in the browser/profile chosen in the menu.</summary>
    Pinned,
}

/// <summary>Everything Linkroute remembers, stored as JSON in %APPDATA%\Linkroute\settings.json.</summary>
internal sealed class Settings
{
    public RouteMode Mode { get; set; } = RouteMode.Follow;
    public Target? Pinned { get; set; }
    /// <summary>Browser ID of the browser most recently brought to the front.</summary>
    public string? LastBrowser { get; set; }
    public List<Rule> Rules { get; set; } = [];
    /// <summary>Log routing decisions (including hosts) without opening anything.</summary>
    public bool DryRun { get; set; }
}

internal sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Linkroute", "settings.json");

    public Settings Current { get; }

    public SettingsStore()
    {
        Current = Load();
    }

    /// <summary>Raised after every save, so the tray icon and open windows can refresh.</summary>
    public event Action? Changed;

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Write then swap, so a crash mid-write can't leave a truncated file.
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, Json));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Couldn't save settings: {e.Message}");
        }
        Changed?.Invoke();
    }

    /// <summary>Adds a rule, replacing any existing rule with the same pattern.</summary>
    public void SetRule(string pattern, Target target)
    {
        var existing = Current.Rules.FirstOrDefault(r => string.Equals(r.Pattern, pattern, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Target = target;
            existing.Enabled = true;
        }
        else
        {
            Current.Rules.Add(new Rule(pattern, target));
        }
        Save();
    }

    private static Settings Load()
    {
        if (!File.Exists(FilePath)) return new Settings();
        try
        {
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the unreadable file instead of letting the next save overwrite it.
            var backup = $"{FilePath}.unreadable.{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            try { File.Copy(FilePath, backup); } catch (IOException) { }
            Log.Error($"Couldn't read settings (backed up to {backup}): {e.Message}");
            return new Settings();
        }
    }
}
