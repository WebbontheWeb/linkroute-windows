using System.Globalization;
using System.Net;
using System.Net.Sockets;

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
/// <item>Patterns containing <c>?</c>, <c>#</c>, <c>@</c>, a space in the host, or a <c>*</c> anywhere but the start are invalid.</item>
/// <item>Paths may be written plainly or percent-encoded (<c>/My Team</c> or <c>/My%20Team</c>).</item>
/// <item>International domains match in either form (<c>münchen.de</c> or <c>xn--mnchen-3ya.de</c>).</item>
/// </list>
/// When several rules match, the most specific one wins (more host labels, then longer path);
/// ties go to the rule listed first.
/// </remarks>
public static class RuleMatcher
{
    public sealed record Pattern(string Host, string Path);

    public static Pattern? Parse(string raw)
    {
        var p = raw.Trim();
        foreach (var scheme in new[] { "https://", "http://" })
        {
            if (p.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) p = p[scheme.Length..];
        }
        if (p.StartsWith("*.", StringComparison.Ordinal)) p = p[2..];

        if (p.IndexOfAny(['?', '#', '@', '*', '\t']) >= 0) return null;

        var slash = p.IndexOf('/');
        var hostPart = slash >= 0 ? p[..slash] : p;
        var path = slash >= 0 ? p[slash..] : "";

        // Drop a :port. An IPv6 address has colons of its own, inside brackets.
        var colon = hostPart.IndexOf(':', Math.Max(hostPart.IndexOf(']'), 0));
        if (colon >= 0)
        {
            if (!hostPart[(colon + 1)..].All(char.IsAsciiDigit)) return null;
            hostPart = hostPart[..colon];
        }

        return NormalizeHost(hostPart) is { } host ? new Pattern(host, NormalizePath(path)) : null;
    }

    /// <summary>One spelling per host: lowercase, no trailing dot, punycode, canonical IPv6. null if invalid.</summary>
    private static string? NormalizeHost(string host)
    {
        host = host.ToLowerInvariant().TrimEnd('.');  // "example.com." is example.com
        if (host.Length == 0 || host.Any(char.IsWhiteSpace)) return null;
        if (host[0] == '[')
        {
            return host[^1] == ']' && IPAddress.TryParse(host[1..^1], out var ip)
                && ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ip}]" : null;
        }
        if (host.All(char.IsAscii)) return host;
        try
        {
            return new IdnMapping().GetAscii(host);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Applied to rules and links alike, so an encoded path matches a plain one.</summary>
    private static string NormalizePath(string path) =>
        Uri.UnescapeDataString(path).ToLowerInvariant().TrimEnd('/');

    /// <summary>null if the pattern doesn't match; otherwise a specificity score (higher = more specific).</summary>
    public static int? Score(string pattern, Uri url)
    {
        if (Parse(pattern) is not { } p) return null;
        if (!url.IsAbsoluteUri) return null;

        if (NormalizeHost(url.Host) is not { } urlHost) return null;
        if (urlHost != p.Host && !urlHost.EndsWith("." + p.Host, StringComparison.Ordinal)) return null;

        if (p.Path.Length > 0)
        {
            var urlPath = NormalizePath(url.AbsolutePath);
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
