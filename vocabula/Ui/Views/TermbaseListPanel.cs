using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vocabula.Resources;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Termbases panel (TDD 4): the open termbases, one row each (name, entries, an unsaved marker for an .sdltb, and
/// a close button), "All open termbases" first when more than one is open, and the recently opened termbases below.
/// Choosing a row sets the <see cref="TermbaseSelection"/> the Terms and Termbase details panels follow.
/// </summary>
public sealed class TermbaseListPanel : Grid
{
    private readonly OpenTermbases _termbases;
    private readonly TermbaseSelection _selection;
    private readonly TermbaseActions _actions;
    private readonly Action _showDetails;
    private readonly ListBox _open = new();
    private readonly TextBlock _openHint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 12, 16, 12) };
    private readonly ListBox _recent = new();
    private bool _quiet;

    /// <summary>The marker for "All open termbases" among the rows.</summary>
    private static readonly object AllTermbases = new();

    /// <summary>Opens a termbase's definition (from a row's menu); set by the workspace, which checks no entry is being edited.</summary>
    private readonly TermbaseTools _tools;

    /// <param name="showDetails">Brings the Termbase details panel back (from a row's menu).</param>
    /// <param name="browse">Moves to the Terms panel (Enter on a row).</param>
    /// <param name="tools">A termbase's definition, duplicates and compacting (from a row's menu).</param>
    public TermbaseListPanel(OpenTermbases termbases, TermbaseSelection selection, TermbaseActions actions, Action showDetails, Action browse, TermbaseTools tools)
    {
        _termbases = termbases;
        _selection = selection;
        _actions = actions;
        _showDetails = showDetails;
        _tools = tools;

        RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });

        _open.Style = UiKit.Res<Style>("PlainList");
        _open.Padding = new Thickness(8, 8, 8, 0);
        System.Windows.Automation.AutomationProperties.SetName(_open, Strings.Tb_OpenList);
        _open.SelectionChanged += (_, _) => Chosen();
        _open.KeyDown += (_, e) => { if (e.Key == Key.Enter) { browse(); e.Handled = true; } };
        _open.MouseDoubleClick += (_, _) => browse();
        Children.Add(_open);
        _openHint.Style = UiKit.Res<Style>("Caption");
        _openHint.Text = Strings.Tb_EmptyText;
        Children.Add(_openHint);

        var recentTitle = UiKit.Text(Strings.Tb_Recent.ToUpper(CultureInfo.CurrentCulture), "SectionLabel");
        recentTitle.Margin = new Thickness(20, 12, 16, 6);
        SetRow(recentTitle, 1);
        Children.Add(recentTitle);

        _recent.Style = UiKit.Res<Style>("PlainList");
        _recent.Padding = new Thickness(8, 0, 8, 8);
        System.Windows.Automation.AutomationProperties.SetName(_recent, Strings.Tb_Recent);
        _recent.MouseDoubleClick += async (_, _) => await OpenRecent();
        _recent.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await OpenRecent(); } };
        SetRow(_recent, 2);
        Children.Add(_recent);

        termbases.Items.CollectionChanged += (_, _) => Refresh();
        termbases.RecentChanged += RefreshRecent;
        // Raised on whichever thread saved the entry.
        termbases.SavedStateChanged += _ => Dispatcher.BeginInvoke(Refresh);
        termbases.DefinitionChanged += _ => Refresh();
        // The entry counts after entries were added or deleted (#27).
        termbases.SummaryChanged += _ => Refresh();
        selection.Changed += ShowSelection;
        Refresh();
        RefreshRecent();
    }

    private void Refresh()
    {
        _quiet = true;
        _open.Items.Clear();
        if (_termbases.Items.Count > 1)
        {
            var all = Row(Strings.Br_AllTermbases, string.Format(CultureInfo.CurrentCulture, Strings.Tb_OpenCount, _termbases.Items.Count), null, false);
            all.Tag = AllTermbases;
            _open.Items.Add(all);
        }
        foreach (var t in _termbases.Items)
        {
            var caption = string.Format(CultureInfo.CurrentCulture, Strings.Tb_EntryCount, t.Summary.EntryCount);
            if (t.IsSdltb) caption += " · .sdltb";
            if (t.IsCloud) caption += " · Trados Cloud";
            var item = Row(t.Summary.Name, caption, t, t.Unsaved);
            item.Tag = t;
            item.ToolTip = t.Place;
            var details = new MenuItem { Header = Strings.Pn_ShowDetails };
            details.Click += (_, _) => { _selection.Select(t); _showDetails(); };
            // A cloud termbase's definition is the cloud's (TDD 13.3).
            var definition = new MenuItem { Header = Strings.Def_Menu, IsEnabled = !t.Termbase.ReadOnly && !t.IsCloud };
            definition.Click += (_, _) => _tools.EditDefinition(t);
            // Duplicates and compacting (#52).
            var duplicates = new MenuItem { Header = Strings.Dup_Menu, IsEnabled = !t.Termbase.ReadOnly };
            duplicates.Click += (_, _) => _tools.FindDuplicates(t);
            var compact = new MenuItem { Header = Strings.Cmp_Menu, IsEnabled = !t.Termbase.ReadOnly && !t.IsSdltb };
            compact.Click += (_, _) => _tools.Compact(t);
            // Upload to Trados Cloud (#17).
            // Import and export (#81).
            var import = new MenuItem { Header = Strings.Imp_Menu, IsEnabled = !t.Termbase.ReadOnly };
            import.Click += (_, _) => _tools.Import(t);
            var export = new MenuItem { Header = Strings.Exp_Menu };
            export.Click += (_, _) => _tools.Export(t);
            var upload = new MenuItem { Header = Strings.Cl_UploadMenu, IsEnabled = !t.IsCloud };
            upload.Click += (_, _) => _tools.UploadToCloud(t);
            var close = new MenuItem { Header = Strings.Tb_Close };
            close.Click += (_, _) => _actions.Close(t);
            item.ContextMenu = new ContextMenu { Items = { details, definition, duplicates, compact, import, export, upload, close } };
            _open.Items.Add(item);
        }
        _open.Visibility = _termbases.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _openHint.Visibility = _termbases.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _quiet = false;
        ShowSelection();
    }

    /// <summary>One row: the name, a line under it, an unsaved marker, and for a termbase its close button.</summary>
    private ListBoxItem Row(string name, string caption, OpenTermbase? termbase, bool unsaved)
    {
        var row = new DockPanel();
        if (termbase is not null)
        {
            var close = UiKit.IconButton("Close", string.Format(Strings.Pn_Close, LanguageManager.Data(name)), (_, _) => _actions.Close(termbase), 14);
            close.Width = close.Height = 28;
            close.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(close, Dock.Right);
            row.Children.Add(close);
        }
        var text = new StackPanel { Margin = new Thickness(4, 4, 4, 4) };
        var title = UiKit.Text(name).OwnDirection();
        title.FontWeight = FontWeights.SemiBold;
        text.Children.Add(title);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(UiKit.Text(caption, "Caption"));
        if (unsaved)
        {
            var marker = UiKit.Text("  " + Strings.Tb_UnsavedShort, "Caption");
            marker.FontWeight = FontWeights.SemiBold;
            marker.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            line.Children.Add(marker);
        }
        text.Children.Add(line);
        row.Children.Add(text);
        var item = new ListBoxItem { Content = row };
        // What a screen reader says for the row: the name, the line under it and the unsaved marker.
        System.Windows.Automation.AutomationProperties.SetName(item, unsaved ? $"{name}, {caption}, {Strings.Tb_UnsavedShort}" : $"{name}, {caption}");
        return item;
    }

    private void Chosen()
    {
        if (_quiet) return;
        switch ((_open.SelectedItem as ListBoxItem)?.Tag)
        {
            case OpenTermbase t: _selection.Select(t); break;
            case var tag when tag == AllTermbases: _selection.SelectAll(); break;
        }
    }

    private void ShowSelection()
    {
        _quiet = true;
        _open.SelectedItem = _open.Items.Cast<ListBoxItem>().FirstOrDefault(i =>
            _selection.IsAll ? i.Tag == AllTermbases : i.Tag is OpenTermbase t && t == _selection.Current);
        _quiet = false;
    }

    /// <summary>Puts the keyboard focus on the chosen row (F6, and after opening a termbase).</summary>
    public void FocusList()
    {
        if (_open.SelectedItem is ListBoxItem item) item.Focus();
        else _open.Focus();
    }

    private async Task OpenRecent()
    {
        if (_recent.SelectedItem is ListBoxItem { Tag: string path }) await _actions.Open(path);
    }

    private void RefreshRecent()
    {
        _recent.Items.Clear();
        if (_termbases.Recent.Count == 0)
        {
            _recent.Items.Add(new ListBoxItem { Content = UiKit.Text(Strings.Tb_NoRecent, "Caption"), IsEnabled = false });
            return;
        }
        foreach (var path in _termbases.Recent)
        {
            var panel = new StackPanel { Margin = new Thickness(4, 2, 4, 2) };
            panel.Children.Add(UiKit.Text(Path.GetFileName(path)).OwnDirection());
            panel.Children.Add(UiKit.Text(Path.GetDirectoryName(path) ?? "", "Caption").LeftToRight());
            var item = new ListBoxItem { Content = panel, Tag = path, ToolTip = path };
            System.Windows.Automation.AutomationProperties.SetName(item, Path.GetFileName(path));
            var forget = new MenuItem { Header = Strings.Tb_ForgetRecent };
            forget.Click += (_, _) => _termbases.ForgetRecent(path);
            item.ContextMenu = new ContextMenu { Items = { forget } };
            _recent.Items.Add(item);
        }
    }
}
