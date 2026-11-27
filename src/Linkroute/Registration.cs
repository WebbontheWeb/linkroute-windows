using System.Diagnostics;
using Linkroute.Core;
using Microsoft.Win32;

namespace Linkroute;

/// <summary>
/// The per-user registry entries that make Windows offer Linkroute as a browser, plus Open at Login.
/// </summary>
/// <remarks>
/// Windows doesn't let an app make itself the default browser (the UserChoice hash and, since 2024,
/// the UCPD driver block it). Registering only adds Linkroute to the list; the user picks it in
/// Settings → Apps → Default apps, which <see cref="OpenDefaultAppsSettings"/> opens on our page.
/// Everything lives under HKCU, so no admin rights are needed.
/// </remarks>
internal static class Registration
{
    public const string ClientName = "Linkroute";
    private const string UrlProgId = "LinkrouteURL";
    private const string HtmlProgId = "LinkrouteHTML";
    private const string ClientKey = @"Software\Clients\StartMenuInternet\" + ClientName;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static string Exe => Environment.ProcessPath ?? Application.ExecutablePath;

    public static void Register()
    {
        var exe = Exe;
        var icon = $"\"{exe}\",0";
        // Everything after --open is taken verbatim as one link (see CommandLine.Parse).
        var open = $"\"{exe}\" {CommandLine.OpenSwitch} %1";

        foreach (var (progId, description) in new[] { (UrlProgId, "Linkroute URL"), (HtmlProgId, "Linkroute HTML Document") })
        {
            using var cls = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + progId);
            cls.SetValue("", description);
            if (progId == UrlProgId) cls.SetValue("URL Protocol", "");
            using (var di = cls.CreateSubKey("DefaultIcon")) di.SetValue("", icon);
            using (var app = cls.CreateSubKey("Application"))
            {
                app.SetValue("ApplicationName", ClientName);
                app.SetValue("ApplicationIcon", icon);
            }
            using var cmd = cls.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", open);
        }

        using (var client = Registry.CurrentUser.CreateSubKey(ClientKey))
        {
            client.SetValue("", ClientName);
            using (var di = client.CreateSubKey("DefaultIcon")) di.SetValue("", icon);
            // Launching "the browser" from Start just starts Linkroute in the tray.
            using (var cmd = client.CreateSubKey(@"shell\open\command")) cmd.SetValue("", $"\"{exe}\"");

            using var caps = client.CreateSubKey("Capabilities");
            caps.SetValue("ApplicationName", ClientName);
            caps.SetValue("ApplicationDescription", "Opens each link in the right browser and profile.");
            caps.SetValue("ApplicationIcon", icon);
            using (var sm = caps.CreateSubKey("StartMenu")) sm.SetValue("StartMenuInternet", ClientName);
            using (var urls = caps.CreateSubKey("URLAssociations"))
            {
                urls.SetValue("http", UrlProgId);
                urls.SetValue("https", UrlProgId);
            }
            using var files = caps.CreateSubKey("FileAssociations");
            files.SetValue(".htm", HtmlProgId);
            files.SetValue(".html", HtmlProgId);
        }

        using (var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
        {
            registered.SetValue(ClientName, ClientKey + @"\Capabilities");
        }

        NotifyAssociationsChanged();
        Log.Info($"Registered {exe}");
    }

    public static void Unregister()
    {
        Registry.CurrentUser.DeleteSubKeyTree(ClientKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + UrlProgId, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + HtmlProgId, throwOnMissingSubKey: false);
        using (var registered = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true))
        {
            registered?.DeleteValue(ClientName, throwOnMissingValue: false);
        }
        StartAtLogin = false;
        NotifyAssociationsChanged();
        Log.Info("Unregistered");
    }

    /// <summary>True when the user's https choice is Linkroute. Reading UserChoice is allowed; writing isn't.</summary>
    public static bool IsDefault
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            return string.Equals(key?.GetValue("ProgId") as string, UrlProgId, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Opens Settings → Default apps on Linkroute's page, after making sure it's registered.</summary>
    public static void OpenDefaultAppsSettings()
    {
        Register();
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(
                $"ms-settings:defaultapps?registeredAppUser={ClientName}") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Log.Error($"Couldn't open Default apps settings: {e.Message}");
        }
    }

    public static bool StartAtLogin
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ClientName) is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(ClientName, $"\"{Exe}\"");
            else key.DeleteValue(ClientName, throwOnMissingValue: false);
        }
    }

    private static void NotifyAssociationsChanged() =>
        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
}
