using System.Diagnostics.CodeAnalysis;

namespace Linkroute.Core;

/// <summary>
/// Gives every target its own title, so a title picked from a list leads back to exactly one target.
/// </summary>
/// <remarks>
/// Plain titles can collide: two installs of Firefox have the same name, and a deleted profile shows its
/// folder name ("Profile 1"), which may be another profile's display name.
/// </remarks>
public sealed class TargetTitles
{
    private readonly Dictionary<Target, string> _titles = [];
    private readonly Dictionary<string, Target> _targets = [];

    /// <summary>The target's title, adding it as <paramref name="title"/> (made unique) if it's new.</summary>
    public string Add(Target target, string title)
    {
        if (_titles.TryGetValue(target, out var known)) return known;
        var unique = title;
        if (_targets.ContainsKey(unique)) unique = $"{title} ({target.Profile ?? target.Browser})";
        for (var n = 2; _targets.ContainsKey(unique); n++) unique = $"{title} ({n})";
        _titles[target] = unique;
        _targets[unique] = target;
        return unique;
    }

    public bool TryGetTarget(string title, [NotNullWhen(true)] out Target? target) => _targets.TryGetValue(title, out target);
}
