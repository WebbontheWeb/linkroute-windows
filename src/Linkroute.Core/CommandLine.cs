using System.Text.RegularExpressions;

namespace Linkroute.Core;

/// <summary>What Linkroute was started to do.</summary>
public enum CommandKind
{
    /// <summary>No arguments: start (or stay) in the tray.</summary>
    Run,
    /// <summary>Started by Windows for a clicked link or an opened .html file.</summary>
    Open,
    /// <summary>Write the registry entries that offer Linkroute as a default browser.</summary>
    Register,
    /// <summary>Remove those registry entries.</summary>
    Unregister,
}

public sealed record Command(CommandKind Kind, string? Argument = null);

public static partial class CommandLine
{
    /// <summary>The switch Linkroute registers in front of <c>%1</c>.</summary>
    public const string OpenSwitch = "--open";

    /// <summary>
    /// Parses the raw process command line, exactly as Windows passed it (GetCommandLineW).
    /// </summary>
    /// <remarks>
    /// Not <see cref="Environment.CommandLine"/>: .NET rebuilds that from the split arguments, which
    /// collapses repeated spaces and drops quotes.
    /// <para/>
    /// Linkroute registers <c>"Linkroute.exe" --open %1</c>. Like Chrome's <c>--single-argument</c>,
    /// everything after <c>--open </c> is taken verbatim as one link, so a crafted URL containing quotes
    /// or spaces can't smuggle in extra switches.
    /// </remarks>
    public static Command Parse(string raw)
    {
        var rest = SkipExecutable(raw).TrimStart();

        if (rest.StartsWith(OpenSwitch + " ", StringComparison.Ordinal))
        {
            var arg = rest[(OpenSwitch.Length + 1)..].Trim();
            // A quoted %1 (or a path with spaces someone quoted by hand) arrives wrapped in quotes.
            if (arg.Length >= 2 && arg[0] == '"' && arg[^1] == '"') arg = arg[1..^1];
            return arg.Length > 0 ? new Command(CommandKind.Open, arg) : new Command(CommandKind.Run);
        }

        return rest.Trim() switch
        {
            "--register" => new Command(CommandKind.Register),
            "--unregister" => new Command(CommandKind.Unregister),
            _ => new Command(CommandKind.Run),
        };
    }

    /// <summary>
    /// The executable path at the start of a registry command, e.g.
    /// <c>"C:\Program Files\Google\Chrome\Application\chrome.exe" --single-argument %1</c>.
    /// </summary>
    public static string? ExecutableOf(string command)
    {
        var c = command.Trim();
        if (c.Length == 0) return null;
        if (c[0] == '"')
        {
            var end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end] : null;
        }
        // Unquoted: up to ".exe" if present (the path may contain spaces), else the first space.
        var exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe >= 0) return c[..(exe + 4)];
        var space = c.IndexOf(' ');
        return space >= 0 ? c[..space] : c;
    }

    /// <summary>
    /// Fills a browser's registered open command with a link, returning the executable and the raw
    /// argument string. <paramref name="link"/> must already be a safe argument
    /// (see <see cref="Links.IsSafeArgument"/>), so substituting it can't change how the rest parses.
    /// </summary>
    public static (string Executable, string Arguments)? Expand(string template, string link)
    {
        if (!Links.IsSafeArgument(link)) return null;
        if (ExecutableOf(template) is not { } exe) return null;

        var c = template.Trim();
        var args = c[0] == '"' ? c[(exe.Length + 2)..] : c[exe.Length..];
        // One pass, so a link that itself contains "%1" or "%L" isn't expanded again.
        args = Placeholder().IsMatch(args) ? Placeholder().Replace(args, _ => link) : args + " " + link;
        return (exe, args.Trim());
    }

    [GeneratedRegex("%[1Ll]")]
    private static partial Regex Placeholder();

    private static string SkipExecutable(string raw)
    {
        var s = raw.TrimStart();
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            return end >= 0 ? s[(end + 1)..] : "";
        }
        var space = s.IndexOf(' ');
        return space >= 0 ? s[space..] : "";
    }
}
