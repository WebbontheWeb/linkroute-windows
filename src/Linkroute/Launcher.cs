using System.ComponentModel;
using System.Diagnostics;
using Linkroute.Core;

namespace Linkroute;

/// <summary>Hands links to a specific browser (and profile).</summary>
internal static class Launcher
{
    public static void Open(IReadOnlyList<Uri> urls, Target target, BrowserCatalog catalog)
    {
        if (catalog.Get(target.Browser) is not { } browser)
        {
            // Never fall back to shell-executing the URL: Linkroute is the default browser,
            // so that would loop straight back here.
            Log.Error($"Target {target.Browser} not installed; dropping {urls.Count} link(s)");
            return;
        }

        // Every link is passed as its percent-encoded absolute form, which can't contain spaces or
        // quotes and can't start with '-', so it can never become a separate argument or a switch.
        var links = urls.Select(Links.ToArgument).ToList();
        if (links.Count == 0) return;

        // Drop a profile that no longer exists rather than let the browser create an empty one.
        var profile = target.Profile is { } p && browser.HasProfile(p) ? p : null;

        var start = new ProcessStartInfo { FileName = browser.ExePath, UseShellExecute = false };
        switch (browser.Kind, profile)
        {
            case (BrowserKind.Chromium, not null):
                // A second launch with --profile-directory hands the URL to the running browser,
                // which opens it in that profile, then the new process exits.
                start.ArgumentList.Add($"--profile-directory={profile}");
                foreach (var link in links) start.ArgumentList.Add(link);
                break;

            case (BrowserKind.Firefox, not null):
                start.ArgumentList.Add("-P");
                start.ArgumentList.Add(profile);
                foreach (var link in links) start.ArgumentList.Add(link);
                break;

            default:
                // No profile: use the browser's own registered command when there's a single link,
                // so it's launched exactly the way Windows would launch it.
                if (links.Count == 1 && browser.OpenCommand is { } template
                    && CommandLine.Expand(template, links[0]) is { } expanded
                    && string.Equals(Path.GetFullPath(expanded.Executable), browser.ExePath, StringComparison.OrdinalIgnoreCase))
                {
                    start.Arguments = expanded.Arguments;
                }
                else
                {
                    foreach (var link in links) start.ArgumentList.Add(link);
                }
                break;
        }

        // We were allowed to take the foreground (the click came from the user), so pass that on
        // to the browser, or its window opens behind the app the link was clicked in.
        NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);

        try
        {
            using var _ = Process.Start(start);
        }
        catch (Win32Exception e)
        {
            Log.Error($"Launching {browser.Name} failed: {e.Message}");
        }
    }
}
