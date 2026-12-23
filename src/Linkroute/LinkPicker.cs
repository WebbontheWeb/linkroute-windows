using Linkroute.Core;

namespace Linkroute;

/// <summary>The Shift-click chooser: a menu at the mouse pointer listing every destination.</summary>
/// <remarks>
/// Shift rather than Alt (the macOS ⌥): releasing Alt focuses the menu bar in many Windows apps,
/// and Ctrl-click is how Office follows links.
/// </remarks>
internal static class LinkPicker
{
    /// <summary>The invisible window <see cref="Show"/> needs: it takes the foreground on the menu's behalf.</summary>
    public static Form CreateHost()
    {
        var host = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, Opacity = 0, Size = new(1, 1) };
        _ = host.Handle;  // create the window without showing it
        return host;
    }

    /// <param name="setRule">Saves an "Always Open" rule; null leaves that submenu out.</param>
    /// <param name="closed">Called once the menu is gone and any chosen item has been handled.</param>
    public static void Show(IReadOnlyList<Uri> urls, BrowserCatalog catalog, Action<string, Target>? setRule, Form host,
        Action<Target> open, Action? closed = null)
    {
        var first = urls[0];
        catalog.Refresh();
        var options = catalog.Options(catalog.RunningIds());
        var menu = new ContextMenuStrip { ShowImageMargin = true };

        var label = urls.Count > 1 ? $"{urls.Count} links (first: {Links.Shorten(first)})" : Links.Shorten(first);
        menu.Items.Add(new ToolStripMenuItem($"Open {MenuText.Escape(label)} in…") { Enabled = false });

        for (var i = 0; i < options.Count; i++)
        {
            var option = options[i];
            // "&1" makes 1–9 select the item, like the macOS picker's key equivalents.
            var title = i < 9 ? $"&{i + 1}  {MenuText.Escape(option.Title)}" : $"     {MenuText.Escape(option.Title)}";
            var item = new ToolStripMenuItem(title, catalog.Icon(option.Target.Browser));
            item.Click += (_, _) => open(option.Target);
            menu.Items.Add(item);
        }

        if (setRule is not null && Links.RuleDomain(first) is { } domain)
        {
            menu.Items.Add(new ToolStripSeparator());
            var remember = new ToolStripMenuItem($"Always Open {MenuText.Escape(domain)} In");
            foreach (var option in options)
            {
                var item = new ToolStripMenuItem(MenuText.Escape(option.Title), catalog.Icon(option.Target.Browser));
                item.Click += (_, _) =>
                {
                    setRule(domain, option.Target);
                    open(option.Target);
                };
                remember.DropDownItems.Add(item);
            }
            menu.Items.Add(remember);
        }

        menu.Items.Add(new ToolStripSeparator());
        var copy = new ToolStripMenuItem("Copy Link");
        copy.Click += (_, _) => Clipboard.SetText(string.Join(Environment.NewLine, urls.Select(Links.ToArgument)));
        menu.Items.Add(copy);

        // Dispose on a later message, so it happens after any item's Click handler has run.
        menu.Closed += (_, _) => host.BeginInvoke(() =>
        {
            menu.Dispose();
            closed?.Invoke();
        });

        // Take the foreground (allowed by the forwarding process) so the menu gets keyboard focus.
        NativeMethods.SetForegroundWindow(host.Handle);
        menu.Show(Cursor.Position);
        menu.Focus();
    }
}
