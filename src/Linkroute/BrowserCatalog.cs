using System.Diagnostics;
using System.Drawing;
using Linkroute.Core;
using Microsoft.Win32;

namespace Linkroute;

internal sealed record BrowserProfile(string Id, string Name);

internal sealed class Browser
{
    /// <summary>Key name under SOFTWARE\Clients\StartMenuInternet, e.g. "Google Chrome". Stable per install.</summary>
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required string ExePath { get; init; }
    /// <summary>
    /// The browser's own registered command for https links (e.g. <c>"…\msedge.exe" --single-argument %1</c>),
    /// used when no profile is involved so the browser gets links exactly the way it expects them.
    /// </summary>
    public string? OpenCommand { get; init; }
    public required BrowserKind Kind { get; init; }
    /// <summary>Every profile found on disk (may be empty if the profile list couldn't be read).</summary>
    public required IReadOnlyList<BrowserProfile> AllProfiles { get; init; }

    /// <summary>What menus offer: empty when there are 0–1 profiles (nothing to choose between).</summary>
    public IReadOnlyList<BrowserProfile> Profiles => AllProfiles.Count > 1 ? AllProfiles : [];

    public string? ProfileName(string id) => AllProfiles.FirstOrDefault(p => p.Id == id)?.Name;

    /// <summary>False only when we could read the profile list and <paramref name="id"/> isn't in it.</summary>
    public bool HasProfile(string id) => AllProfiles.Count == 0 || AllProfiles.Any(p => p.Id == id);
}

/// <summary>One choosable destination, as shown in menus and the rules editor.</summary>
internal sealed record TargetOption(Target Target, string Title, Browser Browser);

/// <summary>Discovers installed browsers and their profiles.</summary>
/// <remarks>
/// Windows keeps an official list of browsers at SOFTWARE\Clients\StartMenuInternet (per-user and
/// per-machine) — it's what the Default apps page reads — so unlike macOS there's no heuristic filtering.
/// </remarks>
internal sealed class BrowserCatalog : IInstalledBrowsers
{
    private const string ClientsKey = @"SOFTWARE\Clients\StartMenuInternet";

