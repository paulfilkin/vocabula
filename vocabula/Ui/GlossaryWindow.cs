using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>The glossary document's layouts, kept by name, the one used last, and whether a saved document opens (#18).</summary>
public sealed class GlossarySettings
{
    public List<GlossaryLayout> Layouts { get; set; } = [];
    public string Current { get; set; } = "";
    public bool OpenAfterSaving { get; set; } = true;
}

/// <summary>
/// Glossary document (#18): a Word document made from a termbase, or a filter's entries, for a customer.  The choices
/// are on the left in sections (the layout, the cover, the content, the arrangement and the formatting), a preview of
/// the cover and the first entries on the right, drawn again a moment after each change.  Layouts are saved by name in
/// the settings; Save .docx… writes the document (<see cref="GlossaryDocx"/>) and opens it.
/// </summary>
public sealed class GlossaryWindow : Window
{
    private const int PreviewEntries = 30;
    private readonly OpenTermbase _open;
    private readonly AppSettings _settings;
    private readonly string? _filterSource, _filterTarget;
    private TtbTermbase Tb => _open.Termbase;
    private GlossaryLayout _layout;
    private bool _filling;

    private readonly ComboBox _layouts = new();
    private readonly TextBox _name = new();
    private readonly CheckBox _cover = new() { Content = Strings.Gls_Cover };
    private readonly TextBox _title = new(), _subtitle = new(), _customer = new(), _preparedBy = new(), _date = new(), _version = new(), _logo = new();
    private readonly TextBox _introduction = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 64 };
    private readonly ComboBox _entries = new(), _sort = new(), _forbidden = new(), _arrangement = new();
    private readonly StackPanel _languages = new(), _fields = new();
    private readonly CheckBox _pictures = new() { Content = Strings.Gls_Pictures };
    private readonly CheckBox _letters = new() { Content = Strings.Gls_Letters }, _letterPage = new() { Content = Strings.Gls_LetterPage }, _contents = new() { Content = Strings.Gls_Contents };
    private readonly ComboBox _pageSize = new(), _margins = new(), _font = new() { IsEditable = true }, _fontSize = new(), _termSize = new(), _colour = new();
    private readonly CheckBox _landscape = new() { Content = Strings.Gls_Landscape }, _header = new() { Content = Strings.Gls_Header }, _pageNumbers = new() { Content = Strings.Gls_PageNumbers };
    private readonly CheckBox _openAfter = new() { Content = Strings.Gls_OpenAfter, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly FlowDocumentScrollViewer _preview = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsToolBarVisible = false, BorderThickness = new Thickness(1) };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly DispatcherTimer _redraw = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly Button _save;
    private CancellationTokenSource? _drawing;

    public GlossaryWindow(OpenTermbase open, AppSettings settings, string? source, string? target)
    {
        _open = open;
        _settings = settings;
        _filterSource = source;
        _filterTarget = target;
        _layout = (settings.Glossary.Layouts.FirstOrDefault(l => l.Name == settings.Glossary.Current) ?? NewLayout()).Clone();
        Title = string.Format(CultureInfo.CurrentCulture, Strings.Gls_Title, LanguageManager.Data(open.Summary.Name));
        Width = 1240;
        Height = 820;
        MinWidth = 900;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        // The layout.
        Section(left, Strings.Gls_SectionLayout);
        Field(left, Strings.Gls_Layout, _layouts);
        Field(left, Strings.Gls_LayoutName, _name);
        var layoutButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var saveLayout = UiKit.Button("SecondaryButton", Strings.Gls_SaveLayout, (_, _) => SaveLayout(), icon: "Check");
        var deleteLayout = UiKit.Button("GhostButton", Strings.Gls_DeleteLayout, (_, _) => DeleteLayout(), icon: "Trash");
        saveLayout.Margin = new Thickness(0, 0, 8, 0);
        layoutButtons.Children.Add(saveLayout);
        layoutButtons.Children.Add(deleteLayout);
        left.Children.Add(layoutButtons);

        // The cover.
        Section(left, Strings.Gls_SectionCover);
        left.Children.Add(_cover);
        Field(left, Strings.Gls_DocTitle, _title);
        Field(left, Strings.Gls_Subtitle, _subtitle);
        Field(left, Strings.Gls_Customer, _customer);
        Field(left, Strings.Gls_PreparedByField, _preparedBy);
        Field(left, Strings.Gls_Date, _date);
        Field(left, Strings.Gls_VersionField, _version);
        var logoRow = new DockPanel();
        var browse = UiKit.Button("SecondaryButton", Strings.Gls_Browse, (_, _) => ChooseLogo());
        browse.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(browse, Dock.Right);
        logoRow.Children.Add(browse);
        _logo.FlowDirection = FlowDirection.LeftToRight;
        logoRow.Children.Add(_logo);
        FieldOf(left, Strings.Gls_Logo, logoRow, _logo);
        Field(left, Strings.Gls_Introduction, _introduction);

        // The content.
        Section(left, Strings.Gls_SectionContent);
        _entries.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Exp_All, Tb.EntryCount.ToString("N0", CultureInfo.CurrentCulture)), Tag = null });
        foreach (var f in Tb.Filters().Where(f => f.CanRun))
            _entries.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Exp_Filter, LanguageManager.Data(f.Name)), Tag = f });
        _entries.SelectedIndex = 0;
        Field(left, Strings.Gls_Entries, _entries);
        foreach (var l in Tb.Indexes) _sort.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(l.Name), Tag = l.Name });
        Field(left, Strings.Gls_SortBy, _sort);
        var languagesLabel = UiKit.Text(Strings.Gls_Languages, "SectionLabel");
        languagesLabel.Margin = new Thickness(0, 8, 0, 4);
        left.Children.Add(languagesLabel);
        left.Children.Add(_languages);
        var fieldsLabel = UiKit.Text(Strings.Gls_Fields, "SectionLabel");
        fieldsLabel.Margin = new Thickness(0, 8, 0, 4);
        left.Children.Add(fieldsLabel);
        left.Children.Add(_fields);
        _pictures.Margin = new Thickness(0, 6, 0, 0);
        left.Children.Add(_pictures);
        foreach (var (value, label) in new[] { (GlossaryForbidden.Mark, Strings.Gls_ForbiddenMark), (GlossaryForbidden.Show, Strings.Gls_ForbiddenShow), (GlossaryForbidden.Leave, Strings.Gls_ForbiddenLeave) })
            _forbidden.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        Field(left, Strings.Gls_Forbidden, _forbidden);

        // The arrangement.
        Section(left, Strings.Gls_SectionArrangement);
        _arrangement.Items.Add(new ComboBoxItem { Content = Strings.Gls_Dictionary, Tag = GlossaryArrangement.Dictionary });
        _arrangement.Items.Add(new ComboBoxItem { Content = Strings.Gls_Table, Tag = GlossaryArrangement.Table });
        Field(left, Strings.Gls_Arrangement, _arrangement);
        foreach (var c in new[] { _letters, _letterPage, _contents }) { c.Margin = new Thickness(0, 6, 0, 0); left.Children.Add(c); }

        // The formatting.
        Section(left, Strings.Gls_SectionFormat);
        _pageSize.Items.Add(new ComboBoxItem { Content = "A4", Tag = "A4" });
        _pageSize.Items.Add(new ComboBoxItem { Content = Strings.Gls_Letter, Tag = "Letter" });
        Field(left, Strings.Gls_PageSize, _pageSize);
        _landscape.Margin = new Thickness(0, 6, 0, 0);
        left.Children.Add(_landscape);
        foreach (var m in new[] { 1.27, 2.0, 2.54, 3.0 })
            _margins.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Gls_MarginValue, m), Tag = m });
        Field(left, Strings.Gls_Margins, _margins);
        foreach (var family in Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().Order(StringComparer.CurrentCultureIgnoreCase))
            _font.Items.Add(family);
        Field(left, Strings.Gls_Font, _font);
        foreach (var s in new[] { 8, 9, 10, 10.5, 11, 12, 14 }) _fontSize.Items.Add(new ComboBoxItem { Content = s.ToString(CultureInfo.CurrentCulture), Tag = s });
        Field(left, Strings.Gls_FontSize, _fontSize);
        foreach (var s in new[] { 10, 11, 12, 13, 14, 16, 18 }) _termSize.Items.Add(new ComboBoxItem { Content = s.ToString(CultureInfo.CurrentCulture), Tag = (double)s });
        Field(left, Strings.Gls_TermSize, _termSize);
        foreach (var (hex, label) in new[] { ("#1F4E79", Strings.Gls_ColourBlue), ("#1E6B5C", Strings.Gls_ColourTeal), ("#C25B12", Strings.Gls_ColourOrange), ("#7A1F3D", Strings.Gls_ColourRed), ("#404040", Strings.Gls_ColourGrey), ("#000000", Strings.Gls_ColourBlack) })
            _colour.Items.Add(new ComboBoxItem { Content = label, Tag = hex });
        Field(left, Strings.Gls_Colour, _colour);
        foreach (var c in new[] { _header, _pageNumbers }) { c.Margin = new Thickness(0, 6, 0, 0); left.Children.Add(c); }

        _layouts.SelectionChanged += (_, _) =>
        {
            if (_filling || (_layouts.SelectedItem as ComboBoxItem)?.Tag is not GlossaryLayout chosen) return;
            _layout = chosen.Clone();
            Fill();
        };
        // Every other choice: read into the layout, and the preview drawn again.
        foreach (var box in new[] { _title, _subtitle, _customer, _preparedBy, _date, _version, _logo, _introduction, _name })
            box.TextChanged += (_, _) => Changed();
        foreach (var combo in new[] { _entries, _sort, _forbidden, _arrangement, _pageSize, _margins, _fontSize, _termSize, _colour })
            combo.SelectionChanged += (_, _) => Changed();
        _font.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Changed()));
        _font.SelectionChanged += (_, _) => Changed();
        foreach (var check in new[] { _cover, _pictures, _letters, _letterPage, _contents, _landscape, _header, _pageNumbers })
        {
            check.Checked += (_, _) => Changed();
            check.Unchecked += (_, _) => Changed();
        }
        _redraw.Tick += async (_, _) => { _redraw.Stop(); await DrawPreview(); };

        var leftScroll = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        _preview.SetResourceReference(BorderBrushProperty, "Border");
        AutomationProperties.SetName(_preview, Strings.Gls_Preview);
        var previewLabel = UiKit.Text(Strings.Gls_Preview, "SectionLabel");
        previewLabel.Margin = new Thickness(0, 0, 0, 6);
        var right = new DockPanel();
        DockPanel.SetDock(previewLabel, Dock.Top);
        right.Children.Add(previewLabel);
        right.Children.Add(_preview);
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.Children.Add(leftScroll);
        Grid.SetColumn(right, 1);
        columns.Children.Add(right);

        _save = UiKit.Button("PrimaryButton", Strings.Gls_Save, async (_, _) => await Save(), icon: "Upload");
        _openAfter.IsChecked = settings.Glossary.OpenAfterSaving;
        var close = UiKit.Button("SecondaryButton", Strings.Batch_Close, (_, _) => Close());
        close.IsCancel = true;
        close.MinWidth = 90;
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        DockPanel.SetDock(_save, Dock.Left);
        footer.Children.Add(_save);
        DockPanel.SetDock(_openAfter, Dock.Left);
        footer.Children.Add(_openAfter);
        footer.Children.Add(_status);

        var heading = UiKit.Text(Strings.Gls_Heading, "H3");
        heading.Margin = new Thickness(0, 0, 0, 6);
        var head = new StackPanel { Children = { heading, new TextBlock { Text = Strings.Gls_Caption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) } } };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(footer);
        root.Children.Add(columns);
        var frame = new Border { Padding = new Thickness(20, 16, 20, 16), Child = root };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Content = frame;
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.Glossary);
        Closing += (_, _) => { _drawing?.Cancel(); _settings.Glossary.OpenAfterSaving = _openAfter.IsChecked == true; };

        FillLayouts();
        Fill();
        Loaded += async (_, _) => await DrawPreview();
    }

    /// <summary>A layout for a termbase with nothing saved: its name as the title, its definition field (if any) shown.</summary>
    private GlossaryLayout NewLayout()
    {
        var layout = new GlossaryLayout { Name = Strings.Gls_NewLayoutName, Title = _open.Summary.Name };
        if (Tb.Definition.Fields.FirstOrDefault(f => DataCategories.OfField(f.Name) == DataCategories.Definition) is { } def)
            layout.Fields.Add(new GlossaryField { Name = def.Name, Level = Placements().FirstOrDefault(p => p.Name == def.Name).Level, Label = def.Name });
        return layout;
    }

    private static void Section(Panel panel, string text)
    {
        var heading = UiKit.Text(text, "H3");
        heading.Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 18, 0, 2);
        panel.Children.Add(heading);
    }

    private static void Field(Panel panel, string label, Control control) => FieldOf(panel, label, control, control);

    private static void FieldOf(Panel panel, string label, FrameworkElement shown, Control named)
    {
        var text = UiKit.Text(label, "SectionLabel");
        text.Margin = new Thickness(0, 8, 0, 4);
        panel.Children.Add(text);
        AutomationProperties.SetName(named, label);
        panel.Children.Add(shown);
    }

    /// <summary>Where the termbase's fields are placed: each field at each level of the entry structure.</summary>
    private List<(string Name, GlossaryFieldLevel Level)> Placements()
    {
        var def = Tb.Definition;
        var list = new List<(string, GlossaryFieldLevel)>();
        void Add(StructureNode? level, GlossaryFieldLevel at)
        {
            foreach (var c in level?.Children.Where(c => c.Level == StructureLevel.Field) ?? [])
                if (def.Field(c.Name) is not null && !list.Contains((c.Name, at))) list.Add((c.Name, at));
        }
        Add(def.Structure, GlossaryFieldLevel.Entry);
        Add(def.IndexLevel, GlossaryFieldLevel.Language);
        Add(def.TermLevel, GlossaryFieldLevel.Term);
        return list;
    }

    // ---- filling the controls from the layout, and reading them back ----

    private void FillLayouts()
    {
        _filling = true;
        _layouts.Items.Clear();
        foreach (var l in _settings.Glossary.Layouts.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase))
            _layouts.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(l.Name), Tag = l });
        _layouts.SelectedItem = _layouts.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((GlossaryLayout)i.Tag).Name == _layout.Name);
        _layouts.IsEnabled = _layouts.Items.Count > 0;
        _filling = false;
    }

    private void Fill()
    {
        _filling = true;
        var l = _layout;
        _name.Text = l.Name;
        _cover.IsChecked = l.Cover;
        _title.Text = l.Title;
        _subtitle.Text = l.Subtitle;
        _customer.Text = l.Customer;
        _preparedBy.Text = l.PreparedBy;
        _date.Text = l.Date;
        _version.Text = l.Version;
        _logo.Text = l.Logo;
        _introduction.Text = l.Introduction;
        static void Choose(ComboBox box, object? tag) =>
            box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, tag)) ?? (box.Items.Count > 0 ? box.Items[0] : null);
        Choose(_sort, Tb.Indexes.FirstOrDefault(i => string.Equals(i.Name, l.SortLanguage, StringComparison.OrdinalIgnoreCase))?.Name
            ?? l.Languages.FirstOrDefault(n => Tb.Indexes.Any(i => i.Name == n)));
        _languages.Children.Clear();
        foreach (var index in Tb.Indexes)
        {
            var box = new CheckBox { Content = LanguageManager.Data(index.Name), Tag = index.Name, Margin = new Thickness(0, 2, 0, 2),
                IsChecked = l.Languages.Count == 0 || l.Languages.Contains(index.Name, StringComparer.OrdinalIgnoreCase) };
            box.Checked += (_, _) => Changed();
            box.Unchecked += (_, _) => Changed();
            _languages.Children.Add(box);
        }
        _fields.Children.Clear();
        var placements = Placements();
        if (placements.Count == 0) _fields.Children.Add(new TextBlock { Text = Strings.Gls_NoFields, TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Muted"));
        foreach (var (name, level) in placements)
        {
            var chosen = l.Fields.FirstOrDefault(f => f.Name == name && f.Level == level);
            var levelText = level switch { GlossaryFieldLevel.Entry => Strings.Gls_LevelEntry, GlossaryFieldLevel.Language => Strings.Gls_LevelLanguage, _ => Strings.Gls_LevelTerm };
            var check = new CheckBox { Content = $"{LanguageManager.Data(name)} ({levelText})", IsChecked = chosen is not null, Tag = (name, level), VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBox { Text = chosen?.Label ?? name, Width = 150, Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetName(label, string.Format(CultureInfo.CurrentCulture, Strings.Gls_FieldLabel, name));
            label.ToolTip = Strings.Gls_FieldLabelTip;
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            DockPanel.SetDock(label, Dock.Right);
            row.Children.Add(label);
            row.Children.Add(check);
            check.Checked += (_, _) => Changed();
            check.Unchecked += (_, _) => Changed();
            label.TextChanged += (_, _) => Changed();
            _fields.Children.Add(row);
        }
        _pictures.IsChecked = l.Pictures;
        Choose(_forbidden, l.Forbidden);
        Choose(_arrangement, l.Arrangement);
        _letters.IsChecked = l.LetterHeadings;
        _letterPage.IsChecked = l.LetterNewPage;
        _contents.IsChecked = l.Contents;
        Choose(_pageSize, string.Equals(l.PageSize, "Letter", StringComparison.OrdinalIgnoreCase) ? "Letter" : "A4");
        _landscape.IsChecked = l.Landscape;
        Choose(_margins, new[] { 1.27, 2.0, 2.54, 3.0 }.OrderBy(m => Math.Abs(m - l.MarginCm)).First());
        _font.Text = l.Font;
        Choose(_fontSize, new[] { 8, 9, 10, 10.5, 11, 12, 14 }.OrderBy(s => Math.Abs(s - l.FontSize)).First());
        Choose(_termSize, new[] { 10.0, 11, 12, 13, 14, 16, 18 }.OrderBy(s => Math.Abs(s - l.TermSize)).First());
        Choose(_colour, l.Colour.ToUpperInvariant());
        if (_colour.SelectedItem is null && _colour.Items.Count > 0) _colour.SelectedIndex = 0;
        _header.IsChecked = l.Header;
        _pageNumbers.IsChecked = l.PageNumbers;
        _filling = false;
        Changed();
    }

    /// <summary>A choice changed: read into the layout, and the preview drawn again in a moment.</summary>
    private void Changed()
    {
        if (_filling) return;
        Read();
        _redraw.Stop();
        _redraw.Start();
    }

    private void Read()
    {
        var l = _layout;
        l.Name = _name.Text.Trim();
        l.Cover = _cover.IsChecked == true;
        l.Title = _title.Text;
        l.Subtitle = _subtitle.Text;
        l.Customer = _customer.Text;
        l.PreparedBy = _preparedBy.Text;
        l.Date = _date.Text;
        l.Version = _version.Text;
        l.Logo = _logo.Text.Trim();
        l.Introduction = _introduction.Text;
        l.SortLanguage = (_sort.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        var checkedLanguages = _languages.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
        l.Languages = checkedLanguages.Count == _languages.Children.Count ? []
            : [.. checkedLanguages.Where(n => n == l.SortLanguage), .. checkedLanguages.Where(n => n != l.SortLanguage)];
        l.Fields = _fields.Children.OfType<DockPanel>()
            .Select(r => (Check: r.Children.OfType<CheckBox>().First(), Label: r.Children.OfType<TextBox>().First()))
            .Where(x => x.Check.IsChecked == true && x.Check.Tag is (string, GlossaryFieldLevel))
            .Select(x => { var (name, level) = ((string, GlossaryFieldLevel))x.Check.Tag; return new GlossaryField { Name = name, Level = level, Label = x.Label.Text.Trim() }; })
            .ToList();
        l.Pictures = _pictures.IsChecked == true;
        l.Forbidden = (_forbidden.SelectedItem as ComboBoxItem)?.Tag is GlossaryForbidden f ? f : GlossaryForbidden.Mark;
        l.Arrangement = (_arrangement.SelectedItem as ComboBoxItem)?.Tag is GlossaryArrangement a ? a : GlossaryArrangement.Dictionary;
        l.LetterHeadings = _letters.IsChecked == true;
        l.LetterNewPage = _letterPage.IsChecked == true;
        l.Contents = _contents.IsChecked == true;
        l.PageSize = (_pageSize.SelectedItem as ComboBoxItem)?.Tag as string ?? "A4";
        l.Landscape = _landscape.IsChecked == true;
        l.MarginCm = (_margins.SelectedItem as ComboBoxItem)?.Tag as double? ?? 2.0;
        l.Font = _font.Text.Trim().Length > 0 ? _font.Text.Trim() : "Calibri";
        l.FontSize = (_fontSize.SelectedItem as ComboBoxItem)?.Tag switch { int i => i, double d => d, _ => 10 };
        l.TermSize = (_termSize.SelectedItem as ComboBoxItem)?.Tag as double? ?? 12;
        l.Colour = (_colour.SelectedItem as ComboBoxItem)?.Tag as string ?? "#1F4E79";
        l.Header = _header.IsChecked == true;
        l.PageNumbers = _pageNumbers.IsChecked == true;
        _letterPage.IsEnabled = l.LetterHeadings;
    }

    // ---- layouts ----

    private void SaveLayout()
    {
        Read();
        if (_layout.Name.Length == 0) _layout.Name = Strings.Gls_NewLayoutName;
        _settings.Glossary.Layouts.RemoveAll(l => string.Equals(l.Name, _layout.Name, StringComparison.CurrentCultureIgnoreCase));
        _settings.Glossary.Layouts.Add(_layout.Clone());
        _settings.Glossary.Current = _layout.Name;
        _settings.Save();
        FillLayouts();
        _status.Text = string.Format(CultureInfo.CurrentCulture, Strings.Gls_LayoutSaved, LanguageManager.Data(_layout.Name));
    }

    private void DeleteLayout()
    {
        if (_settings.Glossary.Layouts.FirstOrDefault(l => l.Name == _layout.Name) is not { } saved) return;
        if (MessageDialog.Show(this, string.Format(CultureInfo.CurrentCulture, Strings.Gls_DeleteQuestion, LanguageManager.Data(saved.Name)), Strings.App_Name,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        _settings.Glossary.Layouts.Remove(saved);
        _settings.Glossary.Current = "";
        _settings.Save();
        FillLayouts();
    }

    private void ChooseLogo()
    {
        var dialog = new OpenFileDialog { Title = Strings.Gls_LogoTitle, Filter = Strings.Gls_LogoFilter, CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) _logo.Text = dialog.FileName;
    }

    private byte[]? Logo()
    {
        try { return _layout.Cover && _layout.Logo.Length > 0 && File.Exists(_layout.Logo) ? File.ReadAllBytes(_layout.Logo) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The filter chosen for the entries (read on the interface thread), and its entries (worked out anywhere).</summary>
    private TermbaseFilter? ChosenFilter => (_entries.SelectedItem as ComboBoxItem)?.Tag as TermbaseFilter;

    private IReadOnlySet<int>? Among(TermbaseFilter? filter, CancellationToken cancel) =>
        filter is null ? null : Tb.FilterEntries(filter.Conditions, _filterSource, _filterTarget, cancel);

    private GlossaryWords Words() => new(Strings.Gls_WordContents, Strings.Gls_WordPage, Strings.Gls_WordPreparedFor, Strings.Gls_WordPreparedBy,
        Strings.Gls_WordVersion, Strings.Gls_WordForbidden);

    // ---- the preview ----

    /// <summary>The cover and the first entries, drawn as the document lays them out (fonts, sizes, colour, arrangement).</summary>
    internal async Task DrawPreview()
    {
        _drawing?.Cancel();
        var cancel = _drawing = new CancellationTokenSource();
        var layout = _layout.Clone();
        var filter = ChosenFilter;
        GlossaryContent content;
        try
        {
            content = await Task.Run(() => GlossaryContent.Build(Tb, layout, Among(filter, cancel.Token), PreviewEntries, cancel.Token), cancel.Token);
        }
        catch (OperationCanceledException) { return; }
        if (cancel.IsCancellationRequested) return;
        _preview.Document = Preview(layout, content);
    }

    private FlowDocument Preview(GlossaryLayout layout, GlossaryContent content)
    {
        var words = Words();
        var colour = new SolidColorBrush((Color)ColorConverter.ConvertFromString(layout.Colour.Length == 7 ? layout.Colour : "#1F4E79"));
        var font = new FontFamily(layout.Font + ", Segoe UI");
        double Pt(double points) => points * 96 / 72;
        var doc = new FlowDocument { FontFamily = font, FontSize = Pt(layout.FontSize), PagePadding = new Thickness(36), ColumnWidth = double.PositiveInfinity, TextAlignment = TextAlignment.Left };
        doc.SetResourceReference(FlowDocument.BackgroundProperty, "Surface");
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "Ink");
        Paragraph Para(string text, double size, bool bold = false, Brush? brush = null, double after = 4, CultureInfo? culture = null)
        {
            var p = new Paragraph(new Run(text)) { FontSize = Pt(size), Margin = new Thickness(0, 0, 0, after) };
            if (bold) p.FontWeight = FontWeights.Bold;
            if (brush is not null) p.Foreground = brush;
            if (culture?.TextInfo.IsRightToLeft == true) p.FlowDirection = FlowDirection.RightToLeft;
            return p;
        }
        if (layout.Cover)
        {
            if (Logo() is { } logo && Image(logo) is { } image) doc.Blocks.Add(new BlockUIContainer(new System.Windows.Controls.Image { Source = image, MaxWidth = 220, HorizontalAlignment = HorizontalAlignment.Left }));
            if (layout.Title.Trim().Length > 0) doc.Blocks.Add(Para(layout.Title.Trim(), layout.FontSize * 3, true, colour, 8));
            if (layout.Subtitle.Trim().Length > 0) doc.Blocks.Add(Para(layout.Subtitle.Trim(), layout.FontSize * 1.6, after: 20));
            void Line(string format, string value) { if (value.Trim().Length > 0) doc.Blocks.Add(Para(string.Format(CultureInfo.CurrentCulture, format, value.Trim()), layout.FontSize * 1.2)); }
            Line(words.PreparedFor, layout.Customer);
            Line(words.PreparedBy, layout.PreparedBy);
            doc.Blocks.Add(Para(layout.Date.Trim().Length > 0 ? layout.Date.Trim() : DateTime.Now.ToString("D", CultureInfo.CurrentCulture), layout.FontSize * 1.2));
            Line(words.Version, layout.Version);
            foreach (var paragraph in layout.Introduction.Replace("\r\n", "\n").Split("\n\n").Where(p => p.Trim().Length > 0))
                doc.Blocks.Add(Para(paragraph.Trim(), layout.FontSize, after: 6));
            doc.Blocks.Add(new BlockUIContainer(new Separator { Margin = new Thickness(0, 16, 0, 16) }));
        }
        if (layout.Contents) doc.Blocks.Add(Para(words.Contents, layout.FontSize * 2, true, colour, 12));
        string? letter = null;
        foreach (var e in content.Entries)
        {
            if (layout.LetterHeadings && e.Letter != letter)
            {
                letter = e.Letter;
                var heading = Para(letter, layout.FontSize * 2, true, colour, 6);
                heading.BorderBrush = colour;
                heading.BorderThickness = new Thickness(0, 0, 0, 1);
                heading.Margin = new Thickness(0, 12, 0, 6);
                doc.Blocks.Add(heading);
            }
            if (layout.Arrangement == GlossaryArrangement.Table) doc.Blocks.Add(TableRow(e, content));
            else Dictionary(doc, e, content, layout, colour, Para);
        }
        if (content.Entries.Count == PreviewEntries)
        {
            var more = Para(Strings.Gls_PreviewMore, layout.FontSize);
            more.SetResourceReference(TextElement.ForegroundProperty, "Muted");
            doc.Blocks.Add(more);
        }
        if (content.Entries.Count == 0) doc.Blocks.Add(Para(Strings.Gls_PreviewNone, layout.FontSize));
        return doc;
    }

    /// <summary>A label or mark in the muted colour.</summary>
    private static Inline Muted(string text)
    {
        var italic = new Italic(new Run(text));
        italic.SetResourceReference(TextElement.ForegroundProperty, "Muted");
        return italic;
    }

    private void Dictionary(FlowDocument doc, GlossaryEntry e, GlossaryContent content, GlossaryLayout layout, Brush colour,
        Func<string, double, bool, Brush?, double, CultureInfo?, Paragraph> para)
    {
        var words = Words();
        var sort = e.Languages.FirstOrDefault(l => l.Name == content.SortLanguage);
        var head = para(e.Heading, layout.TermSize, true, colour, 2, sort?.Culture);
        head.Margin = new Thickness(0, 10, 0, 2);
        doc.Blocks.Add(head);
        Paragraph Field(GlossaryValue f, CultureInfo? culture)
        {
            var p = new Paragraph { Margin = new Thickness(18, 0, 0, 2) };
            if (culture?.TextInfo.IsRightToLeft == true) p.FlowDirection = FlowDirection.RightToLeft;
            if (f.Label.Length > 0) p.Inlines.Add(Muted(f.Label + ": "));
            p.Inlines.Add(new Run(f.Value));
            return p;
        }
        foreach (var f in e.Fields) doc.Blocks.Add(Field(f, null));
        foreach (var lg in e.Languages)
        {
            var terms = lg == sort ? lg.Terms.Skip(1).ToList() : lg.Terms.ToList();
            if (terms.Count > 0)
            {
                var p = new Paragraph { Margin = new Thickness(18, 0, 0, 2) };
                if (lg.RightToLeft) p.FlowDirection = FlowDirection.RightToLeft;
                p.Inlines.Add(new Run(lg.Name + "  ") { Foreground = colour, Typography = { Capitals = FontCapitals.SmallCaps } });
                for (var i = 0; i < terms.Count; i++)
                {
                    if (i > 0) p.Inlines.Add(new Run("; "));
                    var run = new Run(terms[i].Text) { FontWeight = FontWeights.Bold };
                    if (terms[i].Forbidden) { run.TextDecorations = TextDecorations.Strikethrough; run.FontWeight = FontWeights.Normal; }
                    p.Inlines.Add(run);
                    if (terms[i].Forbidden) p.Inlines.Add(Muted(" " + words.ForbiddenMark));
                }
                doc.Blocks.Add(p);
            }
            foreach (var t in lg.Terms) foreach (var f in t.Fields) doc.Blocks.Add(Field(f, lg.Culture));
            foreach (var f in lg.Fields) doc.Blocks.Add(Field(f, lg.Culture));
        }
    }

    private Block TableRow(GlossaryEntry e, GlossaryContent content)
    {
        var mark = Words().ForbiddenMark;
        TableCell Cell(Paragraph p)
        {
            var cell = new TableCell(p) { BorderThickness = new Thickness(0, 0, 1, 1) };
            cell.SetResourceReference(TableCell.BorderBrushProperty, "Border");
            return cell;
        }
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0) };
        var columns = content.Languages.Count + content.FieldColumns.Count;
        for (var i = 0; i < columns; i++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        var row = new TableRow();
        foreach (var (name, culture) in content.Languages)
        {
            var lg = e.Languages.FirstOrDefault(l => l.Name == name);
            var text = string.Join("\n", lg?.Terms.Select(t => t.Forbidden ? $"{t.Text} {mark}" : t.Text) ?? []);
            var p = new Paragraph(new Run(text)) { Margin = new Thickness(4, 2, 4, 2) };
            if (culture?.TextInfo.IsRightToLeft == true) p.FlowDirection = FlowDirection.RightToLeft;
            if (name == content.SortLanguage) p.FontWeight = FontWeights.Bold;
            row.Cells.Add(Cell(p));
        }
        foreach (var column in content.FieldColumns)
            row.Cells.Add(Cell(new Paragraph(new Run(GlossaryContent.Column(e, column))) { Margin = new Thickness(4, 2, 4, 2) }));
        group.Rows.Add(row);
        table.RowGroups.Add(group);
        return table;
    }

    private static System.Windows.Media.Imaging.BitmapImage? Image(byte[] data)
    {
        try
        {
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(data);
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException) { return null; }
    }

    // ---- saving ----

    private async Task Save()
    {
        Read();
        var name = string.Concat((_layout.Title.Trim().Length > 0 ? _layout.Title.Trim() : _open.Summary.Name).Split(Path.GetInvalidFileNameChars()));
        var dialog = new SaveFileDialog { Title = Strings.Gls_SaveTitle, Filter = Strings.Gls_SaveFilter, DefaultExt = ".docx", AddExtension = true, OverwritePrompt = true, FileName = name + ".docx" };
        if (dialog.ShowDialog(this) != true) return;
        var path = dialog.FileName;
        var layout = _layout.Clone();
        var logo = Logo();
        var words = Words();
        var filter = ChosenFilter;
        _save.IsEnabled = false;
        _status.Text = Strings.Gls_Saving;
        try
        {
            var count = await Task.Run(() =>
            {
                var content = GlossaryContent.Build(Tb, layout, Among(filter, CancellationToken.None));
                GlossaryDocx.Write(path, layout, content, words, Tb.GetFile, logo, DateTime.Now);
                return content.Entries.Count;
            });
            Log.Info($"Glossary document of {count} entries written: {path}");
            _status.Text = string.Format(CultureInfo.CurrentCulture, Strings.Gls_Saved, count.ToString("N0", CultureInfo.CurrentCulture), Path.GetFileName(path));
            _settings.Glossary.Current = layout.Name;
            if (_openAfter.IsChecked == true) Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Error("Writing the glossary document failed.", ex);
            MessageDialog.Show(this, string.Format(CultureInfo.CurrentCulture, Strings.Gls_SaveFailed, ex.Message), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            _status.Text = "";
        }
        finally
        {
            _save.IsEnabled = true;
        }
    }
}
