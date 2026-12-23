using Linkroute.Core;

namespace Linkroute.Core.Tests;

public class CommandLineTests
{
    private const string Exe = @"""C:\Users\me\AppData\Local\Programs\Linkroute\Linkroute.exe""";

    [Fact]
    public void NoArgumentsRunsTheTrayApp()
    {
        Assert.Equal(CommandKind.Run, CommandLine.Parse(Exe).Kind);
        Assert.Equal(CommandKind.Run, CommandLine.Parse(Exe + "  ").Kind);
        Assert.Equal(CommandKind.Run, CommandLine.Parse(Exe + " --open ").Kind);
    }

    [Fact]
    public void RegisterAndUnregister()
    {
        Assert.Equal(CommandKind.Register, CommandLine.Parse(Exe + " --register").Kind);
        Assert.Equal(CommandKind.Unregister, CommandLine.Parse(@"C:\x\Linkroute.exe --unregister").Kind);
    }

    [Fact]
    public void EverythingAfterOpenIsOneLink()
    {
        var c = CommandLine.Parse(Exe + " --open https://example.com/a?b=1");
        Assert.Equal(new Command(CommandKind.Open, "https://example.com/a?b=1"), c);

        // A crafted link can't add switches: the whole remainder is one (rejected later) argument.
        var evil = CommandLine.Parse(Exe + @" --open https://x.com/"" --register --some-flag");
        Assert.Equal(CommandKind.Open, evil.Kind);
        Assert.Equal(@"https://x.com/"" --register --some-flag", evil.Argument);
    }

    [Fact]
    public void OpenStripsSurroundingQuotesAndKeepsSpacesInPaths()
    {
        var c = CommandLine.Parse(Exe + @" --open ""C:\My Pages\index.html""");
        Assert.Equal(@"C:\My Pages\index.html", c.Argument);
        Assert.Equal(@"C:\My Pages\index.html", CommandLine.Parse(Exe + @" --open C:\My Pages\index.html").Argument);
        Assert.Equal(@"C:\My  Pages\index.html", CommandLine.Parse(Exe + @" --open C:\My  Pages\index.html").Argument);
    }

    [Theory]
    [InlineData(@"""C:\Program Files\Google\Chrome\Application\chrome.exe"" --single-argument %1",
        @"C:\Program Files\Google\Chrome\Application\chrome.exe")]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe -osint -url ""%1""",
        @"C:\Program Files\Mozilla Firefox\firefox.exe")]
    [InlineData(@"C:\Tools\browser %1", @"C:\Tools\browser")]
    public void ExecutableOfRegistryCommand(string command, string exe) =>
        Assert.Equal(exe, CommandLine.ExecutableOf(command));

