using Linkroute.Core;

namespace Linkroute;

/// <summary>The Shift-click chooser: a menu at the mouse pointer listing every destination.</summary>
/// <remarks>
/// Shift rather than Alt (the macOS ⌥): releasing Alt focuses the menu bar in many Windows apps,
/// and Ctrl-click is how Office follows links.
/// </remarks>
internal static class LinkPicker
{
    public static void Show(IReadOnlyList<Uri> urls, BrowserCatalog catalog, SettingsStore store, Form host,
        Action<Target> open)
    {
        var first = urls[0];
        catalog.Refresh();
        var options = catalog.Options(catalog.RunningIds());
        var menu = new ContextMenuStrip { ShowImageMargin = true };

        var label = urls.Count > 1 ? $"{urls.Count} links (first: {Links.Shorten(first)})" : Links.Shorten(first);
        menu.Items.Add(new ToolStripMenuItem($"Open {label} in…") { Enabled = false });

        for (var i = 0; i < options.Count; i++)
        {
            var option = options[i];
            // "&1" makes 1–9 select the item, like the macOS picker's key equivalents.
            var title = i < 9 ? $"&{i + 1}  {Escape(option.Title)}" : $"     {Escape(option.Title)}";
            var item = new ToolStripMenuItem(title, catalog.Icon(option.Target.Browser));
            item.Click += (_, _) => open(option.Target);
            menu.Items.Add(item);
        }

        if (Links.RuleDomain(first) is { } domain)
        {
            menu.Items.Add(new ToolStripSeparator());
            var remember = new ToolStripMenuItem($"Always Open {Escape(domain)} In");
            foreach (var option in options)
            {
                var item = new ToolStripMenuItem(Escape(option.Title), catalog.Icon(option.Target.Browser));
                item.Click += (_, _) =>
                {
                    store.SetRule(domain, option.Target);
                    open(option.Target);
                };
                remember.DropDownItems.Add(item);
            }
            menu.Items.Add(remember);
        }

        menu.Items.Add(new ToolStripSeparator());
        var copy = new ToolStripMenuItem("Copy Link");
        copy.Click += (_, _) => Clipboard.SetText(string.Join(Environment.NewLine, urls.Select(u => u.AbsoluteUri)));
        menu.Items.Add(copy);

        // Dispose on a later message, so it happens after any item's Click handler has run.
        menu.Closed += (_, _) => host.BeginInvoke(menu.Dispose);

        // Take the foreground (allowed by the forwarding process) so the menu gets keyboard focus.
        NativeMethods.SetForegroundWindow(host.Handle);
        menu.Show(Cursor.Position);
        menu.Focus();
    }

    /// <summary>Menu text treats '&amp;' as a mnemonic marker; profile names can contain one.</summary>
    private static string Escape(string s) => s.Replace("&", "&&");
}
