namespace Linkroute.Core;

public enum RouteReason
{
    Rule,
    Pinned,
    Following,
    Fallback,
}

public sealed record RouteDecision(Target Target, RouteReason Reason, string? RulePattern = null)
{
    /// <summary>For the log. Leaves out the rule's pattern, which would reveal the link's domain.</summary>
    public string Describe() => Reason switch
    {
        RouteReason.Rule => "rule",
        RouteReason.Pinned => "pinned",
        RouteReason.Following => "following last-used browser",
        _ => "fallback",
    };

    /// <summary>For the dry-run log, which includes domains on purpose.</summary>
    public string DescribeWithPattern() => Reason == RouteReason.Rule ? $"rule {RulePattern}" : Describe();
}

/// <summary>What the router needs to know about the browsers on this PC.</summary>
public interface IInstalledBrowsers
{
    bool IsInstalled(string browser);

    /// <summary>False only when the browser's profiles are known and this isn't one of them.</summary>
    bool HasProfile(string browser, string profile);

    /// <summary>The browser to use when neither a rule nor the mode names an installed one.</summary>
    string? Fallback();
}

/// <summary>
/// Decides where a link goes: a matching rule, else the current mode (follow / pinned),
/// else a sensible fallback.
/// </summary>
public sealed class Router(IInstalledBrowsers browsers, SettingsStore store)
{
    public void Pin(Target target)
    {
        var settings = store.Current;
        settings.Pinned = target;
        settings.Mode = RouteMode.Pinned;
        store.Save();
    }

    public void Follow()
    {
        store.Current.Mode = RouteMode.Follow;
        store.Save();
    }

    /// <summary>Where links go when no rule matches.</summary>
    public RouteDecision? ModeTarget()
    {
        var settings = store.Current;
        switch (settings.Mode)
        {
            case RouteMode.Pinned when settings.Pinned is { } t && browsers.IsInstalled(t.Browser):
                return new RouteDecision(Validated(t), RouteReason.Pinned);
            case RouteMode.Follow when settings.LastBrowser is { } id && browsers.IsInstalled(id):
                // No profile: Chromium browsers then open the link in their last-used profile window.
                return new RouteDecision(new Target(id), RouteReason.Following);
        }
        return browsers.Fallback() is { } f ? new RouteDecision(new Target(f), RouteReason.Fallback) : null;
    }

    public RouteDecision? Resolve(Uri url)
    {
        // Only consider rules whose browser is installed, so a rule for a removed browser
        // doesn't hide a broader rule that would still apply.
        var usable = store.Current.Rules.Where(r => browsers.IsInstalled(r.Target.Browser));
        if (RuleMatcher.BestMatch(usable, url) is { } rule)
        {
            return new RouteDecision(Validated(rule.Target), RouteReason.Rule, rule.Pattern);
        }
        return ModeTarget();
    }

    /// <summary>Drops a profile that no longer exists, so the link opens at browser level instead.</summary>
    private Target Validated(Target target) =>
        target.Profile is { } id && !browsers.HasProfile(target.Browser, id) ? new Target(target.Browser) : target;
}
