using Linkroute.Core;

namespace Linkroute;

/// <summary>Validates incoming links and opens them where the router says (or just logs it, in a dry run).</summary>
internal sealed class LinkHandler(BrowserCatalog catalog, SettingsStore store, Router router)
{
    public static List<Uri> Accept(LinkMessage message)
    {
        var urls = new List<Uri>();
        foreach (var raw in message.Links)
        {
            if (Links.Accept(raw, File.Exists) is { } url) urls.Add(url);
            // Anything else (javascript:, file: links, "--some-flag") is refused: it could be
            // misread by the browser, or passed to it as a command-line switch.
            else Log.Error("Ignored a link that isn't http(s) or a local file");
        }
        return urls;
    }

    /// <summary>Opens each link by rule or mode.</summary>
    public void Route(IReadOnlyList<Uri> urls)
    {
        foreach (var url in urls)
        {
            if (router.Resolve(url) is not { } decision)
            {
                Log.Error("No browser available to open a link");
                continue;
            }
            var title = catalog.Title(decision.Target);
            if (store.Current.DryRun)
            {
                Log.Info($"[dry run] {(url.IsFile ? "file" : url.Host)} → {title} ({decision.DescribeWithPattern()})");
            }
            else
            {
                Log.Info($"link → {title} ({decision.Describe()})");
                Launcher.Open([url], decision.Target, catalog);
            }
        }
    }

    /// <summary>Opens the links in the destination chosen in the picker.</summary>
    public void OpenPicked(IReadOnlyList<Uri> urls, Target target)
    {
        if (store.Current.DryRun) Log.Info($"[dry run] picked {catalog.Title(target)}");
        else Launcher.Open(urls, target, catalog);
    }
}
