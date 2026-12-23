using Linkroute.Core;

namespace Linkroute.Core.Tests;

public class RuleMatcherTests
{
    private static Uri U(string s) => new(s);

    [Fact]
    public void HostMatchesItselfAndSubdomains()
    {
        Assert.True(RuleMatcher.Matches("acme.com", U("https://acme.com")));
        Assert.True(RuleMatcher.Matches("acme.com", U("https://www.acme.com/a")));
        Assert.True(RuleMatcher.Matches("acme.com", U("https://a.b.acme.com")));
        Assert.False(RuleMatcher.Matches("acme.com", U("https://notacme.com")));
        Assert.False(RuleMatcher.Matches("acme.com", U("https://acme.com.evil.io")));
    }

    [Fact]
    public void WildcardSchemeAndPortAreIgnored()
    {
        Assert.True(RuleMatcher.Matches("*.atlassian.net", U("https://acme.atlassian.net/jira")));
        Assert.True(RuleMatcher.Matches("https://Example.com:8443", U("http://example.com/")));
        Assert.True(RuleMatcher.Matches("  EXAMPLE.com  ", U("https://example.com")));
    }

    [Fact]
    public void PathPrefix()
    {
        Assert.True(RuleMatcher.Matches("github.com/acme", U("https://github.com/acme")));
        Assert.True(RuleMatcher.Matches("github.com/acme/", U("https://github.com/Acme/repo/pull/1")));
        Assert.False(RuleMatcher.Matches("github.com/acme", U("https://github.com/acmecorp/repo")));
        Assert.False(RuleMatcher.Matches("github.com/acme", U("https://github.com/")));
    }

    [Theory]
    [InlineData("x.sharepoint.com/sites/My%20Team")]
    [InlineData("x.sharepoint.com/sites/my team")]
    [InlineData("https://x.sharepoint.com/sites/My%20Team/")]
    public void PathsMatchPlainOrEncoded(string pattern)
    {
        Assert.True(RuleMatcher.IsValid(pattern));
        Assert.True(RuleMatcher.Matches(pattern, U("https://x.sharepoint.com/sites/My%20Team/doc")));
        Assert.False(RuleMatcher.Matches(pattern, U("https://x.sharepoint.com/sites/My%20Teams")));
    }

    [Theory]
    [InlineData("münchen.de")]
    [InlineData("MÜNCHEN.de")]
    [InlineData("xn--mnchen-3ya.de")]
    public void InternationalDomainsMatchInEitherForm(string pattern)
    {
        Assert.True(RuleMatcher.Matches(pattern, U("https://www.münchen.de/")));
        Assert.True(RuleMatcher.Matches(pattern, U("https://xn--mnchen-3ya.de/")));
    }

    [Fact]
    public void Ipv6Hosts()
    {
        Assert.True(RuleMatcher.Matches("[::1]", U("http://[::1]:3000/")));
        Assert.True(RuleMatcher.Matches("[0:0:0:0:0:0:0:1]:8080/a", U("http://[::1]/a/b")));
        Assert.False(RuleMatcher.Matches("[::1]", U("http://[::2]/")));
        Assert.False(RuleMatcher.IsValid("[::1"));
        Assert.False(RuleMatcher.IsValid("fe80::1"));
    }

    [Fact]
    public void TrailingDotHostStillMatches()
    {
        Assert.True(RuleMatcher.Matches("acme.com", U("https://acme.com./a")));
        Assert.True(RuleMatcher.Matches("acme.com.", U("https://app.acme.com")));
    }

    [Theory]
    [InlineData("example.com?x=1")]
    [InlineData("user@example.com")]
    [InlineData("a.*.com")]
    [InlineData("exa mple.com")]
    [InlineData("example.com#top")]
    public void PatternsWithQueryUserinfoOrInnerWildcardAreInvalid(string bad) =>
        Assert.False(RuleMatcher.IsValid(bad));

    [Fact]
    public void ValidPatterns()
    {
        Assert.True(RuleMatcher.IsValid("*.example.com"));
        Assert.True(RuleMatcher.IsValid("github.com/acme"));
    }

    [Fact]
    public void InvalidPatternsNeverMatch()
    {
        Assert.False(RuleMatcher.Matches("", U("https://example.com")));
        Assert.False(RuleMatcher.Matches("*", U("https://example.com")));
        Assert.False(RuleMatcher.Matches("example.com", U("file:///C:/tmp/example.com.html")));
    }

    [Fact]
    public void MostSpecificRuleWins()
    {
        var edge = new Target("Microsoft Edge", "Profile 7");
        var chrome = new Target("Google Chrome");
        Rule[] rules =
        [
            new("github.com", chrome),
            new("github.com/acme", edge),
            new("sharepoint.com", chrome),
            new("acme.sharepoint.com", edge),
        ];
        Assert.Equal(edge, RuleMatcher.BestMatch(rules, U("https://github.com/acme/x"))?.Target);
        Assert.Equal(chrome, RuleMatcher.BestMatch(rules, U("https://github.com/other"))?.Target);
        Assert.Equal(edge, RuleMatcher.BestMatch(rules, U("https://acme.sharepoint.com/s"))?.Target);
        Assert.Equal(chrome, RuleMatcher.BestMatch(rules, U("https://foo.sharepoint.com"))?.Target);
        Assert.Null(RuleMatcher.BestMatch(rules, U("https://example.com")));
    }

    [Fact]
    public void DisabledRulesAreSkippedAndTiesGoToFirst()
    {
        var a = new Target("a");
        var b = new Target("b");
        Rule[] rules = [new("x.com", a, enabled: false), new("x.com", b), new("*.x.com", a)];
        Assert.Equal(b, RuleMatcher.BestMatch(rules, U("https://x.com"))?.Target);
    }
}

public class ProfileParsingTests
{
    [Fact]
    public void ChromiumLocalState()
    {
        const string json = """
            {"profile": {"last_used": "Profile 2",
              "info_cache": {
                "Profile 2": {"name": "personal"},
                "Profile 1": {"name": "Work"},
                "Default": {"name": ""}
              }}}
            """;
        var state = new ChromiumLocalState(json);
        Assert.Equal("Profile 2", state.LastUsed);
        Assert.Equal(["Default", "personal", "Work"], state.Profiles.Select(p => p.Name));
        Assert.Equal("Profile 1", state.Profiles.First(p => p.Name == "Work").Id);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void ChromiumLocalStateWithoutProfiles(string json) => Assert.Empty(new ChromiumLocalState(json).Profiles);

    [Fact]
    public void NaturalOrderingPutsTwoBeforeTen()
    {
        Assert.True(Core.ChromiumLocalState.NaturalCompare("Profile 2", "Profile 10") < 0);
    }

    [Fact]
    public void FirefoxProfilesIni()
    {
        const string ini = "[Profile1]\r\nName=default\r\nIsRelative=1\r\nDefault=1\r\n\r\n"
            + "[Profile0]\r\nName=default-release\r\n\r\n[General]\r\nStartWithLastProfile=1\r\n\r\n"
            + "[Install0123456789ABCDEF]\r\nDefault=Profiles/abcd1234.default-release\r\n";
        Assert.Equal(["default", "default-release"], FirefoxProfiles.NamesFromIni(ini));
    }
}