    [Fact]
    public void ExpandSubstitutesTheLink()
    {
        var chrome = CommandLine.Expand(
            @"""C:\Program Files\Google\Chrome\Application\chrome.exe"" --single-argument %1", "https://a.com/");
        Assert.Equal((@"C:\Program Files\Google\Chrome\Application\chrome.exe", "--single-argument https://a.com/"), chrome);

        var firefox = CommandLine.Expand(@"""C:\Program Files\Mozilla Firefox\firefox.exe"" -osint -url ""%1""", "https://a.com/");
        Assert.Equal("-osint -url \"https://a.com/\"", firefox?.Arguments);

        var noPlaceholder = CommandLine.Expand(@"""C:\b\b.exe""", "https://a.com/");
        Assert.Equal("https://a.com/", noPlaceholder?.Arguments);
    }

    [Fact]
    public void ExpandDoesNotExpandPlaceholdersInsideTheLink()
    {
        Assert.Equal("--a https://a.com/?x=%1%L https://a.com/?x=%1%L",
            CommandLine.Expand(@"""C:\b\b.exe"" --a %1 %L", "https://a.com/?x=%1%L")?.Arguments);
        Assert.Equal("--a https://a.com/%1", CommandLine.Expand(@"""C:\b\b.exe"" --a", "https://a.com/%1")?.Arguments);
    }

    [Fact]
    public void ExpandRefusesUnsafeLinks()
    {
        Assert.Null(CommandLine.Expand(@"""C:\b\b.exe"" %1", "https://a.com/\" --evil"));
        Assert.Null(CommandLine.Expand(@"""C:\b\b.exe"" %1", "--evil"));
    }
}

public class LinksTests
{
    private static Uri? Accept(string s, bool exists = true) => Links.Accept(s, _ => exists);

    [Fact]
    public void AcceptsWebLinks()
    {
        Assert.Equal("https://example.com/a", Accept("https://example.com/a")?.AbsoluteUri);
        Assert.Equal("http://example.com/", Accept("  http://Example.com  ")?.AbsoluteUri);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("--some-flag")]
    [InlineData("ftp://example.com")]
    [InlineData("example.com")]
    [InlineData("")]
    [InlineData("https://\u00a0example.com/")]
    [InlineData(@"https://x.com\@evil.com/")]
    [InlineData(@"\\?\C:\x.html")]
    [InlineData(@"\\")]
    public void RefusesEverythingElse(string raw) => Assert.Null(Accept(raw));

    [Fact]
    public void AcceptsExistingLocalFilesOnly()
    {
        Assert.Equal("file:///C:/My%20Pages/index.html", Accept(@"C:\My Pages\index.html")?.AbsoluteUri);
        Assert.Null(Accept(@"C:\My Pages\missing.html", exists: false));
    }

    [Fact]
    public void ArgumentsAreNeverSwitchesOrSplittable()
    {
        Assert.True(Links.IsSafeArgument("https://example.com/a%20b"));
        Assert.False(Links.IsSafeArgument("https://example.com/a b"));
        Assert.False(Links.IsSafeArgument("https://x.com/\"--evil"));
        Assert.False(Links.IsSafeArgument("-P"));
        Assert.False(Links.IsSafeArgument("/S"));
        Assert.False(Links.IsSafeArgument(""));
        // AbsoluteUri percent-encodes anything that could break out.
        Assert.Equal("https://x.com/a%22%20b", Links.ToArgument(new Uri("https://x.com/a\" b")));
    }

    [Theory]
    // Safe as written: passed on unchanged.
    [InlineData("https://x.com/%41%7E?s=%41%7e%2F", "https://x.com/%41%7E?s=%41%7e%2F")]
    [InlineData("https://x.com/?q=100%", "https://x.com/?q=100%")]
    [InlineData("HTTPS://X.com:443/A/../b", "https://x.com/A/../b")]
    [InlineData("https://x.com?a=1", "https://x.com/?a=1")]
    [InlineData("https://x.com", "https://x.com/")]
    [InlineData("https://good.com@evil.com/a", "https://good.com@evil.com/a")]
    [InlineData("https://evil.com#@good.com/", "https://evil.com/#@good.com/")]
    [InlineData("https://evil.com?@good.com/", "https://evil.com/?@good.com/")]
    // Not safe or not plain ASCII: percent-encoded.
    [InlineData("https://x.com/ü", "https://x.com/%C3%BC")]
    [InlineData("https://x.com/?a=b\\", "https://x.com/?a=b%5C")]
    public void LinksAreOnlyRewrittenWhenNeeded(string link, string argument)
    {
        Assert.Equal(argument, Links.ToArgument(Accept(link)!));
        Assert.True(Links.IsSafeArgument(argument));
    }

    /// <summary>Whatever is accepted must be passable, safe, and keep the parsed scheme and host.</summary>
    [Fact]
    public void AcceptedLinksAlwaysMakeSafeArguments()
    {
        var random = new Random(1);
        for (var i = 0; i < 50_000; i++)
        {
            var junk = new string(Enumerable.Range(0, random.Next(1, 12))
                .Select(_ => (char)random.Next(1, random.Next(3) == 0 ? 0x3100 : 128)).ToArray());
            foreach (var prefix in new[] { "https://", "https://x.com", "https://x.com/", "https://x.com/?" })
            {
                if (Accept(prefix + junk) is not { } url) continue;
                var argument = Links.ToArgument(url);
                Assert.True(Links.IsSafeArgument(argument), argument);
                Assert.False(argument.EndsWith('\\'), argument);
                Assert.StartsWith(url.GetLeftPart(UriPartial.Authority) + "/", argument, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void ShortenHidesUserinfo()
    {
        Assert.Equal("evil.com", Links.Shorten(new Uri("https://google.com@evil.com/")));
        Assert.Equal("example.com/a/b", Links.Shorten(new Uri("https://example.com/a/b?q=1")));
    }

    [Fact]
    public void RuleDomainDropsWww()
    {
        Assert.Equal("example.com", Links.RuleDomain(new Uri("https://www.Example.com/x")));
        Assert.Equal("www.com", Links.RuleDomain(new Uri("https://www.com/")));
        Assert.Null(Links.RuleDomain(new Uri("file:///C:/a.html")));
    }
}

public class BrowserKindsTests
{
    private const string LocalAppData = @"C:\Users\me\AppData\Local";
    private static readonly string[] Roots = [@"C:\Program Files", @"C:\Program Files (x86)", LocalAppData];

    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", BrowserKind.Chromium)]
    [InlineData(@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", BrowserKind.Chromium)]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", BrowserKind.Firefox)]
    [InlineData(@"C:\Users\me\AppData\Local\Programs\Opera\opera.exe", BrowserKind.Plain)]
    public void KindFromExecutable(string exe, BrowserKind kind) => Assert.Equal(kind, BrowserKinds.Of(exe));

    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Users\me\AppData\Local\Google\Chrome\User Data")]
    [InlineData(@"C:\Users\me\AppData\Local\Google\Chrome SxS\Application\chrome.exe", @"C:\Users\me\AppData\Local\Google\Chrome SxS\User Data")]
    [InlineData(@"C:\Program Files (x86)\Microsoft\Edge Beta\Application\msedge.exe", @"C:\Users\me\AppData\Local\Microsoft\Edge Beta\User Data")]
    [InlineData(@"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", @"C:\Users\me\AppData\Local\BraveSoftware\Brave-Browser\User Data")]
    [InlineData(@"C:\Users\me\AppData\Local\Vivaldi\Application\vivaldi.exe", @"C:\Users\me\AppData\Local\Vivaldi\User Data")]
    public void ChromiumUserDataDirFollowsInstallLayout(string exe, string expected) =>
        Assert.Equal(expected, BrowserKinds.ChromiumUserDataDir(exe, LocalAppData, Roots));

    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\chrome.exe")]   // no Application folder
    [InlineData(@"D:\Portable\Chrome\Application\chrome.exe")]  // not under a known root
    [InlineData(@"C:\Program Files\Application\chrome.exe")]    // no vendor folder
    public void ChromiumUserDataDirUnknownLayouts(string exe) =>
        Assert.Null(BrowserKinds.ChromiumUserDataDir(exe, LocalAppData, Roots));
}
