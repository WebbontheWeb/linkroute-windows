using System.Drawing;
using System.Reflection;
using Linkroute.Core;

namespace Linkroute;

/// <summary>The notification-area icon: shows where links will go and lets you switch it.</summary>
/// <remarks>
/// Windows 11 puts new tray icons in the overflow flyout until the user drags them out or turns them
/// on in Settings → Personalization → Taskbar, so the "state at a glance" icon only works once pinned.
/// </remarks>
internal sealed class TrayController : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu = new();
    private readonly BrowserCatalog _catalog;
    private readonly Router _router;
    private readonly SettingsStore _store;
    private readonly Action _showRules;
    private readonly Action _quit;
    private readonly Icon _appIcon;
    private Icon? _browserIcon;

    public TrayController(BrowserCatalog catalog, Router router, SettingsStore store, Action showRules, Action quit)
    {
        _catalog = catalog;
        _router = router;
        _store = store;
        _showRules = showRules;
        _quit = quit;
        _appIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath) ?? SystemIcons.Application;

        PrepareMenu();
        // WinForms cancels opening by default when it hasn't laid out any items yet.
        _menu.Opening += (_, e) => e.Cancel = false;
        _icon = new NotifyIcon { ContextMenuStrip = _menu, Visible = true };
        // Fill the menu on mouse-down, not in Opening: by then WinForms has already placed the menu
        // above the taskbar using its old size.
        _icon.MouseDown += (_, _) => PrepareMenu();
        // Left-click opens the same menu as right-click, like a macOS menu bar item.
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowMenu();
        };
        RefreshIcon();
    }

    internal ContextMenuStrip Menu => _menu;

    /// <summary>For tests: raises the icon's events for a left click.</summary>
    internal void Click()
    {
        foreach (var name in new[] { "OnMouseDown", "OnMouseUp" })
        {
            typeof(NotifyIcon).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_icon, [new MouseEventArgs(MouseButtons.Left, 1, 0, 0, 0)]);
        }
    }

    /// <summary>What NotifyIcon does on right-click; there's no public way to ask for it.</summary>
    private void ShowMenu() =>
        typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(_icon, null);

    /// <summary>Follow mode: the Linkroute icon. Pinned: the browser's icon, with the profile in the tooltip.</summary>
    public void RefreshIcon()
    {
        var current = _router.ModeTarget();
        _browserIcon?.Dispose();
        _browserIcon = null;
        // Only show a browser icon when that pin is actually in effect (not a fallback).
        if (current is { Reason: RouteReason.Pinned } && _catalog.TrayIcon(current.Target.Browser) is { } icon)
        {
            _browserIcon = icon;
            _icon.Icon = icon;
        }
        else
        {
            _icon.Icon = _appIcon;
        }
        var tip = Headline(current);
        _icon.Text = tip.Length > 127 ? tip[..127] : tip;  // NotifyIcon's limit
    }

    private string Headline(RouteDecision? current)
    {
        if (current is null) return "No browsers found";
        var name = _catalog.Title(current.Target);
        return current.Reason switch
        {
            RouteReason.Following => $"Following last-used: {name}",
            RouteReason.Pinned => $"Pinned: {name}",
            _ => $"Opening in: {name}",
        };
    }

    /// <summary>Brings the menu up to date just before it's shown.</summary>
    private void PrepareMenu()
    {
        if (_menu.Visible) return;
        _catalog.Refresh();
        Rebuild();
    }

    private void Rebuild()
    {
        // A copy, because disposing an item removes it from the menu.
        foreach (var old in _menu.Items.Cast<ToolStripItem>().ToArray()) old.Dispose();
        _menu.Items.Clear();
        var items = _menu.Items;
        var current = _router.ModeTarget();
        items.Add(Disabled(MenuText.Escape(Headline(current))));
        items.Add(new ToolStripSeparator());

        items.Add(Action("Follow Last-Used Browser", () => _router.Follow(),
            check: _store.Current.Mode == RouteMode.Follow));

        var pinned = _store.Current.Mode == RouteMode.Pinned ? _store.Current.Pinned : null;
        var running = _catalog.RunningIds();
        var order = _catalog.DisplayOrder(running);
        var open = order.Where(b => running.Contains(b.Id)).ToList();
        var closed = order.Where(b => !running.Contains(b.Id)).ToList();

        if (open.Count > 0)
        {
            items.Add(new ToolStripSeparator());
            items.Add(Header("Pin to Open Browser"));
            foreach (var browser in open)
            {
                // Browser row, then its profiles indented underneath.
                items.Add(PinItem(new Target(browser.Id), browser.Name, icon: true, pinned));
                foreach (var profile in browser.Profiles)
                {
                    var item = PinItem(new Target(browser.Id, profile.Id), profile.Name, icon: false, pinned);
                    item.Padding = item.Padding with { Left = item.Padding.Left + 16 };
                    items.Add(item);
                }
            }
        }

        if (closed.Count > 0)
        {
            items.Add(new ToolStripSeparator());
            items.Add(Header("Not Running"));
            foreach (var browser in closed)
            {
                var basic = PinItem(new Target(browser.Id), browser.Name, icon: true, pinned);
                if (browser.Profiles.Count == 0)
                {
                    items.Add(basic);
                    continue;
                }
                // Profiles of closed browsers live in a submenu to keep the menu short.
                var parent = new ToolStripMenuItem(MenuText.Escape(browser.Name), basic.Image)
                {
                    Checked = pinned?.Browser == browser.Id,
                };
                basic.Text = "Last-Used Profile";
                basic.Image = null;
                parent.DropDownItems.Add(basic);
                parent.DropDownItems.Add(new ToolStripSeparator());
                foreach (var profile in browser.Profiles)
                {
                    parent.DropDownItems.Add(PinItem(new Target(browser.Id, profile.Id), profile.Name, icon: false, pinned));
                }
                items.Add(parent);
            }
        }

        items.Add(new ToolStripSeparator());
        var ruleCount = _store.Current.Rules.Count(r => r.Enabled && RuleMatcher.IsValid(r.Pattern));
        items.Add(Action(ruleCount > 0 ? $"Domain Rules ({ruleCount})…" : "Domain Rules…", _showRules));
        items.Add(Disabled("Hold Shift while clicking a link to choose"));

        items.Add(new ToolStripSeparator());
        if (!Registration.IsDefault)
        {
            items.Add(Action("Make Linkroute the Default Browser…", Registration.OpenDefaultAppsSettings));
        }
        items.Add(Action("Open at Login", () => Registration.StartAtLogin = !Registration.StartAtLogin,
            check: Registration.StartAtLogin));
        items.Add(Action("Open Log", () => OpenFile(Log.FilePath)));
        items.Add(Action("Quit Linkroute", _quit));
    }

    private ToolStripMenuItem PinItem(Target target, string title, bool icon, Target? pinned) =>
        Action(MenuText.Escape(title), () => _router.Pin(target), check: pinned == target, image: icon ? _catalog.Icon(target.Browser) : null);

    private static ToolStripMenuItem Action(string title, Action handler, bool check = false, Image? image = null)
    {
        var item = new ToolStripMenuItem(title, image) { Checked = check };
        item.Click += (_, _) => handler();
        return item;
    }

    private static ToolStripMenuItem Disabled(string title) => new(title) { Enabled = false };

    private static ToolStripLabel Header(string title) =>
        new(title) { Font = new Font(SystemFonts.MenuFont ?? SystemFonts.DefaultFont, FontStyle.Bold), ForeColor = SystemColors.GrayText };

    private static void OpenFile(string path)
    {
        if (!File.Exists(path)) return;
        // notepad.exe, not the file association: a .log file could be associated with anything.
        using var _ = System.Diagnostics.Process.Start("notepad.exe", [path]);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _browserIcon?.Dispose();
    }
}
