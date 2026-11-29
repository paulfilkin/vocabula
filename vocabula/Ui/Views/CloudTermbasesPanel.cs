using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Vocabula.Cloud;
using Vocabula.Resources;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Cloud workspace's Termbases panel (TDD 13.2): the account (from Settings › Trados Cloud), a search over the
/// termbases' names, Refresh and Upload a termbase, and a row per termbase (name, languages, folder).  Without an
/// account it says where to set one up.  Choosing a row shows it in the details panel; right-click gives its actions.
/// </summary>
public sealed class CloudTermbasesPanel : Grid
{
    private readonly CloudWorkspace _workspace;
    private readonly ComboBox _account = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBox _search = new();
    private readonly ListBox _list = new();
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 10, 16, 10) };
    private readonly StackPanel _noAccount = new() { Margin = new Thickness(16, 12, 16, 12) };
    private readonly StackPanel _top = new() { Margin = new Thickness(16, 12, 16, 8) };
    private bool _quiet;

    public CloudTermbasesPanel(CloudWorkspace workspace)
    {
        _workspace = workspace;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        AutomationProperties.SetName(_account, Strings.Cl_Account);
        _account.ToolTip = Strings.Cl_Account;
        _account.SelectionChanged += async (_, _) =>
        {
            if (!_quiet && _account.SelectedItem is ComboBoxItem { Tag: CloudAccount a }) await _workspace.ChooseAccountAsync(a);
        };
        _top.Children.Add(_account);
        var searchLine = new DockPanel();
        var upload = UiKit.IconButton("Upload", Strings.Cl_Upload, async (_, _) => await _workspace.UploadAsync());
        var refresh = UiKit.IconButton("Refresh", Strings.Cl_Refresh, async (_, _) => await _workspace.ReloadAsync());
        foreach (var b in new[] { upload, refresh })
        {
            b.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(b, Dock.Right);
            searchLine.Children.Add(b);
        }
        AutomationProperties.SetName(_search, Strings.Cl_Search);
        _search.ToolTip = Strings.Cl_Search;
        _search.TextChanged += (_, _) => Show(null);
        searchLine.Children.Add(_search);
        _top.Children.Add(searchLine);
        Children.Add(_top);

        _noAccount.Children.Add(new TextBlock { Text = Strings.Cl_NoAccount, TextWrapping = TextWrapping.Wrap, Style = UiKit.Res<Style>("Body") });
        var setUp = UiKit.Button("SecondaryButton", Strings.Cl_SetUp, (_, _) => _workspace.OpenSettings(), icon: "Settings");
        setUp.HorizontalAlignment = HorizontalAlignment.Left;
        setUp.Margin = new Thickness(0, 10, 0, 0);
        _noAccount.Children.Add(setUp);
        Children.Add(_noAccount);

        _message.Style = UiKit.Res<Style>("Caption");
        SetRow(_message, 1);
        Children.Add(_message);

        _list.Style = UiKit.Res<Style>("PlainList");
        _list.Padding = new Thickness(8, 0, 8, 8);
        AutomationProperties.SetName(_list, Strings.Cl_Termbases);
        _list.SelectionChanged += (_, _) =>
        {
            if (!_quiet && _list.SelectedItem is ListBoxItem { Tag: CloudTermbase t }) _workspace.Choose(t);
        };
        _list.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            _workspace.ShowDetailsPanel();
            e.Handled = true;
        };
        SetRow(_list, 2);
        Children.Add(_list);
        ShowAccounts();
    }

    /// <summary>The account list again: the ready accounts, the one shown chosen; without any, the note to set one up.</summary>
    public void ShowAccounts()
    {
        _quiet = true;
        _account.Items.Clear();
        foreach (var a in _workspace.Accounts)
            _account.Items.Add(new ComboBoxItem { Content = CloudText.NameOf(a), Tag = a });
        _account.SelectedItem = _account.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag == _workspace.Account);
        _quiet = false;
        var none = _workspace.Accounts.Count == 0;
        _top.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        _noAccount.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        _list.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
    }

    public void ShowLoading()
    {
        _list.Items.Clear();
        _message.Text = Strings.Cl_Loading;
        _message.Visibility = Visibility.Visible;
    }

    /// <summary>The termbases whose names hold the search, or the problem that stopped them being read.</summary>
    public void Show(string? problem)
    {
        _quiet = true;
        _list.Items.Clear();
        var search = _search.Text.Trim();
        var shown = _workspace.AllTermbases.Where(t => search.Length == 0 || t.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();
        foreach (var t in shown) _list.Items.Add(Row(t));
        _quiet = false;
        ShowChosen();
        _message.Text = problem
            ?? (_workspace.Account is null ? ""
                : _workspace.AllTermbases.Count == 0 ? Strings.Cl_NoTermbases
                : shown.Count == 0 ? Strings.Cl_NoneFound
                : "");
        if (problem is not null) _message.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        else _message.ClearValue(TextBlock.ForegroundProperty);
        _message.Visibility = _message.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private ListBoxItem Row(CloudTermbase t)
    {
        var text = new StackPanel { Margin = new Thickness(4) };
        var title = UiKit.Text(t.Name).OwnDirection();
        title.FontWeight = FontWeights.SemiBold;
        text.Children.Add(title);
        var caption = string.Format(CultureInfo.CurrentCulture, Strings.Cl_RowCaption, t.Languages.Count, FolderName(t));
        text.Children.Add(UiKit.Text(caption, "Caption"));
        var item = new ListBoxItem { Content = text, Tag = t };
        AutomationProperties.SetName(item, $"{t.Name}, {caption}");
        var open = new MenuItem { Header = Strings.Cl_Open };
        open.Click += async (_, _) => await _workspace.OpenAsync(t);
        var download = new MenuItem { Header = Strings.Cl_Download };
        download.Click += async (_, _) => await _workspace.DownloadAsync(t);
        var export = new MenuItem { Header = Strings.Cl_Export };
        export.Click += async (_, _) => await _workspace.ExportAsync(t);
        var import = new MenuItem { Header = Strings.Cl_Import };
        import.Click += async (_, _) => await _workspace.ImportAsync(t);
        var details = new MenuItem { Header = Strings.Pn_ShowDetails };
        details.Click += (_, _) => { _workspace.Choose(t); _workspace.ShowDetailsPanel(); };
        item.ContextMenu = new ContextMenu { Items = { open, details, download, export, import } };
        item.ContextMenuOpening += (_, _) =>
        {
            foreach (var m in new[] { open, download, export, import }) m.IsEnabled = !_workspace.IsBusy && !_workspace.Sample;
        };
        return item;
    }

    /// <summary>The folder a termbase is in, as people see it: the root folder is named, not shown by its id.</summary>
    public static string FolderName(CloudTermbase t) =>
        t.FolderName.Length == 0 || t.FolderName == t.FolderId ? Strings.Cl_RootFolder : t.FolderName;

    public void ShowChosen()
    {
        _quiet = true;
        _list.SelectedItem = _list.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Tag is CloudTermbase t && t.Id == _workspace.Current?.Id);
        _quiet = false;
    }
}
