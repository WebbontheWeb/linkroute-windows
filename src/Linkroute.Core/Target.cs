namespace Linkroute.Core;

/// <summary>Where a link should open: a browser, optionally pinned to one of its profiles.</summary>
/// <param name="Browser">
/// The browser's key under <c>SOFTWARE\Clients\StartMenuInternet</c>, e.g. "Google Chrome".
/// </param>
/// <param name="Profile">
/// Chromium: the profile directory name ("Default", "Profile 1").
/// Firefox: the profile name from profiles.ini.
/// null: let the browser decide (Chromium browsers use their last-used profile).
/// </param>
public sealed record Target(string Browser, string? Profile = null);

/// <summary>A domain rule: links whose URL matches <see cref="Pattern"/> always open in <see cref="Target"/>.</summary>
public sealed class Rule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Pattern { get; set; } = "";
    public Target Target { get; set; } = new("");
    public bool Enabled { get; set; } = true;

    public Rule() { }

    public Rule(string pattern, Target target, bool enabled = true)
    {
        Pattern = pattern;
        Target = target;
        Enabled = enabled;
    }
}
