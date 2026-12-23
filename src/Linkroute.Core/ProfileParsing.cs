using System.Globalization;
using System.Text.Json;

namespace Linkroute.Core;

/// <summary>
/// Reads the profile list out of a Chromium-family browser's <c>Local State</c> JSON file
/// (Chrome, Edge, Vivaldi, Brave, Chromium).
/// </summary>
public sealed class ChromiumLocalState
{
    /// <param name="Id">Directory name, e.g. "Profile 1".</param>
    /// <param name="Name">Display name, e.g. "Work".</param>
    public sealed record Profile(string Id, string Name);

    public IReadOnlyList<Profile> Profiles { get; }
    public string? LastUsed { get; }

    public ChromiumLocalState(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var profiles = new List<Profile>();
        if (doc.RootElement.ValueKind == JsonValueKind.Object
            && doc.RootElement.TryGetProperty("profile", out var profile) && profile.ValueKind == JsonValueKind.Object)
        {
            if (profile.TryGetProperty("info_cache", out var cache) && cache.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in cache.EnumerateObject())
                {
                    if (entry.Value.ValueKind != JsonValueKind.Object) continue;
                    var name = entry.Value.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                        ? n.GetString() : null;
                    profiles.Add(new Profile(entry.Name, string.IsNullOrEmpty(name) ? entry.Name : name));
                }
            }
            if (profile.TryGetProperty("last_used", out var last) && last.ValueKind == JsonValueKind.String)
            {
                LastUsed = last.GetString();
            }
        }
        profiles.Sort((a, b) => NaturalCompare(a.Name, b.Name));
        Profiles = profiles;
    }

    /// <summary>Finder-style ordering: case-insensitive, with "Profile 2" before "Profile 10".</summary>
    public static int NaturalCompare(string a, string b) =>
        string.Compare(a, b, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
}

/// <summary>Reads profile names from Firefox's <c>profiles.ini</c>.</summary>
public static class FirefoxProfiles
{
    public static IReadOnlyList<string> NamesFromIni(string text)
    {
        var names = new List<string>();
        var inProfileSection = false;
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inProfileSection = line.StartsWith("[Profile", StringComparison.Ordinal);
            }
            else if (inProfileSection && line.StartsWith("Name=", StringComparison.Ordinal))
            {
                names.Add(line["Name=".Length..]);
            }
        }
        return names;
    }
}
