namespace Linkroute.Core;

/// <summary>Decides which incoming links are acceptable and how they're passed on.</summary>
public static class Links
{
    public static bool IsWebUrl(Uri url) =>
        url.IsAbsoluteUri
        && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
        && url.Host.Length > 0;

    /// <summary>
    /// Turns what Windows handed us into a link we're willing to route: an http(s) URL, or a
    /// <c>file:</c> URI for an existing local file (an .html file opened with Linkroute).
    /// Anything else — <c>javascript:</c>, <c>file:</c> URLs from a link, <c>--some-flag</c> — is refused.
    /// </summary>
    /// <param name="fileExists">Injected so tests don't touch the disk.</param>
    public static Uri? Accept(string raw, Func<string, bool> fileExists)
    {
        var s = raw.Trim();
        if (s.Length == 0 || s.StartsWith('-')) return null;

        // A local path (C:\..., \\server\...) only arrives via the HTML file association.
        if (WinPath.IsFullyQualified(s) && !s.Contains("://", StringComparison.Ordinal))
        {
            return fileExists(s) && Uri.TryCreate(s, UriKind.Absolute, out var file) && file.IsFile
                && IsSafeArgument(file.AbsoluteUri) ? file : null;
        }

        // The safety check matters for hosts: unlike the rest of a URL they aren't percent-encoded,
        // and Uri tolerates some odd characters in them (e.g. a non-breaking space).
        return Uri.TryCreate(s, UriKind.Absolute, out var url) && IsWebUrl(url) && IsSafeArgument(url.AbsoluteUri)
            ? url : null;
    }

    /// <summary>
    /// The form a link is passed to a browser in: never contains spaces or quotes, and starts with a
    /// scheme, so it can't be read as a switch.
    /// </summary>
    /// <remarks>
    /// <see cref="Uri.AbsoluteUri"/> guarantees that by percent-encoding, but it also rewrites harmless
    /// parts (<c>%41</c> → <c>A</c>, a stray <c>%</c> → <c>%25</c>), which can break signed links. So what
    /// follows the host is passed on as written whenever it's plain, safe ASCII. The scheme and host always
    /// come from the parsed URL, so the browser can't see a different host than the rules did.
    /// </remarks>
    public static string ToArgument(Uri url)
    {
        var s = WithOriginalPath(url) ?? url.AbsoluteUri;
        if (!IsSafeArgument(s)) throw new ArgumentException("Link can't be passed safely on a command line.", nameof(url));
        return s;
    }

    private static string? WithOriginalPath(Uri url)
    {
        if (!IsWebUrl(url)) return null;
        var original = url.OriginalString;
        var scheme = original.IndexOf("://", StringComparison.Ordinal);
        if (scheme != url.Scheme.Length) return null;
        var start = original.IndexOfAny(['/', '\\', '?', '#'], scheme + 3);
        if (start < 0) return null;
        var rest = original[start..];
        // Browsers read '\' as '/', and before a closing quote it would escape it: leave those encoded.
        if (!rest.All(c => c is > ' ' and < '\x7f' and not ('"' or '\\'))) return null;
        return url.GetLeftPart(UriPartial.Authority) + (rest[0] == '/' ? "" : "/") + rest;
    }

    /// <summary>True when <paramref name="s"/> can't split into several arguments or be read as a switch.</summary>
    public static bool IsSafeArgument(string s) =>
        s.Length > 0
        && !s.StartsWith('-') && !s.StartsWith('/')
        && !s.Any(c => char.IsWhiteSpace(c) || c == '"' || char.IsControl(c));

    /// <summary>Host + path only — never userinfo, so "https://google.com@evil.com" shows as "evil.com".</summary>
    public static string Shorten(Uri url)
    {
        if (url.IsFile) return WinPath.FileName(url.LocalPath);
        if (url.Host.Length == 0) return "link";
        var path = Uri.UnescapeDataString(url.AbsolutePath);
        var s = url.Host + (path == "/" ? "" : path);
        return s.Length > 50 ? s[..47] + "…" : s;
    }

    /// <summary>The domain the picker offers to make a rule for: the host without "www." (but www.com stays whole).</summary>
    public static string? RuleDomain(Uri url)
    {
        if (!IsWebUrl(url)) return null;
        var host = url.Host.ToLowerInvariant();
        return host.StartsWith("www.", StringComparison.Ordinal) && host.IndexOf('.', 4) > 0 ? host[4..] : host;
    }
}
