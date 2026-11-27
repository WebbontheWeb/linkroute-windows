using Linkroute.Core;

namespace Linkroute;

internal enum RouteReason
{
    Rule,
    Pinned,
    Following,
    Fallback,
}

internal sealed record RouteDecision(Target Target, RouteReason Reason, string? RulePattern = null)
{
    public override string ToString() => Reason switch
    {
        RouteReason.Rule => $"rule {RulePattern}",
        RouteReason.Pinned => "pinned",
        RouteReason.Following => "following last-used browser",
        _ => "fallback",
    };
}

/// <summary>
/// Decides where a link goes: a matching rule, else the current mode (follow / pinned),
/// else a sensible fallback.
/// </summary>
internal sealed class Router(BrowserCatalog catalog, SettingsStore store)
{
    private Settings S => store.Current;

    public void Pin(Target target)
    {
        S.Pinned = target;
        S.Mode = RouteMode.Pinned;
        store.Save();
    }

    public void Follow()
    {
        S.Mode = RouteMode.Follow;
        store.Save();
    }

    /// <summary>Where links go when no rule matches.</summary>
    public RouteDecision? ModeTarget()
    {
        switch (S.Mode)
        {
            case RouteMode.Pinned when S.Pinned is { } t && catalog.Get(t.Browser) is not null:
                return new RouteDecision(Validated(t), RouteReason.Pinned);
            case RouteMode.Follow when S.LastBrowser is { } id && catalog.Get(id) is not null:
                // No profile: Chromium browsers then open the link in their last-used profile window.
                return new RouteDecision(new Target(id), RouteReason.Following);
        }
        return Fallback() is { } f ? new RouteDecision(f, RouteReason.Fallback) : null;
    }

    public RouteDecision? Resolve(Uri url)
    {
        // Only consider rules whose browser is installed, so a rule for a removed browser
        // doesn't hide a broader rule that would still apply.
        var usable = S.Rules.Where(r => catalog.Get(r.Target.Browser) is not null);
        if (RuleMatcher.BestMatch(usable, url) is { } rule)
        {
            return new RouteDecision(Validated(rule.Target), RouteReason.Rule, rule.Pattern);
        }
        return ModeTarget();
    }

    /// <summary>Drops a profile that no longer exists, so the link opens at browser level instead.</summary>
    private Target Validated(Target target) =>
        target.Profile is { } id && catalog.Get(target.Browser) is { } b && !b.HasProfile(id)
            ? new Target(target.Browser)
            : target;

    /// <summary>A running browser, else Edge (always present on Windows), else anything.</summary>
    private Target? Fallback()
    {
        var running = catalog.RunningIds();
        var order = catalog.DisplayOrder(running);
        var pick = order.FirstOrDefault(b => running.Contains(b.Id))
            ?? catalog.Get("Microsoft Edge")
            ?? order.FirstOrDefault();
        return pick is null ? null : new Target(pick.Id);
    }
}
