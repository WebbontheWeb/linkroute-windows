using Linkroute.Core;

namespace Linkroute;

/// <summary>The tray app: owns the catalog, settings and router, and routes every incoming link.</summary>
internal sealed class LinkrouteApp : ApplicationContext
{
    private readonly BrowserCatalog _catalog = new();
    private readonly SettingsStore _store = new();
    private readonly Router _router;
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
    private RulesForm? _rulesForm;

    public LinkrouteApp()
    {
        _catalog.Refresh();
        Log.Info($"Found {_catalog.Browsers.Count} browsers");

        _host = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, Opacity = 0, Size = new(1, 1) };
        _ = _host.Handle;  // create the window without showing it
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        _router = new Router(_catalog, _store);
        _tray = new TrayController(_catalog, _router, _store, ShowRules, ExitThread);
        _store.Changed += _tray.RefreshIcon;
        _tracker = new ForegroundTracker(OnForegroundChanged);
    }

    /// <summary>Called from any thread with links forwarded by another Linkroute process.</summary>
    public void Receive(LinkMessage message) => _ui.Post(_ => Route(message), null);

    private bool DryRun => _store.Current.DryRun;

    private void Route(LinkMessage message)
    {
        var urls = new List<Uri>();
        foreach (var raw in message.Links)
        {
            if (Links.Accept(raw, File.Exists) is { } url) urls.Add(url);
            // Anything else (javascript:, file: links, "--some-flag") is refused: it could be
            // misread by the browser, or passed to it as a command-line switch.
            else Log.Error("Ignored a link that isn't http(s) or a local file");
        }
        if (urls.Count == 0) return;
        if (_catalog.Browsers.Count == 0) _catalog.Refresh();

        if (message.Picker)
        {
            LinkPicker.Show(urls, _catalog, _store, _host, target =>
            {
                if (DryRun) Log.Info($"[dry run] picked {_catalog.Title(target)}");
                else Launcher.Open(urls, target, _catalog);
            });
            return;
        }

        foreach (var url in urls)
        {
            if (_router.Resolve(url) is not { } decision)
            {
                Log.Error("No browser available to open a link");
                continue;
            }
            var dest = $"{_catalog.Title(decision.Target)} ({decision})";
            if (DryRun)
            {
                Log.Info($"[dry run] {(url.IsFile ? "file" : url.Host)} → {dest}");
            }
            else
            {
                Log.Info($"link → {dest}");
                Launcher.Open([url], decision.Target, _catalog);
            }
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
