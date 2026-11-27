namespace Linkroute.Core;

/// <summary>
/// Matches URLs against rule patterns.
/// </summary>
/// <remarks>
/// Pattern syntax (case-insensitive):
/// <list type="bullet">
/// <item><c>example.com</c> — example.com and every subdomain (www.example.com, app.example.com)</item>
/// <item><c>*.example.com</c> — same as above; the <c>*.</c> is optional</item>
/// <item><c>github.com/acme</c> — that host, limited to paths under /acme</item>
/// <item>A leading <c>http://</c> or <c>https://</c>, any <c>:port</c>, and a trailing <c>.</c> on the host are ignored.</item>
/// <item>Patterns containing <c>?</c>, <c>#</c>, <c>@</c>, spaces, or a <c>*</c> anywhere but the start are invalid.</item>
/// </list>
/// When several rules match, the most specific one wins (more host labels, then longer path);
/// ties go to the rule listed first.
/// </remarks>
public static class RuleMatcher
{
    public sealed record Pattern(string Host, string Path);

    public static Pattern? Parse(string raw)
    {
        var p = raw.Trim().ToLowerInvariant();
        foreach (var scheme in new[] { "https://", "http://" })
        {
            if (p.StartsWith(scheme, StringComparison.Ordinal)) p = p[scheme.Length..];
        }
        if (p.StartsWith("*.", StringComparison.Ordinal)) p = p[2..];

        if (p.IndexOfAny(['?', '#', '@', '*', ' ', '\t']) >= 0) return null;

        var slash = p.IndexOf('/');
        var hostPart = slash >= 0 ? p[..slash] : p;
        var path = slash >= 0 ? p[slash..] : "";

        var host = hostPart.Split(':')[0].TrimEnd('.');
        if (host.Length == 0) return null;
        return new Pattern(host, path.TrimEnd('/'));
    }

    /// <summary>null if the pattern doesn't match; otherwise a specificity score (higher = more specific).</summary>
    public static int? Score(string pattern, Uri url)
    {
        if (Parse(pattern) is not { } p) return null;
        if (!url.IsAbsoluteUri) return null;

        var urlHost = url.Host.ToLowerInvariant().TrimEnd('.');  // "example.com." is example.com
        if (urlHost.Length == 0) return null;
        if (urlHost != p.Host && !urlHost.EndsWith("." + p.Host, StringComparison.Ordinal)) return null;

        if (p.Path.Length > 0)
        {
            var urlPath = Uri.UnescapeDataString(url.AbsolutePath).ToLowerInvariant().TrimEnd('/');
            if (urlPath != p.Path && !urlPath.StartsWith(p.Path + "/", StringComparison.Ordinal)) return null;
        }
        return p.Host.Split('.').Length * 1000 + p.Path.Length;
    }

    public static bool IsValid(string pattern) => Parse(pattern) is not null;

    public static bool Matches(string pattern, Uri url) => Score(pattern, url) is not null;

    public static Rule? BestMatch(IEnumerable<Rule> rules, Uri url)
    {
        Rule? best = null;
        var bestScore = int.MinValue;
        foreach (var rule in rules)
        {
            if (!rule.Enabled || Score(rule.Pattern, url) is not { } s) continue;
            if (best is null || s > bestScore)
            {
                best = rule;
                bestScore = s;
            }
        }
        return best;
    }
}
