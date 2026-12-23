using Linkroute.Core;

namespace Linkroute;

/// <summary>
/// Opens a link from this short-lived process when the tray app can't take it, so a click is never lost.
/// </summary>
/// <remarks>
/// The usual reason is elevation: a link clicked in an app running as administrator starts an elevated
/// Linkroute, and Windows (rightly) keeps that apart from the tray app. Settings are only read here, never
/// saved, because the tray app holds its own copy and would overwrite them.
/// </remarks>
internal static class DirectOpen
{
    public static void Run(LinkMessage message)
    {
        var urls = LinkHandler.Accept(message);
        if (urls.Count == 0) return;

        var catalog = new BrowserCatalog();
        catalog.Refresh();
        var store = new SettingsStore(AppPaths.Settings, Log.Error);
        var handler = new LinkHandler(catalog, store, new Router(catalog, store));

        if (!message.Picker || catalog.Browsers.Count == 0)
        {
            handler.Route(urls);
            return;
        }

        ApplicationConfiguration.Initialize();
        using var host = LinkPicker.CreateHost();
        LinkPicker.Show(urls, catalog, setRule: null, host, target => handler.OpenPicked(urls, target),
            closed: Application.ExitThread);
        Application.Run();
    }
}
