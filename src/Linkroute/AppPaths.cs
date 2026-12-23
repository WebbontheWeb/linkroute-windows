namespace Linkroute;

internal static class AppPaths
{
    public static string Settings { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Linkroute", "settings.json");
}
