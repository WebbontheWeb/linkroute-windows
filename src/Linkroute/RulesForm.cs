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
        _grid.DataError += (_, e) => e.ThrowException = false;

        LoadRules();
    }

    /// <summary>Combo values are the option title; a rule for a browser that's gone gets its own entry.</summary>
    private string TitleFor(Target target) =>
        _options.FirstOrDefault(o => o.Target == target)?.Title ?? _catalog.Title(target);

    private void LoadRules()
    {
        _loading = true;
        var combo = (DataGridViewComboBoxColumn)_grid.Columns[TargetColumn];
        combo.Items.Clear();
        foreach (var o in _options) combo.Items.Add(o.Title);
        foreach (var rule in _store.Current.Rules)
        {
            var title = TitleFor(rule.Target);
            if (!combo.Items.Contains(title)) combo.Items.Add(title);
        }

        _grid.Rows.Clear();
        foreach (var rule in _store.Current.Rules)
        {
            var i = _grid.Rows.Add(rule.Enabled, rule.Pattern, TitleFor(rule.Target));
            _grid.Rows[i].Tag = rule;
            Validate(i);
        }
        _loading = false;
    }

    private void AddRule()
    {
        if (_options.Count == 0) return;
        var rule = new Rule("", _options[0].Target);
        _store.Current.Rules.Add(rule);
        _store.Save();
        _loading = true;
        var i = _grid.Rows.Add(true, "", _options[0].Title);
        _grid.Rows[i].Tag = rule;
        _loading = false;
        _grid.CurrentCell = _grid.Rows[i].Cells[PatternColumn];
        _grid.BeginEdit(selectAll: true);
    }

    private void RemoveSelected()
    {
        foreach (DataGridViewRow row in _grid.SelectedRows)
        {
            if (row.Tag is Rule rule) _store.Current.Rules.Remove(rule);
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
        if (row.Cells[TargetColumn].Value is string title && _options.FirstOrDefault(o => o.Title == title) is { } option)
        {
            rule.Target = option.Target;
        }
        Validate(index);
        _store.Save();
    }

    private void Validate(int index)
    {
        var cell = _grid.Rows[index].Cells[PatternColumn];
        var pattern = cell.Value as string ?? "";
        cell.ErrorText = pattern.Length == 0 || RuleMatcher.IsValid(pattern)
            ? ""
            : "Use a domain (example.com) or domain/path (github.com/acme), without ?, #, @ or spaces.";
    }
}
