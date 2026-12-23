using System.IO.Pipes;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using Linkroute.Core;

// WinForms windows and menus share the one desktop.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Linkroute.Tests;

public sealed class AppTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("linkroute-tests").FullName;
    private readonly List<string> _errors = [];

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SettingsStore NewStore() => new(Path.Combine(_dir, "settings.json"), _errors.Add);

    /// <summary>WinForms needs an STA thread; xunit's aren't.</summary>
    private static void OnUiThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "UI test timed out");
        if (failure is not null) ExceptionDispatchInfo.Throw(failure);
    }

    [Fact]
    public void TrayMenuOpensEveryTime() => OnUiThread(() =>
    {
        var catalog = new BrowserCatalog();
        catalog.Refresh();
        var store = NewStore();
        using var tray = new TrayController(catalog, new Router(catalog, store), store, () => { }, () => { });

        for (var i = 1; i <= 3; i++)
        {
            store.SetRule($"site{i}.com", new Target("Nowhere"));
            tray.Click();
            Assert.True(tray.Menu.Visible, $"menu didn't open on click {i}");
            // Rebuilt for this click, not left over from the last one.
            Assert.Contains(tray.Menu.Items.Cast<ToolStripItem>(), item => item.Text == $"Domain Rules ({i})…");
            tray.Menu.Close();
            Application.DoEvents();
        }
    });

    [Fact]
    public void DeleteKeyRemovesTheRule() => OnUiThread(() =>
    {
        var store = NewStore();
        store.SetRule("a.com", new Target("Nowhere"));
        store.SetRule("b.com", new Target("Nowhere"));
        using var form = new RulesForm(store, new BrowserCatalog());
        form.Show();

        form.Grid.CurrentCell = form.Grid.Rows[0].Cells[1];
        form.Grid.ClearSelection();
        form.Grid.Rows[0].Selected = true;
        typeof(DataGridView).GetMethod("ProcessDeleteKey", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(form.Grid, [Keys.Delete]);

        Assert.Equal(1, form.Grid.Rows.Count);
        Assert.Equal("b.com", Assert.Single(NewStore().Current.Rules).Pattern);
    });

    [Fact]
    public void OpenRulesWindowPicksUpRulesMadeElsewhere() => OnUiThread(() =>
    {
        var store = NewStore();
        store.SetRule("a.com", new Target("One"));
        using var form = new RulesForm(store, new BrowserCatalog());
        form.Show();

        store.SetRule("a.com", new Target("Two"));
        store.SetRule("b.com", new Target("Three"));
        Assert.Equal(2, form.Grid.Rows.Count);

        // Editing the row afterwards must not bring the old target back.
        form.Grid.Rows[0].Cells[0].Value = false;
        var rule = NewStore().Current.Rules[0];
        Assert.False(rule.Enabled);
        Assert.Equal(new Target("Two"), rule.Target);
    });

    [Fact]
    public void NewRuleIsSavedOnceItHasAPattern() => OnUiThread(() =>
    {
        var catalog = new BrowserCatalog();
        catalog.Refresh();
        Assert.NotEmpty(catalog.Browsers);  // Windows always has Edge
        var store = NewStore();
        using var form = new RulesForm(store, catalog);
        form.Show();

        form.AddRule();
        Assert.Equal(1, form.Grid.Rows.Count);
        Assert.Empty(store.Current.Rules);

        form.Grid.EndEdit();
        form.Grid.Rows[0].Cells[1].Value = "a.com";
        Assert.Equal("a.com", Assert.Single(NewStore().Current.Rules).Pattern);
    });

    [Fact]
    public void ListenerSurvivesFailuresUntilStopped()
    {
        var name = "Linkroute-test-" + Guid.NewGuid();
        using var received = new BlockingLinks();
        // The mutex must be released by the thread that made it, so no awaits here.
        using var instance = new SingleInstance(name);
        Assert.True(instance.IsPrimary);
        instance.Listen(message =>
        {
            if (message.Links[0] == "fail") throw new InvalidOperationException("test");
            received.Add(message);
        });

        Assert.True(SingleInstance.Forward(new LinkMessage(["fail"], Picker: false), name));
        using (var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly))
        {
            pipe.Connect(3000);
            pipe.Write("not json"u8);
        }

        Assert.True(SingleInstance.Forward(new LinkMessage(["https://a.com/"], Picker: true), name));
        var message = received.Take();
        Assert.Equal(["https://a.com/"], message.Links);
        Assert.True(message.Picker);

        instance.StopListening();
        Assert.False(SingleInstance.Forward(new LinkMessage(["https://a.com/"], Picker: false), name));
    }

    [Fact]
    public void ForwardingToNobodyReportsFailure() =>
        Assert.False(SingleInstance.Forward(new LinkMessage(["https://a.com/"], false), "Linkroute-test-" + Guid.NewGuid()));

    [Fact]
    public void RawCommandLineIsReadable() => Assert.NotEmpty(NativeMethods.RawCommandLine());

    private sealed class BlockingLinks : IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<LinkMessage> _queue = [];

        public void Add(LinkMessage message) => _queue.Add(message);

        public LinkMessage Take() =>
            _queue.TryTake(out var message, TimeSpan.FromSeconds(10)) ? message : throw new TimeoutException("No link arrived");

        public void Dispose() => _queue.Dispose();
    }
}