    private static readonly string LocalAppData =
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static readonly string[] InstallRoots =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        LocalAppData,
    ];

    private static readonly string FirefoxDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Mozilla", "Firefox");

    private readonly Dictionary<string, Bitmap?> _icons = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<Browser> Browsers { get; private set; } = [];

    public void Refresh()
    {
        var found = new Dictionary<string, Browser>(StringComparer.OrdinalIgnoreCase);
        // Per-user registrations win over per-machine ones with the same name, as they do for Windows.
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var clients = root.OpenSubKey(ClientsKey);
                if (clients is null) continue;
                foreach (var id in clients.GetSubKeyNames())
                {
                    if (found.ContainsKey(id) || id.Equals(Registration.ClientName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    using var key = clients.OpenSubKey(id);
                    if (key is not null && Read(id, key) is { } browser) found[id] = browser;
                }
            }
        }
        // Two installs of the same browser share a name; tell them apart by ID.
        foreach (var same in found.Values.GroupBy(b => b.Name).Where(g => g.Count() > 1).ToList())
        {
            foreach (var browser in same) browser.Name = $"{browser.Name} ({browser.Id})";
        }
        Browsers = found.Values.OrderBy(b => b.Name, Comparer<string>.Create(ChromiumLocalState.NaturalCompare)).ToList();
    }

    private static Browser? Read(string id, RegistryKey key)
    {
        var command = key.OpenSubKey(@"shell\open\command")?.GetValue("") as string;
        if (command is null || CommandLine.ExecutableOf(command) is not { } exe || !File.Exists(exe)) return null;

        var name = key.GetValue("") as string;
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('@')) name = Path.GetFileNameWithoutExtension(exe);

        var progId = key.OpenSubKey(@"Capabilities\URLAssociations")?.GetValue("https") as string;
        var kind = BrowserKinds.Of(exe);
        return new Browser
        {
            Id = id,
            Name = name,
            ExePath = Path.GetFullPath(exe),
            OpenCommand = progId is null ? null : ReadClassCommand(progId),
            Kind = kind,
            AllProfiles = LoadProfiles(kind, exe),
        };
    }

    /// <summary>HKCR\&lt;progId&gt;\shell\open\command, as merged from HKCU and HKLM.</summary>
    private static string? ReadClassCommand(string progId)
    {
        using var key = Registry.ClassesRoot.OpenSubKey(progId + @"\shell\open\command");
        return key?.GetValue("") as string;
    }

    private static IReadOnlyList<BrowserProfile> LoadProfiles(BrowserKind kind, string exe)
    {
        try
        {
            switch (kind)
            {
                case BrowserKind.Chromium:
                {
                    var dir = BrowserKinds.ChromiumUserDataDir(exe, LocalAppData, InstallRoots);
                    var file = dir is null ? null : Path.Combine(dir, "Local State");
                    if (file is null || !File.Exists(file)) return [];
                    var state = new ChromiumLocalState(File.ReadAllText(file));
                    var counts = state.Profiles.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Count());
                    // Two profiles can share a display name; tell them apart by folder.
                    return state.Profiles
                        .Select(p => new BrowserProfile(p.Id, counts[p.Name] > 1 ? $"{p.Name} ({p.Id})" : p.Name))
                        .ToList();
                }
                case BrowserKind.Firefox:
                {
                    var file = Path.Combine(FirefoxDataDir, "profiles.ini");
                    if (!File.Exists(file)) return [];
                    return FirefoxProfiles.NamesFromIni(File.ReadAllText(file))
                        .Select(n => new BrowserProfile(n, n)).ToList();
                }
                default:
                    return [];
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Log.Error($"Couldn't read profiles for {exe}: {e.Message}");
            return [];
        }
    }

    // Lookups

    public Browser? Get(string id) =>
        Browsers.FirstOrDefault(b => b.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public bool IsInstalled(string browser) => Get(browser) is not null;

    public bool HasProfile(string browser, string profile) => Get(browser)?.HasProfile(profile) ?? false;

    /// <summary>A running browser, else Edge (always present on Windows), else anything.</summary>
    public string? Fallback()
    {
        var running = RunningIds();
        var order = DisplayOrder(running);
        var pick = order.FirstOrDefault(b => running.Contains(b.Id))
            ?? Get("Microsoft Edge")
            ?? order.FirstOrDefault();
        return pick?.Id;
    }

    public Browser? ForExecutable(string exePath) =>
        Browsers.FirstOrDefault(b => b.ExePath.Equals(exePath, StringComparison.OrdinalIgnoreCase));

    /// <summary>IDs of browsers with a running process whose image path matches the install.</summary>
    public HashSet<string> RunningIds()
    {
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var browser in Browsers)
        {
            var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(browser.ExePath));
            try
            {
                // chrome.exe could be Chrome, Chrome Beta, or Chromium: compare full paths.
                if (processes.Any(p => string.Equals(NativeMethods.ProcessImagePath((uint)p.Id), browser.ExePath,
                        StringComparison.OrdinalIgnoreCase)))
                {
                    running.Add(browser.Id);
                }
            }
            finally
            {
                foreach (var p in processes) p.Dispose();
            }
        }
        return running;
    }

    /// <summary>Running browsers first, each group alphabetical.</summary>
    public IReadOnlyList<Browser> DisplayOrder(HashSet<string> running) =>
        [.. Browsers.Where(b => running.Contains(b.Id)), .. Browsers.Where(b => !running.Contains(b.Id))];

    /// <summary>Every choosable target, flattened: each browser, then each of its profiles.</summary>
    public IReadOnlyList<TargetOption> Options(HashSet<string> running) =>
        DisplayOrder(running).SelectMany(b =>
            new[] { new TargetOption(new Target(b.Id), b.Name, b) }
                .Concat(b.Profiles.Select(p => new TargetOption(new Target(b.Id, p.Id), $"{b.Name} — {p.Name}", b))))
        .ToList();

    public string Title(Target target)
    {
        if (Get(target.Browser) is not { } b) return $"{target.Browser} (not installed)";
        return target.Profile is { } pid ? $"{b.Name} — {b.ProfileName(pid) ?? pid}" : b.Name;
    }

    /// <summary>The browser's 16×16 icon for menus.</summary>
    public Bitmap? Icon(string id)
    {
        if (_icons.TryGetValue(id, out var cached)) return cached;
        Bitmap? bitmap = null;
        if (Get(id) is { } b)
        {
            try
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(b.ExePath);
                if (icon is not null)
                {
                    using var small = new Icon(icon, 16, 16);
                    bitmap = small.ToBitmap();
                }
            }
            catch (Exception e) when (e is IOException or ArgumentException)
            {
            }
        }
        _icons[id] = bitmap;
        return bitmap;
    }

    /// <summary>The browser's icon at tray size, for the pinned state.</summary>
    public Icon? TrayIcon(string id)
    {
        if (Get(id) is not { } b) return null;
        try
        {
            return System.Drawing.Icon.ExtractAssociatedIcon(b.ExePath);
        }
        catch (Exception e) when (e is IOException or ArgumentException)
        {
            return null;
        }
    }
}
