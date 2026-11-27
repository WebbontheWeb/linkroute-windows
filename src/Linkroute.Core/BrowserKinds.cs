namespace Linkroute.Core;

public enum BrowserKind
{
    /// <summary>Accepts --profile-directory=&lt;dir&gt;; profiles listed in &lt;User Data&gt;\Local State.</summary>
    Chromium,
    /// <summary>Accepts -P &lt;name&gt;; profiles listed in %APPDATA%\Mozilla\Firefox\profiles.ini.</summary>
    Firefox,
    /// <summary>No usable profile targeting (Opera, Arc, others).</summary>
    Plain,
}

public static class BrowserKinds
{
    /// <summary>
    /// Chromium browsers whose --profile-directory flag works. Opera and Arc are deliberately absent:
    /// they ignore the flag, so they're treated as plain browsers.
    /// </summary>
    private static readonly HashSet<string> ChromiumExes =
        new(["chrome.exe", "msedge.exe", "brave.exe", "vivaldi.exe"], StringComparer.OrdinalIgnoreCase);

    public static BrowserKind Of(string exePath)
    {
        var file = WinPath.FileName(exePath);
        if (ChromiumExes.Contains(file)) return BrowserKind.Chromium;
        if (file.Equals("firefox.exe", StringComparison.OrdinalIgnoreCase)) return BrowserKind.Firefox;
        return BrowserKind.Plain;
    }

    /// <summary>
    /// Where a Chromium browser keeps its profiles, derived from where it's installed.
    /// </summary>
    /// <remarks>
    /// Chromium browsers install to <c>&lt;root&gt;\&lt;vendor path&gt;\Application\x.exe</c> and keep data in
    /// <c>%LOCALAPPDATA%\&lt;vendor path&gt;\User Data</c>, whichever root they were installed under:
    /// <c>Google\Chrome</c>, <c>Google\Chrome SxS</c> (Canary), <c>Microsoft\Edge Beta</c>,
    /// <c>BraveSoftware\Brave-Browser</c>, <c>Vivaldi</c>, <c>Chromium</c>.
    /// </remarks>
    /// <param name="installRoots">Program Files, Program Files (x86), and %LOCALAPPDATA%.</param>
    public static string? ChromiumUserDataDir(string exePath, string localAppData, IEnumerable<string> installRoots)
    {
        // Plain string handling on Windows-style paths, so this behaves the same on any OS.
        var parts = WinPath.Split(exePath);
        if (parts.Length < 3 || !parts[^2].Equals("Application", StringComparison.OrdinalIgnoreCase)) return null;
        var vendorDir = string.Join('\\', parts[..^2]);

        foreach (var root in installRoots)
        {
            var prefix = string.Join('\\', WinPath.Split(root)) + "\\";
            if (vendorDir.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && vendorDir.Length > prefix.Length)
            {
                return string.Join('\\', [.. WinPath.Split(localAppData), .. WinPath.Split(vendorDir[prefix.Length..]), "User Data"]);
            }
        }
        return null;
    }
}

/// <summary>Windows path helpers that don't depend on the OS they run on.</summary>
public static class WinPath
{
    public static string[] Split(string path) =>
        path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);

    public static string FileName(string path) => Split(path) is [.., var last] ? last : "";

    /// <summary><c>C:\x</c> or <c>\\server\share\x</c>.</summary>
    public static bool IsFullyQualified(string path) =>
        (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')
        || path.StartsWith(@"\\", StringComparison.Ordinal);
}
