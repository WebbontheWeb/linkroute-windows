namespace Linkroute;

internal static class MenuText
{
    /// <summary>Menu text treats '&amp;' as a mnemonic marker; browser names, profile names and links can contain one.</summary>
    public static string Escape(string s) => s.Replace("&", "&&");
}
