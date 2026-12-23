using Linkroute.Core;

namespace Linkroute.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("linkroute-tests").FullName;
    private readonly List<string> _errors = [];

    private string FilePath => Path.Combine(_dir, "settings.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SettingsStore NewStore() => new(FilePath, _errors.Add);

    [Fact]
    public void RoundTrips()
    {
        var store = NewStore();
        store.Current.Mode = RouteMode.Pinned;
        store.Current.Pinned = new Target("Edge", "Profile 1");
        store.SetRule("acme.com", new Target("Chrome"));

        var loaded = NewStore().Current;
        Assert.Equal(RouteMode.Pinned, loaded.Mode);
        Assert.Equal(new Target("Edge", "Profile 1"), loaded.Pinned);
        Assert.Equal("acme.com", Assert.Single(loaded.Rules).Pattern);
        Assert.Empty(_errors);
    }

    [Fact]
    public void ALockedFileIsNeverOverwrittenAndIsPickedUpLater()
    {
        NewStore().SetRule("acme.com", new Target("Chrome"));

        SettingsStore store;
        using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            store = NewStore();
            Assert.Empty(store.Current.Rules);
            store.Current.LastBrowser = "Edge";
            store.Save();
        }
        Assert.NotEmpty(_errors);
        Assert.Equal("acme.com", Assert.Single(store.Current.Rules).Pattern);

        store.Current.LastBrowser = "Edge";
        store.Save();
        Assert.Single(NewStore().Current.Rules);
    }

    [Fact]
    public void AnInvalidFileIsKeptBeforeTheFirstSave()
    {
        File.WriteAllText(FilePath, "{ \"rules\": [ oops");
        var store = NewStore();
        Assert.Single(Directory.GetFiles(_dir));  // reading alone changes nothing
        store.Save();
        store.Save();

        var backup = Assert.Single(Directory.GetFiles(_dir, "*.unreadable.*"));
        Assert.Equal("{ \"rules\": [ oops", File.ReadAllText(backup));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"rules": null, "pinned": {}}""")]
    [InlineData("""{"rules": [null, {"pattern": "a.com", "target": null}, {"pattern": " ", "target": {"browser": "x"}}]}""")]
    public void NullsAndBlankRulesInAHandEditedFileAreDropped(string json)
    {
        File.WriteAllText(FilePath, json);
        var settings = NewStore().Current;
        Assert.Empty(settings.Rules);
        Assert.Null(settings.Pinned);
    }

    [Fact]
    public void HandEditedFilesMayHaveCommentsAndTrailingCommas()
    {
        File.WriteAllText(FilePath, "{ // try it out\n \"dryRun\": true, }");
        Assert.True(NewStore().Current.DryRun);
        Assert.Empty(_errors);
    }

    [Theory]
    [InlineData("*.acme.com")]
    [InlineData("https://acme.com/")]
    [InlineData("acme.com.")]
    public void SetRuleRetargetsAnEquivalentRule(string existing)
    {
        var store = NewStore();
        store.Current.Rules.Add(new Rule(existing, new Target("Chrome")));
        store.Current.Rules.Add(new Rule("acme.com/path", new Target("Chrome")));
        store.SetRule("acme.com", new Target("Edge"));
        Assert.Equal(2, store.Current.Rules.Count);
        Assert.Equal(new Target("Edge"), RuleMatcher.BestMatch(store.Current.Rules, new Uri("https://acme.com/"))?.Target);
    }

    [Fact]
    public void SetRuleReplacesTheSamePattern()
    {
        var store = NewStore();
        store.SetRule("acme.com", new Target("Chrome"));
        store.Current.Rules[0].Enabled = false;
        store.SetRule("ACME.com", new Target("Edge"));

        var rule = Assert.Single(store.Current.Rules);
        Assert.Equal(new Target("Edge"), rule.Target);
        Assert.True(rule.Enabled);
    }
}

public sealed class RouterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("linkroute-tests").FullName;
    private readonly SettingsStore _store;
    private readonly Router _router;

    public RouterTests()
    {
        _store = new SettingsStore(Path.Combine(_dir, "settings.json"), _ => { });
        _router = new Router(new FakeBrowsers(), _store);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private RouteDecision Resolve(string url) => _router.Resolve(new Uri(url))!;

    private sealed class FakeBrowsers : IInstalledBrowsers
    {
        public bool IsInstalled(string browser) => browser is "Chrome" or "Edge";
        public bool HasProfile(string browser, string profile) => profile == "Work";
        public string Fallback() => "Edge";
    }

    [Fact]
    public void RulesBeatTheMode()
    {
        _router.Pin(new Target("Edge"));
        _store.SetRule("acme.com", new Target("Chrome", "Work"));
        Assert.Equal(new RouteDecision(new Target("Chrome", "Work"), RouteReason.Rule, "acme.com"), Resolve("https://app.acme.com/"));
        Assert.Equal(new RouteDecision(new Target("Edge"), RouteReason.Pinned), Resolve("https://other.com/"));
    }

    [Fact]
    public void FollowUsesTheLastBrowserElseTheFallback()
    {
        Assert.Equal(RouteReason.Fallback, Resolve("https://a.com/").Reason);
        _store.Current.LastBrowser = "Chrome";
        Assert.Equal(new RouteDecision(new Target("Chrome"), RouteReason.Following), Resolve("https://a.com/"));
        _store.Current.LastBrowser = "Removed";
        Assert.Equal(RouteReason.Fallback, Resolve("https://a.com/").Reason);
    }

    [Fact]
    public void RemovedBrowsersAndProfilesAreSkipped()
    {
        _store.SetRule("acme.com", new Target("Chrome", "Deleted"));
        _store.SetRule("app.acme.com", new Target("Removed"));
        Assert.Equal(new Target("Chrome"), Resolve("https://app.acme.com/").Target);
    }

    [Fact]
    public void OnlyTheDryRunDescriptionNamesTheDomain()
    {
        var decision = new RouteDecision(new Target("Chrome"), RouteReason.Rule, "acme.com");
        Assert.DoesNotContain("acme", decision.Describe());
        Assert.Contains("acme.com", decision.DescribeWithPattern());
    }
}

public class TargetTitlesTests
{
    [Fact]
    public void EveryTargetGetsItsOwnTitle()
    {
        var titles = new TargetTitles();
        Target[] targets = [new("Edge", "Default"), new("Edge", "Profile 1"), new("Firefox-1"), new("Firefox-2"), new("x", "Profile 1")];
        // Edge calls the "Default" folder "Profile 1", so a deleted "Profile 1" shows the same text.
        var shown = targets.Select(t => titles.Add(t, "same")).ToList();

        Assert.Equal(targets.Length, shown.Distinct().Count());
        for (var i = 0; i < targets.Length; i++)
        {
            Assert.True(titles.TryGetTarget(shown[i], out var target));
            Assert.Equal(targets[i], target);
            Assert.Equal(shown[i], titles.Add(targets[i], "same"));
        }
    }
}
