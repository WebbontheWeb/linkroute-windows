using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Linkroute.Core;

namespace Linkroute;

/// <summary>The tray app: owns the catalog, settings and router, and routes every incoming link.</summary>
internal sealed class LinkrouteApp : ApplicationContext
{
    private readonly BrowserCatalog _catalog = new();
    private readonly SettingsStore _store = new(AppPaths.Settings, Log.Error);
    private readonly LinkHandler _handler;
    private readonly TrayController _tray;
    private readonly ForegroundTracker _tracker;
    /// <summary>
    /// Invisible window that owns popup menus and lets us take the foreground, so the picker
    /// gets keyboard focus (arrows, 1–9, Esc).
    /// </summary>
    private readonly Form _host;
    private readonly SynchronizationContext _ui;
    /// <summary>Executables seen activating that are known not to be browsers, so app switches stay cheap.</summary>
    private readonly HashSet<string> _nonBrowsers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<LinkMessage> _incoming = new();
    private RulesForm? _rulesForm;

    public LinkrouteApp()
    {
        _catalog.Refresh();
        Log.Info($"Found {_catalog.Browsers.Count} browsers");

        _host = LinkPicker.CreateHost();
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        var router = new Router(_catalog, _store);
        _handler = new LinkHandler(_catalog, _store, router);
        _tray = new TrayController(_catalog, router, _store, ShowRules, ExitThread);
        _store.Changed += _tray.RefreshIcon;
        _tracker = new ForegroundTracker(OnForegroundChanged);
    }

    /// <summary>Called from any thread with links forwarded by another Linkroute process.</summary>
    public void Receive(LinkMessage message)
    {
        _incoming.Enqueue(message);
        _ui.Post(_ => { while (_incoming.TryDequeue(out var next)) Route(next); }, null);
    }

    /// <summary>After the message loop has ended: a link that came too late for it.</summary>
    public bool TryTakeUnrouted([NotNullWhen(true)] out LinkMessage? message) => _incoming.TryDequeue(out message);

    private void Route(LinkMessage message)
    {
        var urls = LinkHandler.Accept(message);
        if (urls.Count == 0) return;
        if (_catalog.Browsers.Count == 0) _catalog.Refresh();

        if (message.Picker)
        {
            LinkPicker.Show(urls, _catalog, _store.SetRule, _host, target => _handler.OpenPicked(urls, target));
        }
        else
        {
            _handler.Route(urls);
        }
    }

    private void OnForegroundChanged(string exePath)
    {
        if (_nonBrowsers.Contains(exePath)) return;
        var browser = _catalog.ForExecutable(exePath);
        if (browser is null)
        {
            // Maybe a browser installed since launch.
            _catalog.Refresh();
            browser = _catalog.ForExecutable(exePath);
            if (browser is null)
            {
                _nonBrowsers.Add(exePath);
                return;
            }
        }
        if (_store.Current.LastBrowser == browser.Id) return;
        _store.Current.LastBrowser = browser.Id;
        _store.Save();
    }

    private void ShowRules()
    {
        if (_rulesForm is { IsDisposed: false })
        {
            _rulesForm.Activate();
            return;
        }
        _rulesForm = new RulesForm(_store, _catalog);
        _rulesForm.Show();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tracker.Dispose();
            _tray.Dispose();
            _rulesForm?.Dispose();
            _host.Dispose();
        }
        base.Dispose(disposing);
    }
}
