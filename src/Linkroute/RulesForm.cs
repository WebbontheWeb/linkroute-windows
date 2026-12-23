using System.Drawing;
using Linkroute.Core;

namespace Linkroute;

/// <summary>The Domain Rules editor: a grid of pattern → browser/profile, saved as you edit.</summary>
internal sealed class RulesForm : Form
{
    private const int EnabledColumn = 0;
    private const int PatternColumn = 1;
    private const int TargetColumn = 2;

    private readonly SettingsStore _store;
    private readonly BrowserCatalog _catalog;
    private readonly DataGridView _grid = new();
    private readonly List<TargetOption> _options;
    private readonly TargetTitles _titles = new();
    private bool _loading;

    public RulesForm(SettingsStore store, BrowserCatalog catalog)
    {
        _store = store;
        _catalog = catalog;
        _catalog.Refresh();
        _options = [.. _catalog.Options(_catalog.RunningIds())];

        Text = "Linkroute — Domain Rules";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(640, 380);
        MinimumSize = new Size(480, 260);
        Font = SystemFonts.MessageBoxFont ?? Font;

        var help = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 48,
            Padding = new Padding(8, 8, 8, 0),
            Text = "Links matching a rule always open in its browser, whatever mode Linkroute is in. "
                + "\"example.com\" covers its subdomains; \"github.com/acme\" limits it to paths under /acme. "
                + "The most specific matching rule wins.",
        };

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.BackgroundColor = SystemColors.Window;
        _grid.BorderStyle = BorderStyle.None;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "On", Width = 40 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
            { HeaderText = "Domain or URL prefix", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        var targets = new DataGridViewComboBoxColumn
        {
            HeaderText = "Open in",
            Width = 240,
            DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton,
            FlatStyle = FlatStyle.Flat,
        };
        _grid.Columns.Add(targets);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(8),
        };
        var close = new Button { Text = "Close", AutoSize = true };
        close.Click += (_, _) => Close();
        var remove = new Button { Text = "Remove", AutoSize = true };
        remove.Click += (_, _) => RemoveSelected();
        var add = new Button { Text = "Add Rule", AutoSize = true };
        add.Click += (_, _) => AddRule();
        buttons.Controls.AddRange([close, remove, add]);
        CancelButton = close;

        Controls.Add(_grid);
        Controls.Add(help);
        Controls.Add(buttons);

        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            // Commit checkbox and combo edits immediately instead of when the cell loses focus.
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is not DataGridViewTextBoxCell)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) => { if (!_loading && e.RowIndex >= 0) SaveRow(e.RowIndex); };
        // The Delete key removes the row by itself; the rule has to go with it.
        _grid.UserDeletedRow += (_, e) =>
        {
            if (e.Row.Tag is Rule rule && _store.Current.Rules.Remove(rule)) _store.Save();
        };
        _grid.DataError += (_, e) => e.ThrowException = false;

        foreach (var option in _options) ComboTitle(option.Target);
        SyncFromStore();
        _store.Changed += SyncFromStore;
    }

    internal DataGridView Grid => _grid;

    /// <summary>The target's entry in the "Open in" list, added if missing (e.g. its browser was removed).</summary>
    private string ComboTitle(Target target)
    {
        var title = _titles.Add(target, _catalog.Title(target));
        var items = ((DataGridViewComboBoxColumn)_grid.Columns[TargetColumn]).Items;
        if (!items.Contains(title)) items.Add(title);
        return title;
    }

    /// <summary>
    /// Brings the grid up to date with rules added or retargeted elsewhere (the picker's "Always Open")
    /// without disturbing what's being edited. The first call fills it.
    /// </summary>
    private void SyncFromStore()
    {
        _loading = true;
        var rows = _grid.Rows.Cast<DataGridViewRow>().ToDictionary(r => (Rule)r.Tag!);
        foreach (var rule in _store.Current.Rules)
        {
            var title = ComboTitle(rule.Target);
            if (rows.TryGetValue(rule, out var row))
            {
                if (row.Cells[EnabledColumn].Value is not bool on || on != rule.Enabled)
                    row.Cells[EnabledColumn].Value = rule.Enabled;
                if (row.Cells[TargetColumn].Value as string != title) row.Cells[TargetColumn].Value = title;
            }
            else
            {
                AddRow(rule);
            }
        }
        _loading = false;
    }

    private int AddRow(Rule rule)
    {
        var i = _grid.Rows.Add(rule.Enabled, rule.Pattern, ComboTitle(rule.Target));
        _grid.Rows[i].Tag = rule;
        Validate(i);
        return i;
    }

    internal void AddRule()
    {
        if (_options.Count == 0) return;
        _loading = true;
        // Not saved until it has a pattern (see SaveRow).
        var i = AddRow(new Rule("", _options[0].Target));
        _loading = false;
        _grid.CurrentCell = _grid.Rows[i].Cells[PatternColumn];
        _grid.BeginEdit(selectAll: true);
    }

    private void RemoveSelected()
    {
        foreach (var row in _grid.SelectedRows.Cast<DataGridViewRow>().ToArray())
        {
            _store.Current.Rules.Remove((Rule)row.Tag!);
            _grid.Rows.Remove(row);
        }
        _store.Save();
    }

    private void SaveRow(int index)
    {
        var row = _grid.Rows[index];
        if (row.Tag is not Rule rule) return;
        rule.Enabled = row.Cells[EnabledColumn].Value is true;
        rule.Pattern = (row.Cells[PatternColumn].Value as string ?? "").Trim();
        if (row.Cells[TargetColumn].Value is string title && _titles.TryGetTarget(title, out var target))
        {
            rule.Target = target;
        }
        Validate(index);

        var rules = _store.Current.Rules;
        if (rule.Pattern.Length == 0) rules.Remove(rule);
        else if (!rules.Contains(rule)) rules.Add(rule);
        _store.Save();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _store.Changed -= SyncFromStore;
        base.Dispose(disposing);
    }

    private void Validate(int index)
    {
        var cell = _grid.Rows[index].Cells[PatternColumn];
        var pattern = cell.Value as string ?? "";
        cell.ErrorText = pattern.Length == 0 || RuleMatcher.IsValid(pattern)
            ? ""
            : "Use a domain (example.com) or domain/path (github.com/acme), without ?, # or @.";
    }
}
