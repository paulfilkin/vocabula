using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;

namespace Vocabula.Ui.Views;

/// <summary>
/// The field list (#83, TDD 4.6), as Glossary Converter shows it: a row for each language and field, by its name in the
/// files, with its field type, content and language; Language… (neutral or regional), Field type…, Content… (with a
/// picklist's values), Ignore on/off, Add…, Delete, Up, Down and Clear the list.  Works on a copy; OK keeps it.
/// </summary>
public sealed class ConvertFieldsWindow : Window
{
    private readonly FieldList _list;
    private readonly ListBox _rows = new() { BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private static readonly double[] Widths = [200, 130, 110, 240];

    public FieldList Result => _list;

    public ConvertFieldsWindow(FieldList list)
    {
        _list = list.Copy();
        Title = Strings.Cvf_Title;
        Width = 980;
        Height = 620;
        MinWidth = 760;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        var header = Row(Strings.Cvf_Name, Strings.Cvf_FieldType, Strings.Cvf_Content, Strings.Cvf_Language, header: true);
        AutomationProperties.SetName(_rows, Strings.Cvf_Title);
        _rows.SetResourceReference(BackgroundProperty, "Surface");
        ScrollViewer.SetHorizontalScrollBarVisibility(_rows, ScrollBarVisibility.Disabled);
        _rows.SelectionChanged += (_, _) => ShowButtons();
        var table = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        table.Children.Add(header);
        table.Children.Add(_rows);
        var tableBox = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = table, ClipToBounds = true };
        tableBox.SetResourceReference(Border.BorderBrushProperty, "Border");

        var buttons = new StackPanel { Width = 190, Margin = new Thickness(14, 0, 0, 0) };
        Button Add(string text, Action click, string? icon = null)
        {
            var b = UiKit.Button("SecondaryButton", text, (_, _) => click(), icon: icon);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.Margin = new Thickness(0, 0, 0, 8);
            buttons.Children.Add(b);
            return b;
        }
        _language = Add(Strings.Cvf_LanguageButton, ChooseLanguage, "Language");
        _type = Add(Strings.Cvf_FieldTypeButton, ChooseType);
        _content = Add(Strings.Cvf_ContentButton, ChooseContent);
        _ignore = Add(Strings.Cvf_Ignore, ToggleIgnore);
        buttons.Children.Add(new Border { Height = 12 });
        Add(Strings.Cvf_Add, AddRow, "Plus");
        _delete = Add(Strings.Cvf_Delete, DeleteRow, "Trash");
        _up = Add(Strings.Cvf_Up, () => MoveRow(-1));
        _down = Add(Strings.Cvf_Down, () => MoveRow(1));
        buttons.Children.Add(new Border { Height = 12 });
        Add(Strings.Cvf_Clear, () =>
        {
            if (_list.Rows.Count == 0) return;
            if (MessageDialog.Show(this, Strings.Cvf_ClearQuestion, Strings.Cvf_Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            _list.Rows.Clear();
            Fill();
        });

        var ok = UiKit.Button("PrimaryButton", Strings.Common_OK, (_, _) => DialogResult = true);
        ok.IsDefault = true;
        ok.MinWidth = 90;
        var cancel = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => DialogResult = false);
        cancel.IsCancel = true;
        cancel.MinWidth = 90;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { ok, cancel } };

        var hint = new TextBlock { Text = Strings.Cvf_Hint, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 10) }.Themed(TextBlock.ForegroundProperty, "Muted");
        var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
        DockPanel.SetDock(hint, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(buttons, Dock.Right);
        root.Children.Add(hint);
        root.Children.Add(footer);
        root.Children.Add(buttons);
        root.Children.Add(tableBox);
        Content = root;
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.Convert + "#languages-and-fields");
        _rows.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Delete) { DeleteRow(); e.Handled = true; } };
        Loaded += (_, _) => { if (_rows.Items.Count > 0) _rows.SelectedIndex = 0; (_rows.SelectedItem as ListBoxItem)?.Focus(); };
        Fill();
    }

    private readonly Button _language, _type, _content, _ignore, _delete, _up, _down;

    private FieldListRow? Selected => (_rows.SelectedItem as ListBoxItem)?.Tag as FieldListRow;

    internal static string KindName(FieldKind kind) => kind switch
    {
        FieldKind.Language => Strings.Cvf_KindLanguage,
        FieldKind.EntryField => Strings.Cvf_KindEntry,
        FieldKind.IndexField => Strings.Cvf_KindIndex,
        FieldKind.TermField => Strings.Cvf_KindTerm,
        _ => Strings.Cvf_KindSub,
    };

    internal static string ContentName(FieldType type) => type switch
    {
        FieldType.Boolean => Strings.FieldType_Boolean,
        FieldType.Date => Strings.FieldType_Date,
        FieldType.Multimedia => Strings.FieldType_Multimedia,
        FieldType.Number => Strings.FieldType_Number,
        FieldType.Picklist => Strings.Def_TypePicklist,
        _ => Strings.FieldType_Text,
    };

    /// <summary>A language code as people read it: English (United Kingdom), or the code when Windows doesn't know it.</summary>
    internal static string LanguageName(string code)
    {
        if (code.Length == 0) return "";
        try { return CultureInfo.GetCultureInfo(code).DisplayName; }
        catch (CultureNotFoundException) { return code; }
    }

    private static Grid Row(string name, string type, string content, string language, bool header = false, bool ignored = false)
    {
        var grid = new Grid { Margin = header ? new Thickness(0) : new Thickness(0, 2, 0, 2) };
        for (var i = 0; i < Widths.Length; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = i == Widths.Length - 1 ? new GridLength(1, GridUnitType.Star) : new GridLength(Widths[i]) });
        var texts = new[] { name, type, content, language };
        for (var i = 0; i < texts.Length; i++)
        {
            var block = new TextBlock { Text = texts[i], TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, header ? 8 : 0, 6, header ? 8 : 0), VerticalAlignment = VerticalAlignment.Center };
            if (header) block.FontWeight = FontWeights.SemiBold;
            if (ignored) { block.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); block.TextDecorations = TextDecorations.Strikethrough; }
            Grid.SetColumn(block, i);
            grid.Children.Add(block);
        }
        if (header) grid.SetResourceReference(Panel.BackgroundProperty, "SurfaceAlt");
        return grid;
    }

    private void Fill(FieldListRow? select = null)
    {
        var was = select ?? Selected;
        _rows.Items.Clear();
        foreach (var r in _list.Rows)
        {
            var kind = KindName(r.Kind);
            var content = r.Kind == FieldKind.Language ? "" : ContentName(r.Content);
            var language = r.Kind == FieldKind.Language ? LanguageName(r.Language) : "";
            var item = new ListBoxItem { Content = Row(LanguageManager.Data(r.Name), kind, content, language, ignored: r.Ignore), Tag = r, Padding = new Thickness(0, 4, 0, 4) };
            var spoken = string.Join(", ", new[] { r.Name, kind, content, language }.Where(t => t.Length > 0));
            AutomationProperties.SetName(item, r.Ignore ? string.Format(CultureInfo.CurrentCulture, Strings.Cvf_IgnoredName, spoken) : spoken);
            _rows.Items.Add(item);
        }
        _rows.SelectedItem = _rows.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Tag == was);
        ShowButtons();
    }

    private void ShowButtons()
    {
        var row = Selected;
        foreach (var b in new[] { _language, _type, _ignore, _delete }) b.IsEnabled = row is not null;
        _content.IsEnabled = row is { Kind: not FieldKind.Language };
        var at = row is null ? -1 : _list.Rows.IndexOf(row);
        _up.IsEnabled = at > 0;
        _down.IsEnabled = at >= 0 && at < _list.Rows.Count - 1;
    }

    private void Refocus()
    {
        if (_rows.SelectedItem is ListBoxItem item) item.Focus();
    }

    // ---- the buttons ----

    private void ToggleIgnore()
    {
        if (Selected is not { } row) return;
        row.Ignore = !row.Ignore;
        Fill(row);
        Refocus();
    }

    private void DeleteRow()
    {
        if (Selected is not { } row) return;
        var at = _list.Rows.IndexOf(row);
        _list.Rows.Remove(row);
        Fill(_list.Rows.Count == 0 ? null : _list.Rows[Math.Min(at, _list.Rows.Count - 1)]);
        Refocus();
    }

    private void MoveRow(int by)
    {
        if (Selected is not { } row) return;
        var at = _list.Rows.IndexOf(row);
        var to = at + by;
        if (to < 0 || to >= _list.Rows.Count) return;
        _list.Rows.RemoveAt(at);
        _list.Rows.Insert(to, row);
        Fill(row);
        Refocus();
    }

    private void ChooseType()
    {
        if (Selected is not { } row) return;
        if (AskKind(row.Kind) is not { } kind) return;
        row.Kind = kind;
        Fill(row);
        Refocus();
    }

    private void ChooseLanguage()
    {
        if (Selected is not { } row) return;
        if (AskLanguage(row.Language) is not { } code) return;
        row.Kind = FieldKind.Language;
        row.Language = code;
        Fill(row);
        Refocus();
    }

    private void ChooseContent()
    {
        if (Selected is not { Kind: not FieldKind.Language } row) return;
        if (AskContent(row.Content, row.Picklist) is not { } chosen) return;
        row.Content = chosen.Type;
        row.Picklist = chosen.Values;
        Fill(row);
        Refocus();
    }

    private void AddRow()
    {
        var name = new TextBox();
        AutomationProperties.SetName(name, Strings.Cvf_AddName);
        var (panel, chosen) = KindChoices(FieldKind.TermField);
        var body = new StackPanel { Children = { Label(Strings.Cvf_AddName), name, Label(Strings.Cvf_AskType, 12), panel } };
        if (!Ask(Strings.Cvf_Add.TrimEnd('…'), body, name, () => name.Text.Trim().Length > 0)) return;
        var row = new FieldListRow { Name = name.Text.Trim(), Kind = chosen() };
        _list.Rows.Add(row);
        Fill(row);
        Refocus();
        if (row.Kind == FieldKind.Language) ChooseLanguage();
    }

    // ---- the small dialogs ----

    private static TextBlock Label(string text, double above = 0) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 6) };

    /// <summary>A small dialog over this window: the content, OK (when <paramref name="valid"/>) and Cancel.  True for OK.</summary>
    private bool Ask(string title, FrameworkElement body, IInputElement? focus = null, Func<bool>? valid = null)
    {
        var dialog = new Window
        {
            Title = title,
            Owner = this,
            SizeToContent = SizeToContent.WidthAndHeight,
            MinWidth = 380,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            FontFamily = FontFamily,
            FontSize = 13,
        };
        dialog.Themed(BackgroundProperty, "Surface");
        dialog.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(dialog);
        LanguageManager.Prepare(dialog);
        var ok = UiKit.Button("PrimaryButton", Strings.Common_OK, (_, _) => { if (valid?.Invoke() != false) dialog.DialogResult = true; });
        ok.IsDefault = true;
        ok.MinWidth = 90;
        var cancel = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => dialog.DialogResult = false);
        cancel.IsCancel = true;
        cancel.MinWidth = 90;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { ok, cancel } };
        dialog.Content = new StackPanel { Margin = new Thickness(20, 16, 20, 16), Children = { body, footer } };
        Zoom.Prepare(dialog);
        dialog.Loaded += (_, _) => (focus ?? ok).Focus();
        return dialog.ShowDialog() == true;
    }

    private static (FrameworkElement Panel, Func<FieldKind> Chosen) KindChoices(FieldKind current)
    {
        var panel = new StackPanel();
        var group = "kind" + Guid.NewGuid().ToString("N");
        var buttons = new List<(RadioButton, FieldKind)>();
        foreach (var kind in Enum.GetValues<FieldKind>())
        {
            var radio = new RadioButton { Content = KindName(kind), GroupName = group, IsChecked = kind == current, Margin = new Thickness(0, 3, 0, 3) };
            panel.Children.Add(radio);
            buttons.Add((radio, kind));
        }
        return (panel, () => buttons.FirstOrDefault(b => b.Item1.IsChecked == true).Item2);
    }

    private FieldKind? AskKind(FieldKind current)
    {
        var (panel, chosen) = KindChoices(current);
        var body = new StackPanel { Children = { Label(Strings.Cvf_AskType), panel } };
        return Ask(Strings.Cvf_FieldTypeButton.TrimEnd('…'), body) ? chosen() : null;
    }

    private (FieldType Type, List<string> Values)? AskContent(FieldType current, List<string> values)
    {
        var panel = new StackPanel();
        var group = "content" + Guid.NewGuid().ToString("N");
        var picklist = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Height = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = string.Join("\r\n", values) };
        AutomationProperties.SetName(picklist, Strings.Cvf_PicklistValues);
        var picklistLabel = Label(Strings.Cvf_PicklistValues, 10);
        var choices = new List<(RadioButton, FieldType)>();
        foreach (var option in new[] { FieldType.Boolean, FieldType.Date, FieldType.Multimedia, FieldType.Number, FieldType.Picklist, FieldType.Text })
        {
            var radio = new RadioButton { Content = ContentName(option), GroupName = group, IsChecked = option == current, Margin = new Thickness(0, 3, 0, 3) };
            radio.Checked += (_, _) => picklist.IsEnabled = picklistLabel.IsEnabled = option == FieldType.Picklist;
            panel.Children.Add(radio);
            choices.Add((radio, option));
        }
        picklist.IsEnabled = picklistLabel.IsEnabled = current == FieldType.Picklist;
        var body = new StackPanel { Children = { Label(Strings.Cvf_AskContent), panel, picklistLabel, picklist } };
        if (!Ask(Strings.Cvf_ContentButton.TrimEnd('…'), body)) return null;
        var type = choices.FirstOrDefault(c => c.Item1.IsChecked == true).Item2;
        var list = type == FieldType.Picklist
            ? picklist.Text.Split('\n').Select(v => v.Trim()).Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).ToList()
            : [];
        return (type, list);
    }

    /// <summary>Languages to choose from: every language Windows knows, neutral (English) and regional (English (Ireland)), by name.</summary>
    private static readonly Lazy<List<CultureInfo>> Cultures = new(() =>
        CultureInfo.GetCultures(CultureTypes.NeutralCultures | CultureTypes.SpecificCultures)
            .Where(c => c.Name.Length > 0)
            .OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList());

    private string? AskLanguage(string current)
    {
        var search = new TextBox();
        AutomationProperties.SetName(search, Strings.Cvf_LanguageSearch);
        var list = new ListBox { Height = 300, Width = 380 };
        AutomationProperties.SetName(list, Strings.Cvf_LanguageButton.TrimEnd('…'));
        void Show()
        {
            var text = search.Text.Trim();
            list.Items.Clear();
            foreach (var c in Cultures.Value.Where(c => text.Length == 0 || c.DisplayName.Contains(text, StringComparison.CurrentCultureIgnoreCase) || c.Name.Contains(text, StringComparison.OrdinalIgnoreCase)))
            {
                var label = string.Format(CultureInfo.CurrentCulture, Strings.Cvf_LanguageItem, c.DisplayName, c.Name);
                var item = new ListBoxItem { Content = label, Tag = c.Name };
                AutomationProperties.SetName(item, label);
                list.Items.Add(item);
                if (string.Equals(c.Name, current, StringComparison.OrdinalIgnoreCase)) list.SelectedItem = item;
            }
            if (list.SelectedItem is ListBoxItem chosen) list.ScrollIntoView(chosen);
        }
        search.TextChanged += (_, _) => Show();
        Show();
        var body = new StackPanel { Children = { Label(Strings.Cvf_AskLanguage), Label(Strings.Cvf_LanguageSearch), search, new Border { Height = 8 }, list } };
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem is not null) Window.GetWindow(list)!.DialogResult = true; };
        return Ask(Strings.Cvf_LanguageButton.TrimEnd('…'), body, search, () => list.SelectedItem is not null)
            ? (list.SelectedItem as ListBoxItem)?.Tag as string
            : null;
    }
}
