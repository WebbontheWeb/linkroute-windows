using System.Text.Json;
using System.Text.Json.Serialization;

namespace Linkroute.Core;

public enum RouteMode
{
    /// <summary>Open in whichever browser was last in front.</summary>
    Follow,
    /// <summary>Open in the browser/profile chosen in the menu.</summary>
    Pinned,
}

/// <summary>Everything Linkroute remembers, stored as JSON in %APPDATA%\Linkroute\settings.json.</summary>
public sealed class Settings
{
    public RouteMode Mode { get; set; } = RouteMode.Follow;
    public Target? Pinned { get; set; }
    /// <summary>Browser ID of the browser most recently brought to the front.</summary>
    public string? LastBrowser { get; set; }
    public List<Rule> Rules { get; set; } = [];
    /// <summary>Log routing decisions (including hosts) without opening anything.</summary>
    public bool DryRun { get; set; }
}

/// <summary>Loads and saves <see cref="Settings"/>. Never overwrites a file it couldn't read.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        // The README invites editing this file by hand.
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _path;
    private readonly Action<string> _logError;
    private Settings _current = new();
    /// <summary>The file exists but couldn't be opened (e.g. locked); keep trying rather than lose it.</summary>
    private bool _unread = true;
    /// <summary>The file isn't valid settings JSON: copy it aside before the first save replaces it.</summary>
    private bool _backUpFirst;

    public SettingsStore(string path, Action<string> logError)
    {
        _path = path;
        _logError = logError;
        // A lock held by a sync client, a virus scanner or our own save is normally gone in a moment.
        for (var attempt = 1; ; attempt++)
        {
            var error = TryLoad();
            if (error is null) break;
            if (attempt == 5)
            {
                _logError($"Couldn't open settings, using defaults until it works: {error}");
                break;
            }
            Thread.Sleep(50);
        }
    }

    public Settings Current
    {
        get
        {
            if (_unread) TryLoad();
            return _current;
        }
    }

    /// <summary>Raised after every save, so the tray icon and open windows can refresh.</summary>
    public event Action? Changed;

    public void Save()
    {
        try
        {
            if (_unread)
            {
                _logError("Settings not saved: the existing file still can't be opened");
            }
            else
            {
                Write();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logError($"Couldn't save settings: {e.Message}");
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Adds a rule, or retargets the existing one that matches the same links ("*.acme.com" is
    /// "acme.com"): a second rule would tie with it, and the first one listed wins.
    /// </summary>
    public void SetRule(string pattern, Target target)
    {
        var rules = Current.Rules;
        var parsed = RuleMatcher.Parse(pattern);
        var existing = parsed is null ? null : rules.FirstOrDefault(r => RuleMatcher.Parse(r.Pattern) == parsed);
        if (existing is not null)
        {
            existing.Target = target;
            existing.Enabled = true;
        }
        else
        {
            rules.Add(new Rule(pattern, target));
        }
        Save();
    }

    private void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        if (_backUpFirst)
        {
            // If this throws, the save is abandoned and the original stays put.
            var backup = $"{_path}.unreadable.{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            if (File.Exists(_path)) File.Copy(_path, backup, overwrite: true);
            _backUpFirst = false;
            _logError($"Kept the unreadable settings file as {backup}");
        }
        // Write then swap, so a crash mid-write can't leave a truncated file.
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_current, Json));
        File.Move(temp, _path, overwrite: true);
    }

    /// <summary>Returns why the file couldn't be opened, or null once there's nothing left to retry.</summary>
    private string? TryLoad()
    {
        try
        {
            if (File.Exists(_path))
            {
                _current = Clean(JsonSerializer.Deserialize<Settings>(File.ReadAllText(_path), Json) ?? new Settings());
            }
        }
        catch (JsonException e)
        {
            _backUpFirst = true;
            _logError($"Settings file isn't valid, using defaults: {e.Message}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
        _unread = false;
        return null;
    }

    /// <summary>A hand-edited file can hold nulls the types don't allow; blank rules do nothing.</summary>
    private static Settings Clean(Settings settings)
    {
        settings.Rules = (settings.Rules ?? [])
            .Where(r => r is { Target.Browser: not null } && !string.IsNullOrWhiteSpace(r.Pattern)).ToList();
        if (settings.Pinned is { Browser: null }) settings.Pinned = null;
        return settings;
    }
}
