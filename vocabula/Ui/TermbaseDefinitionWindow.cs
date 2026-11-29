using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// New termbase, and Termbase definition for an open one (TDD 9.2, #50): one window, no pages to step through.  A new
/// termbase starts from a choice of starting points; then the name and file, the languages (chips, with a type-ahead
/// box to add one), and the fields grouped by where they go (each entry, each language, each term).  A field is added
/// where it belongs, its details open beside it, and it can be dragged or moved to another level and reordered.  Beside
/// it all, a sample entry shows how entries will look, or how the editor will.  Create or Save is ready as soon as the
/// definition is complete; what is missing shows beside the button.  For an open termbase, what entries use can be
/// renamed and removed (#57): the window says what that does to the entries, and Save asks first.
/// </summary>
public sealed class TermbaseDefinitionWindow : Window
{
    private readonly OpenTermbases _termbases;
    private readonly OpenTermbase? _editing;
    private readonly Func<TermbaseDefinition, string?, DefinitionChanges?, Task<bool>> _commit;
    private readonly DefinitionUsage _usage;

    /// <summary>The definition being made or changed; a copy until Create or Save.</summary>
    private TermbaseDefinition _def;

    // What entries use can be renamed and removed (#57).  To say so at Save, the window remembers what each language,
    // field and picklist value was when it opened, by the object it is now.
    /// <summary>Each language as stored, by the language it is now (languages are records, replaced when changed).</summary>
    private readonly Dictionary<IndexDefinition, IndexDefinition> _languageOrigin = new(ReferenceEqualityComparer.Instance);

    /// <summary>Each stored field's name as stored, by the field it is now.</summary>
    private readonly Dictionary<FieldDefinition, string> _fieldOrigin = new(ReferenceEqualityComparer.Instance);

    /// <summary>Picklist values renamed, by field: the value now to the value as stored.</summary>
    private readonly Dictionary<FieldDefinition, Dictionary<string, string>> _valueOrigin = new(ReferenceEqualityComparer.Instance);

    /// <summary>Used picklist values removed, by stored field and value: the value entries get instead, or null for none.</summary>
    private readonly Dictionary<(string Field, string Value), string?> _replacements = [];

    /// <summary>The language chip being renamed, if any.</summary>
    private IndexDefinition? _renaming;

    private readonly StackPanel _effects = new();
    private FrameworkElement? _effectsSection;

    private bool _changed;
    private bool _committed;
    private bool _pathEdited;
    private bool _quiet;

    private readonly TextBox _name = new() { MaxLength = 200 };
    private readonly TextBox _description = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 34, MaxHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox _copyright = new() { MaxLength = 400 };
    private readonly TextBox _path = new();
    private readonly WrapPanel _languageChips = new() { Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBox _languageSearch = new() { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Popup _languagePopup = new() { StaysOpen = false, Placement = PlacementMode.Bottom, AllowsTransparency = true };
    private readonly ListBox _languageMatches = new() { MaxHeight = 260, MinWidth = 320 };
    private readonly StackPanel _fields = new();
    private readonly ContentControl _previewHost = new() { Focusable = false };
    private readonly RadioButton _previewEntry = new() { Content = Strings.Def_PreviewEntry, GroupName = "preview", IsChecked = true };
    private readonly RadioButton _previewEditor = new() { Content = Strings.Def_PreviewEditor, GroupName = "preview" };
    private readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _primary;
    private readonly List<(RadioButton Card, TermbaseTemplates.Start Start)> _starts = [];
    private readonly ComboBox _copyFrom = new() { MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    /// <summary>The field rows open to show their details.</summary>
    private readonly HashSet<StructureNode> _open = [];

    /// <summary>Controls by field and part, to put the focus back after the fields are drawn again.</summary>
    private readonly Dictionary<(StructureNode, string), Control> _focusable = [];

    /// <summary>The editor preview's termbase: a scratch file made again for each change.</summary>
    private TtbTermbase? _scratch;
    private string? _scratchFolder;

    /// <param name="editing">The open termbase whose definition is changed, or null for a new termbase.</param>
    /// <param name="commit">Creates or saves: the definition and, for a new termbase, its file, or for an open one what it
    /// means for the entries; false keeps the window open.</param>
    public TermbaseDefinitionWindow(OpenTermbases termbases, OpenTermbase? editing, Func<TermbaseDefinition, string?, DefinitionChanges?, Task<bool>> commit)
    {
        _termbases = termbases;
        _editing = editing;
        _commit = commit;
        _usage = editing?.Termbase.Usage() ?? DefinitionUsage.None;
        if (editing is not null)
        {
            _def = editing.Termbase.Definition.Clone();
            _def.Name = editing.Summary.Name;
            foreach (var f in _def.Fields) _fieldOrigin[f] = f.Name;
            foreach (var l in _def.Languages) _languageOrigin[l] = l;
        }
        else
        {
            _def = TermbaseTemplates.Make(TermbaseTemplates.Start.Glossary);
            _def.Name = Strings.Def_DefaultName;
        }

        Title = editing is null ? Strings.Def_NewTitle : string.Format(Strings.Def_EditTitle, LanguageManager.Data(editing.Summary.Name));
        Width = 1180;
        Height = 780;
        MinWidth = 900;
        MinHeight = 560;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        _primary = UiKit.Button("PrimaryButton", editing is null ? Strings.Def_Create : Strings.Def_Save, async (_, _) => await Commit(), icon: "Check");
        _primary.MinWidth = 110;

        var form = new StackPanel { Margin = new Thickness(0, 0, 20, 12) };
        if (editing is null) form.Children.Add(StartSection());
        form.Children.Add(GeneralSection());
        form.Children.Add(LanguagesSection());
        form.Children.Add(FieldsSection());
        if (editing is not null)
        {
            _effectsSection = Section(Strings.Def_EffectsTitle, Strings.Def_EffectsCaption, _effects);
            _effectsSection.Visibility = Visibility.Collapsed;
            form.Children.Add(_effectsSection);
        }
        var formScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = form, Focusable = false };

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(11, GridUnitType.Star), MinWidth = 460 });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(9, GridUnitType.Star), MinWidth = 300 });
        columns.Children.Add(formScroll);
        var splitter = new GridSplitter { Width = 9, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Focusable = false, Background = Brushes.Transparent, Cursor = Cursors.SizeWE };
        var rule = new Border { Width = 1, Margin = new Thickness(4, 0, 4, 0) };
        rule.SetResourceReference(Border.BackgroundProperty, "Border");
        Grid.SetColumn(rule, 1);
        Grid.SetColumn(splitter, 1);
        columns.Children.Add(rule);
        columns.Children.Add(splitter);
        var preview = PreviewSection();
        Grid.SetColumn(preview, 2);
        columns.Children.Add(preview);

        var footer = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var cancel = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => Close());
        cancel.IsCancel = true;
        cancel.MinWidth = 90;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(_primary, Dock.Right);
        footer.Children.Add(cancel);
        footer.Children.Add(_primary);
        _note.Margin = new Thickness(0, 0, 16, 0);
        AutomationProperties.SetLiveSetting(_note, AutomationLiveSetting.Polite);
        footer.Children.Add(_note);

        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(columns);
        // The footer comes first for the docking, but last for the Tab key.
        KeyboardNavigation.SetTabNavigation(root, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(columns, 0);
        KeyboardNavigation.SetTabIndex(footer, 1);
        KeyboardNavigation.SetTabNavigation(columns, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabNavigation(footer, KeyboardNavigationMode.Local);
        // Padding rather than a margin, and the window's colour: check pictures draw the content from its own corner.
        var frame = new Border { Padding = new Thickness(20, 16, 20, 18), Child = root };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Content = frame;
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.Definition);

        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); DrawPreview(); DrawEffects(); };
        _previewEntry.Checked += (_, _) => DrawPreview();
        _previewEditor.Checked += (_, _) => DrawPreview();
        LoadGeneral();
        DrawLanguages();
        DrawFields();
        Check();
        DrawPreview();
        Loaded += (_, _) => { _name.Focus(); _name.SelectAll(); };
        Closing += (_, e) =>
        {
            if (_committed || !_changed) return;
            if (MessageDialog.Show(this, Strings.Def_Discard, Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                e.Cancel = true;
        };
        Closed += (_, _) => DropScratch();
    }

    /// <summary>The definition as it stands, for the accessibility report and tests.</summary>
    internal TermbaseDefinition Definition => _def;

    /// <summary>Chooses a starting point, as its card does; for check pictures and the accessibility report.</summary>
    internal void StartWith(TermbaseTemplates.Start start)
    {
        if (_starts.FirstOrDefault(s => s.Start == start).Card is { } card) card.IsChecked = true;
    }

    /// <summary>Opens the first field of each level to show its details; for check pictures and the accessibility report.</summary>
    internal void OpenFirstFields()
    {
        foreach (var (level, _, _, _) in Levels())
            if (level.Children.FirstOrDefault(c => c.Level == StructureLevel.Field) is { } first) _open.Add(first);
        DrawFields();
    }

    private bool IsNew => _editing is null;

    // ---- sections ----

    private static FrameworkElement Section(string title, string? caption, params UIElement[] content)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 22) };
        var heading = UiKit.Text(title, "H3");
        heading.Margin = new Thickness(0, 0, 0, caption is null ? 8 : 2);
        panel.Children.Add(heading);
        if (caption is not null)
        {
            var c = new TextBlock { Text = caption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(c);
        }
        foreach (var e in content) panel.Children.Add(e);
        return new NamedGroup(title) { Content = panel };
    }

    private static FrameworkElement Labelled(string label, Control control, string? hint = null)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var text = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        panel.Children.Add(text);
        panel.Children.Add(control);
        AutomationProperties.SetName(control, label);
        if (hint is not null)
        {
            var h = new TextBlock { Text = hint, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, Margin = new Thickness(0, 3, 0, 0) };
            panel.Children.Add(h);
            AutomationProperties.SetHelpText(control, hint);
        }
        return panel;
    }

    /// <summary>New termbase: where to start.  Each card replaces the languages and fields chosen so far.</summary>
    private FrameworkElement StartSection()
    {
        // The cards side by side, sharing the width.
        var cards = new UniformGrid { Rows = 1 };
        void Card(TermbaseTemplates.Start start, string title, string text)
        {
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            body.Children.Add(new TextBlock { Text = text, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, Margin = new Thickness(0, 3, 0, 0) });
            var card = new RadioButton { Style = UiKit.Res<Style>("ToggleChip"), Content = body, GroupName = "start", Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 8, 8), VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top, IsChecked = start == TermbaseTemplates.Start.Glossary };
            AutomationProperties.SetName(card, title);
            AutomationProperties.SetHelpText(card, text);
            card.Checked += (_, _) => StartFrom(start);
            _starts.Add((card, start));
            cards.Children.Add(card);
        }
        Card(TermbaseTemplates.Start.Empty, Strings.Def_StartEmpty, Strings.Def_StartEmptyText);
        Card(TermbaseTemplates.Start.Glossary, Strings.Def_StartGlossary, Strings.Def_StartGlossaryText);
        Card(TermbaseTemplates.Start.Multilingual, Strings.Def_StartMultilingual, Strings.Def_StartMultilingualText);
        // A definition file, as MultiTerm saves one (#81).
        Card(TermbaseTemplates.Start.File, Strings.Def_StartFile, Strings.Def_StartFileText);
        if (_termbases.Items.Count > 0)
        {
            Card(TermbaseTemplates.Start.Copy, Strings.Def_StartCopy, Strings.Def_StartCopyText);
            foreach (var t in _termbases.Items) _copyFrom.Items.Add(new ComboBoxItem { Content = t.Summary.Name, Tag = t });
            _copyFrom.SelectedIndex = 0;
            AutomationProperties.SetName(_copyFrom, Strings.Def_CopyFrom);
            _copyFrom.SelectionChanged += (_, _) => { if (Chosen() == TermbaseTemplates.Start.Copy) StartFrom(TermbaseTemplates.Start.Copy, ask: false); };
            _copyFrom.IsEnabled = false;
        }
        var panel = new StackPanel();
        panel.Children.Add(cards);
        if (_copyFrom.Items.Count > 0)
        {
            var copy = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            copy.Children.Add(new TextBlock { Text = Strings.Def_CopyFrom, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            copy.Children.Add(_copyFrom);
            panel.Children.Add(copy);
        }
        return Section(Strings.Def_StartTitle, null, panel);
    }

    private TermbaseTemplates.Start? Chosen() => _starts.FirstOrDefault(s => s.Card.IsChecked == true) is { Card: not null } c ? c.Start : null;

    private TermbaseTemplates.Start _lastStart = TermbaseTemplates.Start.Glossary;

    /// <summary>The languages a new termbase starts with in place of the person's own (from the Extract workspace's sources).</summary>
    private List<IndexDefinition>? _startLanguages;

    /// <summary>
    /// A new termbase starts with these languages (MultiTerm or culture codes) instead of the person's own; the
    /// Empty, Glossary and Multilingual cards keep them.  Codes Windows doesn't know are left out.
    /// </summary>
    internal void UseLanguages(IEnumerable<string> codes)
    {
        var languages = codes
            .Select(c => MultiTermLocales.ToCulture(c) ?? CultureOrNull(c))
            .OfType<CultureInfo>()
            .Select(TermbaseTemplates.Language)
            .DistinctBy(l => l.Locale, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (languages.Count == 0 || !IsNew) return;
        _startLanguages = languages;
        _def.Languages.Clear();
        _def.Languages.AddRange(languages);
        DrawLanguages();
        Changed(structure: false);
        _changed = false;
    }

    private static CultureInfo? CultureOrNull(string code)
    {
        try { return CultureInfo.GetCultureInfo(code); }
        catch (CultureNotFoundException) { return null; }
    }

    private void StartFrom(TermbaseTemplates.Start start, bool ask = true)
    {
        if (_quiet) return;
        _copyFrom.IsEnabled = start == TermbaseTemplates.Start.Copy;
        var title = _starts.First(s => s.Start == start).Card;
        if (ask && _changed && MessageDialog.Show(this, string.Format(Strings.Def_ReplaceStart, AutomationProperties.GetName(title)), Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            _quiet = true;
            foreach (var s in _starts) s.Card.IsChecked = s.Start == _lastStart;
            _copyFrom.IsEnabled = _lastStart == TermbaseTemplates.Start.Copy;
            _quiet = false;
            return;
        }
        TermbaseDefinition? fromFile = null;
        if (start == TermbaseTemplates.Start.File)
        {
            fromFile = LoadDefinitionFile();
            if (fromFile is null)
            {
                _quiet = true;
                foreach (var s in _starts) s.Card.IsChecked = s.Start == _lastStart;
                _copyFrom.IsEnabled = _lastStart == TermbaseTemplates.Start.Copy;
                _quiet = false;
                return;
            }
        }
        _lastStart = start;
        var next = fromFile
            ?? (start == TermbaseTemplates.Start.Copy && (_copyFrom.SelectedItem as ComboBoxItem)?.Tag is OpenTermbase source
                ? TermbaseTemplates.CopyOf(source.Termbase.Definition)
                : TermbaseTemplates.Make(start));
        if (fromFile is null && start != TermbaseTemplates.Start.Copy && _startLanguages is { } startLanguages)
        {
            next.Languages.Clear();
            next.Languages.AddRange(startLanguages);
        }
        // What the person typed stays: the name, description, copyright and file.
        // A definition file's name, description and copyright are used while the person hasn't typed their own.
        var fileNamed = fromFile is not null && _def.Name == Strings.Def_DefaultName && next.Name.Trim().Length > 0;
        if (!fileNamed) next.Name = _def.Name;
        if (fromFile is null || _def.Description.Length > 0) next.Description = _def.Description;
        if (fromFile is null || _def.Copyright.Length > 0) next.Copyright = _def.Copyright;
        if (fromFile is not null)
        {
            _quiet = true;
            _name.Text = next.Name;
            _description.Text = next.Description;
            _copyright.Text = next.Copyright;
            _quiet = false;
        }
        if (start == TermbaseTemplates.Start.Copy && _def.Name == Strings.Def_DefaultName && (_copyFrom.SelectedItem as ComboBoxItem)?.Tag is OpenTermbase named)
        {
            next.Name = string.Format(Strings.Def_CopyName, named.Summary.Name);
            _quiet = true;
            _name.Text = next.Name;
            _quiet = false;
        }
        _def = next;
        _open.Clear();
        _changed = false;
        DrawLanguages();
        DrawFields();
        Changed(structure: false);
        _changed = false;
        if (!_pathEdited) SuggestPath();
    }

    /// <summary>Asks for a definition file and reads it; null when none is chosen or it can't be read (which is said).</summary>
    private TermbaseDefinition? LoadDefinitionFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Strings.Def_StartFileTitle, Filter = Strings.Def_StartFileFilter, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return null;
        try
        {
            var def = Terminology.Exchange.Xdt.Read(dialog.FileName);
            def.Option = 1;
            return def;
        }
        catch (TermbaseException ex)
        {
            Log.Warn($"Definition file {System.IO.Path.GetFileName(dialog.FileName)}: {ex.Message}");
            MessageDialog.Show(this, LibraryText.Describe(ex), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Definition file {System.IO.Path.GetFileName(dialog.FileName)}: {ex.Message}");
            MessageDialog.Show(this, string.Format(Strings.Imp_FileUnreadable, LanguageManager.Data(System.IO.Path.GetFileName(dialog.FileName)), ex.Message), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
        return null;
    }

    private FrameworkElement GeneralSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(Labelled(Strings.Def_Name, _name));
        panel.Children.Add(Labelled(Strings.Def_Description, _description));
        panel.Children.Add(Labelled(Strings.Def_Copyright, _copyright));
        if (IsNew)
        {
            // The file, then Browse: in that order for the Tab key too.
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var browse = UiKit.Button("SecondaryButton", Strings.Def_Browse, (_, _) => BrowsePath());
            browse.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(browse, 1);
            _path.FlowDirection = FlowDirection.LeftToRight;
            row.Children.Add(_path);
            row.Children.Add(browse);
            var file = Labelled(Strings.Def_File, new ContentControl { Content = row, Focusable = false, IsTabStop = false });
            AutomationProperties.SetName(_path, Strings.Def_File);
            panel.Children.Add(file);
        }
        _name.TextChanged += (_, _) =>
        {
            if (_quiet) return;
            _def.Name = _name.Text.Trim();
            if (IsNew && !_pathEdited) SuggestPath();
            Changed(structure: false);
        };
        _description.TextChanged += (_, _) => { if (_quiet) return; _def.Description = _description.Text; Changed(structure: false); };
        _copyright.TextChanged += (_, _) => { if (_quiet) return; _def.Copyright = _copyright.Text; Changed(structure: false); };
        _path.TextChanged += (_, _) => { if (_quiet) return; _pathEdited = true; Check(); };
        return Section(Strings.Def_GeneralTitle, null, panel);
    }

    private void LoadGeneral()
    {
        _quiet = true;
        _name.Text = _def.Name;
        _description.Text = _def.Description;
        _copyright.Text = _def.Copyright;
        _quiet = false;
        if (IsNew) SuggestPath();
    }

    /// <summary>A new termbase's file: in Documents, named after the termbase, until the person chooses one.</summary>
    private void SuggestPath()
    {
        var name = string.Concat((_def.Name.Length > 0 ? _def.Name : Strings.Def_DefaultName).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        var folder = _path.Text.Length > 0 && Path.GetDirectoryName(_path.Text) is { Length: > 0 } d ? d : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        _quiet = true;
        _path.Text = Path.Combine(folder, name + ".ttb");
        _quiet = false;
        Check();
    }

    private void BrowsePath()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Strings.Def_FileTitle,
            Filter = Strings.Tb_TtbFilter,
            DefaultExt = ".ttb",
            FileName = Path.GetFileName(_path.Text),
            InitialDirectory = Path.GetDirectoryName(_path.Text),
            OverwritePrompt = false,
        };
        if (dialog.ShowDialog(this) != true) return;
        _path.Text = dialog.FileName;
        _pathEdited = true;
    }

    // ---- languages ----

    private FrameworkElement LanguagesSection()
    {
        _languageMatches.Style = UiKit.Res<Style>("PlainList");
        AutomationProperties.SetName(_languageMatches, Strings.Def_LanguageMatches);
        var border = new Border { Child = _languageMatches, Padding = new Thickness(4), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
        border.SetResourceReference(Border.BackgroundProperty, "Surface");
        border.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");
        _languagePopup.Child = border;
        _languagePopup.PlacementTarget = _languageSearch;
        AutomationProperties.SetName(_languageSearch, Strings.Def_AddLanguage);
        AutomationProperties.SetHelpText(_languageSearch, Strings.Def_AddLanguageHint);
        _languageSearch.ToolTip = Strings.Def_AddLanguageHint;
        _languageSearch.TextChanged += (_, _) => FindLanguages();
        _languageSearch.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && _languagePopup.IsOpen && _languageMatches.Items.Count > 0)
            {
                _languageMatches.SelectedIndex = 0;
                (_languageMatches.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                if (_languageMatches.Items.Count > 0) AddLanguage((CultureInfo)((ListBoxItem)_languageMatches.Items[0]).Tag);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _languagePopup.IsOpen)
            {
                _languagePopup.IsOpen = false;
                e.Handled = true;
            }
        };
        _languageMatches.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _languageMatches.SelectedItem is ListBoxItem { Tag: CultureInfo c }) { AddLanguage(c); e.Handled = true; }
            else if (e.Key == Key.Escape) { _languagePopup.IsOpen = false; _languageSearch.Focus(); e.Handled = true; }
        };
        _languageMatches.MouseLeftButtonUp += (_, _) => { if (_languageMatches.SelectedItem is ListBoxItem { Tag: CultureInfo c }) AddLanguage(c); };

        var add = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var icon = UiKit.Icon("Plus", 14);
        icon.Margin = new Thickness(0, 0, 6, 0);
        add.Children.Add(icon);
        add.Children.Add(_languageSearch);
        return Section(Strings.Def_LanguagesTitle, Strings.Def_LanguagesCaption, _languageChips, add);
    }

    private void FindLanguages()
    {
        var text = _languageSearch.Text.Trim();
        _languageMatches.Items.Clear();
        if (text.Length == 0) { _languagePopup.IsOpen = false; return; }
        var have = _def.Languages.Select(l => l.Locale).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matches = MultiTermLocales.All()
            .Where(x => !have.Contains(x.Code))
            .Select(x => (x.Code, x.Culture, Score: Score(x.Culture, x.Code, text)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenBy(x => x.Culture.IsNeutralCulture ? 0 : 1).ThenBy(x => x.Culture.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Take(40);
        foreach (var (code, culture, _) in matches)
        {
            var label = $"{culture.DisplayName}  ({code})";
            var item = new ListBoxItem { Content = LanguageFlag.WithName(code, label), Tag = culture };
            AutomationProperties.SetName(item, label);
            _languageMatches.Items.Add(item);
        }
        _languagePopup.IsOpen = _languageMatches.Items.Count > 0;
    }

    /// <summary>How well a language matches what was typed: the start of its name or code first, then anywhere.</summary>
    private static int Score(CultureInfo c, string code, string text)
    {
        var cmp = StringComparison.CurrentCultureIgnoreCase;
        string[] names = [c.DisplayName, c.EnglishName, c.NativeName];
        if (code.Equals(text, StringComparison.OrdinalIgnoreCase)) return 4;
        if (names.Any(n => n.StartsWith(text, cmp)) || code.StartsWith(text, StringComparison.OrdinalIgnoreCase)) return 3;
        if (names.Any(n => n.Contains(text, cmp))) return 1;
        return 0;
    }

    private void AddLanguage(CultureInfo culture)
    {
        var language = TermbaseTemplates.Language(culture);
        if (_def.Languages.Any(l => l.Locale.Equals(language.Locale, StringComparison.OrdinalIgnoreCase))) return;
        _def.Languages.Add(language);
        _languagePopup.IsOpen = false;
        _languageSearch.Clear();
        DrawLanguages();
        Changed(structure: true);
        _languageSearch.Focus();
    }

    private void DrawLanguages()
    {
        _languageChips.Children.Clear();
        if (_def.Languages.Count == 0)
            _languageChips.Children.Add(new TextBlock { Text = Strings.Def_NoLanguages, Style = UiKit.Res<Style>("Caption"), Margin = new Thickness(0, 4, 0, 4) });
        foreach (var language in _def.Languages.ToList())
        {
            if (ReferenceEquals(language, _renaming))
            {
                _languageChips.Children.Add(LanguageEditor(language));
                continue;
            }
            var culture = MultiTermLocales.ToCulture(language.Locale);
            var shown = culture?.DisplayName ?? language.Name;
            var terms = TermsOf(language);
            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            text.Inlines.Add(new System.Windows.Documents.Run(LanguageManager.Data(shown)) { FontWeight = FontWeights.SemiBold });
            // The spaces stay outside the code, which keeps its own direction.
            var detail = terms > 0 ? $"{language.Locale} · {string.Format(CultureInfo.CurrentCulture, Strings.Tb_Terms, terms)}" : language.Locale;
            text.Inlines.Add(new System.Windows.Documents.Run("  "));
            var run = new System.Windows.Documents.Run(LanguageManager.Data(detail));
            run.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Muted");
            text.Inlines.Add(run);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (LanguageFlag.For(language.Locale) is { } flag)
            {
                flag.Margin = new Thickness(0, 0, 6, 0);
                row.Children.Add(flag);
            }
            row.Children.Add(text);
            // Change its name or code (#57): entries with terms in it follow when the definition is saved.
            var edit = UiKit.IconButton("Edit", string.Format(Strings.Def_EditLanguage, LanguageManager.Data(shown)), (_, _) =>
            {
                _renaming = language;
                DrawLanguages();
            }, 12);
            edit.Width = edit.Height = 24;
            edit.Margin = new Thickness(4, 0, 0, 0);
            if (terms > 0) edit.ToolTip = string.Format(CultureInfo.CurrentCulture, Strings.Def_LanguageEntriesFollow, terms);
            row.Children.Add(edit);
            // Removing one with terms takes them out of the entries when the definition is saved (#57).
            var remove = UiKit.IconButton("Close", string.Format(Strings.Def_RemoveLanguage, LanguageManager.Data(shown)), (_, _) =>
            {
                _def.Languages.Remove(language);
                DrawLanguages();
                Changed(structure: true);
                _languageSearch.Focus();
            }, 12);
            remove.Width = remove.Height = 24;
            remove.Margin = new Thickness(0, 0, -4, 0);
            if (terms > 0) remove.ToolTip = string.Format(CultureInfo.CurrentCulture, Strings.Def_LanguageTermsGo, terms);
            row.Children.Add(remove);
            var chip = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 3, 6, 3), Margin = new Thickness(0, 0, 6, 6), Child = row, ToolTip = language.Name };
            chip.SetResourceReference(Border.BackgroundProperty, "BrandSoft");
            _languageChips.Children.Add(chip);
        }
    }

    /// <summary>The terms a language had when the window opened (0 for one added since).</summary>
    private int TermsOf(IndexDefinition language) =>
        _languageOrigin.TryGetValue(language, out var stored) ? _usage.TermsIn(stored.Name) : 0;

    /// <summary>A chip opened to change a language's name and code: Enter or Change applies, Esc or the close button doesn't.</summary>
    private FrameworkElement LanguageEditor(IndexDefinition language)
    {
        var name = new TextBox { Text = language.Name, Width = 160, MaxLength = 100 };
        var code = new TextBox { Text = language.Locale, Width = 90, MaxLength = 20, FlowDirection = FlowDirection.LeftToRight };
        AutomationProperties.SetName(name, Strings.Def_LanguageNameLabel);
        AutomationProperties.SetName(code, Strings.Def_LanguageCodeLabel);
        void Done(bool apply)
        {
            _renaming = null;
            var n = name.Text.Trim();
            var c = code.Text.Trim().ToUpperInvariant();
            if (apply && n.Length > 0 && c.Length > 0 && (n != language.Name || c != language.Locale))
            {
                var changed = language with { Name = n, Locale = c };
                _def.Languages[_def.Languages.IndexOf(language)] = changed;
                if (_languageOrigin.Remove(language, out var stored)) _languageOrigin[changed] = stored;
                DrawLanguages();
                DrawFields();
                Changed(structure: true);
            }
            else DrawLanguages();
            _languageSearch.Focus();
        }
        void Keys(object _, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { Done(apply: true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Done(apply: false); e.Handled = true; }
        }
        name.PreviewKeyDown += Keys;
        code.PreviewKeyDown += Keys;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = Strings.Def_LanguageNameLabel, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        row.Children.Add(name);
        row.Children.Add(new TextBlock { Text = Strings.Def_LanguageCodeLabel, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 6, 0) });
        row.Children.Add(code);
        var apply = UiKit.Button("SecondaryButton", Strings.Def_ChangeLanguage, (_, _) => Done(apply: true));
        apply.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(apply);
        var cancel = UiKit.IconButton("Close", Strings.Ed_Cancel, (_, _) => Done(apply: false), 12);
        cancel.Width = cancel.Height = 24;
        cancel.Margin = new Thickness(4, 0, -4, 0);
        row.Children.Add(cancel);
        var chip = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 4, 6, 4), Margin = new Thickness(0, 0, 6, 6), Child = row };
        chip.SetResourceReference(Border.BackgroundProperty, "BrandSoft");
        Dispatcher.BeginInvoke(() => { name.Focus(); name.SelectAll(); }, DispatcherPriority.Input);
        return chip;
    }

    // ---- fields ----

    private FrameworkElement FieldsSection() => Section(Strings.Def_FieldsTitle, Strings.Def_FieldsCaption, _fields);

    /// <summary>The three places a field can go, with their heading and caption.</summary>
    private IEnumerable<(StructureNode Level, DefinitionUsage.Place Place, string Title, string Caption)> Levels()
    {
        yield return (_def.Structure, DefinitionUsage.Place.Entry, Strings.Def_EntryLevel, Strings.Def_EntryLevelCaption);
        if (_def.IndexLevel is { } index) yield return (index, DefinitionUsage.Place.Language, Strings.Def_LanguageLevel, Strings.Def_LanguageLevelCaption);
        if (_def.TermLevel is { } term) yield return (term, DefinitionUsage.Place.Term, Strings.Def_TermLevel, Strings.Def_TermLevelCaption);
    }

    private void DrawFields((StructureNode Node, string Part)? focus = null)
    {
        _fields.Children.Clear();
        _focusable.Clear();
        foreach (var (level, place, title, caption) in Levels())
        {
            var group = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var heading = UiKit.Text(title.ToUpper(CultureInfo.CurrentCulture), "SectionLabel");
            heading.Margin = new Thickness(0);
            heading.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(heading);
            var cap = UiKit.Text("  " + caption, "Caption");
            cap.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(cap);
            group.Children.Add(head);

            var nodes = level.Children.Where(c => c.Level == StructureLevel.Field).ToList();
            if (nodes.Count == 0)
            {
                var none = new TextBlock { Text = Strings.Def_NoFieldsHere, Style = UiKit.Res<Style>("Caption"), Margin = new Thickness(2, 0, 0, 6) };
                group.Children.Add(none);
            }
            foreach (var node in nodes) group.Children.Add(FieldRow(level, place, node, nodes, sub: false));
            group.Children.Add(AddFieldButton(level, place, sub: false));

            // Dropping a field on its level's space puts it at the end of that level.
            group.AllowDrop = true;
            group.Background = Brushes.Transparent;
            group.DragOver += (_, e) => e.Effects = CanDrop(e, level, place) ? DragDropEffects.Move : DragDropEffects.None;
            group.Drop += (_, e) => { if (CanDrop(e, level, place)) MoveTo((Dragged)e.Data.GetData(typeof(Dragged))!, level, before: null); e.Handled = true; };
            _fields.Children.Add(new NamedGroup(title) { Content = group });
        }
        if (focus is { } f && _focusable.TryGetValue((f.Node, f.Part), out var control))
            Dispatcher.BeginInvoke(() => control.Focus(), DispatcherPriority.Input);
    }

    /// <summary>What is dragged: a field placed at a level.</summary>
    private sealed record Dragged(StructureNode Node, StructureNode From, DefinitionUsage.Place Place);

    private bool CanDrop(DragEventArgs e, StructureNode level, DefinitionUsage.Place place)
    {
        if (e.Data.GetData(typeof(Dragged)) is not Dragged d) return false;
        if (d.From == level) return true;
        return CanMove(d.Node, d.Place) && !Placed(level, d.Node.Name);
    }

    private static bool Placed(StructureNode level, string field) => level.Children.Any(c => c.Level == StructureLevel.Field && c.Name == field);

    /// <summary>Whether entries use the field where it is, which keeps it there.</summary>
    private int UsedAt(StructureNode node, DefinitionUsage.Place place) =>
        StoredName(node.Name) is { } stored ? _usage.Places.GetValueOrDefault((stored, place)) : 0;

    /// <summary>A field's name as stored, when it is one the termbase had (it may have been renamed since).</summary>
    private string? StoredName(string field) =>
        _def.Field(field) is { } f && _fieldOrigin.TryGetValue(f, out var stored) ? stored : null;

    /// <summary>The entries using a field anywhere, by its name now.</summary>
    private int EntriesUsing(FieldDefinition field) =>
        _fieldOrigin.TryGetValue(field, out var stored) ? _usage.EntriesUsing(stored) : 0;

    /// <summary>A picklist value as stored (it may have been renamed since).</summary>
    private string StoredValue(FieldDefinition field, string value) =>
        _valueOrigin.TryGetValue(field, out var names) && names.TryGetValue(value, out var stored) ? stored : value;

    /// <summary>Whether entries use a picklist value, by its field and name now.</summary>
    private bool ValueInUse(FieldDefinition field, string value) =>
        _fieldOrigin.TryGetValue(field, out var stored) && _usage.ValueInUse(stored, StoredValue(field, value));

    private bool CanMove(StructureNode node, DefinitionUsage.Place place) => UsedAt(node, place) == 0;

    private void MoveTo(Dragged d, StructureNode level, StructureNode? before)
    {
        if (d.Node == before) return;
        d.From.Children.Remove(d.Node);
        var at = before is null ? -1 : level.Children.IndexOf(before);
        if (at < 0)
        {
            // At the end of the level's fields: before its language or term level.
            at = level.Children.FindIndex(c => c.Level != StructureLevel.Field);
            if (at < 0) at = level.Children.Count;
        }
        level.Children.Insert(at, d.Node);
        DrawFields((d.Node, "head"));
        Changed(structure: true);
    }

    private FrameworkElement AddFieldButton(StructureNode level, DefinitionUsage.Place place, bool sub)
    {
        var text = sub ? Strings.Def_AddSubField : Strings.Def_AddField;
        var button = UiKit.Button("GhostButton", text, (_, _) => { }, icon: "Plus");
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 2, 0, 0);
        button.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
            var fresh = new MenuItem { Header = Strings.Def_NewField };
            fresh.Click += (_, _) => AddField(level, null);
            menu.Items.Add(fresh);
            var others = _def.Fields.Where(f => f.Name.Length > 0 && !Placed(level, f.Name)).ToList();
            if (others.Count > 0)
            {
                var existing = new MenuItem { Header = Strings.Def_ExistingField };
                foreach (var f in others)
                {
                    var item = new MenuItem { Header = f.Name };
                    item.Click += (_, _) => AddField(level, f);
                    existing.Items.Add(item);
                }
                menu.Items.Add(existing);
            }
            menu.IsOpen = true;
        };
        return button;
    }

    private void AddField(StructureNode level, FieldDefinition? existing)
    {
        var field = existing;
        if (field is null)
        {
            var n = 1;
            string name;
            do name = string.Format(CultureInfo.CurrentCulture, Strings.Def_FieldName, n++); while (_def.Field(name) is not null);
            field = new FieldDefinition { Name = name };
            _def.Fields.Add(field);
        }
        var node = new StructureNode { Name = field.Name, Level = StructureLevel.Field, Multiple = field.Type != FieldType.Boolean };
        var at = level.Children.FindIndex(c => c.Level != StructureLevel.Field);
        if (at < 0) level.Children.Add(node);
        else level.Children.Insert(at, node);
        _open.Add(node);
        DrawFields((node, existing is null ? "name" : "head"));
        Changed(structure: true);
        if (existing is null)
            Dispatcher.BeginInvoke(() => { if (_focusable.TryGetValue((node, "name"), out var c) && c is TextBox t) t.SelectAll(); }, DispatcherPriority.Input);
    }

    /// <summary>A field placed at a level: its heading line, and when open, its details.</summary>
    private FrameworkElement FieldRow(StructureNode level, DefinitionUsage.Place place, StructureNode node, List<StructureNode> siblings, bool sub)
    {
        var field = _def.Field(node.Name);
        var usedPlace = sub ? DefinitionUsage.Place.SubField : place;
        var used = UsedAt(node, usedPlace);

        var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 4), BorderThickness = new Thickness(1), AllowDrop = true };
        box.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt");
        box.SetResourceReference(Border.BorderBrushProperty, "Border");
        var panel = new StackPanel();
        box.Child = panel;

        // The handle, the heading, then the buttons: in that order for the Tab key too.
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // The handle to drag the field by (the mouse); the buttons do the same from the keyboard.
        var grip = UiKit.Icon("Menu", 14);
        grip.Margin = new Thickness(2, 0, 6, 0);
        grip.Cursor = Cursors.SizeAll;
        grip.VerticalAlignment = VerticalAlignment.Center;
        grip.ToolTip = Strings.Def_DragTip;
        grip.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            DragDrop.DoDragDrop(grip, new DataObject(typeof(Dragged), new Dragged(node, level, usedPlace)), DragDropEffects.Move);
        };
        line.Children.Add(grip);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        Grid.SetColumn(buttons, 2);
        var index = siblings.IndexOf(node);
        var up = Small("ArrowDown", string.Format(Strings.Def_MoveUp, node.Name), () => Swap(level, node, -1), rotate: 180);
        up.IsEnabled = index > 0;
        var down = Small("ArrowDown", string.Format(Strings.Def_MoveDown, node.Name), () => Swap(level, node, +1));
        down.IsEnabled = index < siblings.Count - 1;
        buttons.Children.Add(up);
        buttons.Children.Add(down);
        if (!sub)
        {
            var move = Small("ArrowRight", string.Format(Strings.Def_MoveTo, node.Name), () => { }, directional: true);
            move.Click += (_, _) => MoveMenu(move, level, place, node);
            move.IsEnabled = CanMove(node, place);
            if (!move.IsEnabled) { ToolTipService.SetShowOnDisabled(move, true); move.ToolTip = string.Format(CultureInfo.CurrentCulture, Strings.Def_FieldUsedHere, used); }
            buttons.Children.Add(move);
        }
        // Removing one entries use here takes it out of them when the definition is saved (#57).
        var remove = Small("Trash", string.Format(Strings.Def_RemoveField, node.Name), () => RemoveField(level, node));
        if (used > 0) remove.ToolTip = string.Format(CultureInfo.CurrentCulture, Strings.Def_FieldRemovedFrom, used);
        buttons.Children.Add(remove);

        var summary = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var header = new FieldHeading(_open.Contains(node)) { Content = summary, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        void Summarise()
        {
            summary.Inlines.Clear();
            var nameRun = new System.Windows.Documents.Run(LanguageManager.Data(node.Name.Length > 0 ? node.Name : "…")) { FontWeight = FontWeights.SemiBold };
            nameRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Ink");
            summary.Inlines.Add(nameRun);
            var detail = new System.Windows.Documents.Run("   " + Describe(node, field, used));
            detail.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Muted");
            summary.Inlines.Add(detail);
            AutomationProperties.SetName(header, $"{node.Name}, {Describe(node, field, used)}");
        }
        Summarise();
        header.Toggled += open =>
        {
            if (open) _open.Add(node); else _open.Remove(node);
            DrawFields((node, "head"));
        };
        _focusable[(node, "head")] = header;
        Grid.SetColumn(header, 1);
        line.Children.Add(header);
        line.Children.Add(buttons);
        panel.Children.Add(line);

        // Dropping on a row puts the field before it, at the row's level.
        box.DragOver += (_, e) => { e.Effects = !sub && CanDrop(e, level, place) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
        box.Drop += (_, e) => { if (!sub && CanDrop(e, level, place)) MoveTo((Dragged)e.Data.GetData(typeof(Dragged))!, level, node); e.Handled = true; };

        if (_open.Contains(node) && field is not null) panel.Children.Add(Details(level, place, node, field, used, sub, Summarise));
        return box;
    }

    private static Button Small(string icon, string tip, Action click, double rotate = 0, bool directional = false)
    {
        var b = UiKit.IconButton(icon, tip, (_, _) => click(), 13);
        b.Width = b.Height = 28;
        if (rotate != 0 && b.Content is FrameworkElement content) content.LayoutTransform = new RotateTransform(rotate);
        if (directional) b.Directional();
        return b;
    }

    private string Describe(StructureNode node, FieldDefinition? field, int used)
    {
        var parts = new List<string> { TypeName(field) };
        if (node.Mandatory) parts.Add(Strings.Def_Required);
        if (node.Multiple) parts.Add(Strings.Def_CanRepeat);
        var subs = node.Children.Count(c => c.Level == StructureLevel.Field);
        if (subs > 0) parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.Def_SubFieldCount, subs));
        if (used > 0) parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.Def_InEntries, used));
        return string.Join(" · ", parts);
    }

    private static string TypeName(FieldDefinition? f) => f?.Type switch
    {
        FieldType.Picklist => Strings.Def_TypePicklist,
        FieldType.Number => Strings.FieldType_Number,
        FieldType.Date => Strings.FieldType_Date,
        FieldType.Boolean => Strings.FieldType_Boolean,
        FieldType.Multimedia => Strings.FieldType_Multimedia,
        _ => Strings.FieldType_Text,
    };

    private void Swap(StructureNode level, StructureNode node, int by)
    {
        var fields = level.Children.Where(c => c.Level == StructureLevel.Field).ToList();
        var i = fields.IndexOf(node);
        var j = i + by;
        if (i < 0 || j < 0 || j >= fields.Count) return;
        var a = level.Children.IndexOf(fields[i]);
        var b = level.Children.IndexOf(fields[j]);
        (level.Children[a], level.Children[b]) = (level.Children[b], level.Children[a]);
        DrawFields((node, "head"));
        Changed(structure: true);
    }

    private void MoveMenu(Button button, StructureNode from, DefinitionUsage.Place place, StructureNode node)
    {
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        foreach (var (level, p, title, _) in Levels())
        {
            if (level == from) continue;
            var item = new MenuItem { Header = title, IsEnabled = !Placed(level, node.Name) };
            item.Click += (_, _) => MoveTo(new Dragged(node, from, place), level, before: null);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void RemoveField(StructureNode level, StructureNode node)
    {
        level.Children.Remove(node);
        _open.Remove(node);
        // A field placed nowhere else goes from the definition too.
        if (!_def.Structure.Descendants().Any(n => n.Level == StructureLevel.Field && n.Name == node.Name))
            _def.Fields.RemoveAll(f => f.Name == node.Name);
        DrawFields();
        Changed(structure: true);
    }

    /// <summary>A field's details, open below its heading.</summary>
    private FrameworkElement Details(StructureNode level, DefinitionUsage.Place place, StructureNode node, FieldDefinition field, int used, bool sub, Action summarise)
    {
        var details = new StackPanel { Margin = new Thickness(28, 8, 8, 6) };
        var anywhere = EntriesUsing(field);

        // The name: renaming one entries use renames it in them when the definition is saved (#57).
        var name = new TextBox { Text = field.Name, MaxLength = 100 };
        _focusable[(node, "name")] = name;
        if (anywhere > 0)
            details.Children.Add(Labelled(Strings.Def_FieldNameLabel, name, string.Format(CultureInfo.CurrentCulture, Strings.Def_NameFollows, anywhere)));
        else details.Children.Add(Labelled(Strings.Def_FieldNameLabel, name));
        name.TextChanged += (_, _) =>
        {
            var old = field.Name;
            var now = name.Text.Trim();
            if (now == old) return;
            // Renamed everywhere it is placed.
            foreach (var n in _def.Structure.Descendants().Where(n => n.Level == StructureLevel.Field && n.Name == old)) n.Name = now;
            field.Name = now;
            summarise();
            Changed(structure: false);
        };
        name.LostFocus += (_, _) => DrawFieldsLater();

        // The type: fixed once entries use the field.
        var type = new ComboBox { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 200 };
        foreach (var t in new[] { FieldType.Text, FieldType.Picklist, FieldType.Number, FieldType.Date, FieldType.Boolean, FieldType.Multimedia })
            type.Items.Add(new ComboBoxItem { Content = TypeName(new FieldDefinition { Name = "", Type = t }), Tag = t });
        type.SelectedItem = type.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (FieldType)i.Tag == field.Type) ?? type.Items[0];
        _focusable[(node, "type")] = type;
        type.SelectionChanged += (_, _) =>
        {
            if (type.SelectedItem is not ComboBoxItem { Tag: FieldType t } || t == field.Type) return;
            field.Type = t;
            // A yes/no field occurs once wherever it is, as in MultiTerm (#12).
            if (t == FieldType.Boolean)
                foreach (var n in _def.Structure.Descendants().Where(n => n.Level == StructureLevel.Field && n.Name == field.Name)) n.Multiple = false;
            DrawFields((node, "type"));
            Changed(structure: true);
        };
        if (anywhere > 0)
        {
            type.IsEnabled = false;
            details.Children.Add(Labelled(Strings.Def_Type, type, Strings.Def_TypeFixed));
        }
        else details.Children.Add(Labelled(Strings.Def_Type, type));

        if (field.Type == FieldType.Picklist) details.Children.Add(PicklistEditor(node, field));

        // Where the field also goes: its type and values are shared.
        var elsewhere = Levels().Where(l => l.Level != level && Placed(l.Level, field.Name)).Select(l => l.Title).ToList();
        if (elsewhere.Count > 0)
            details.Children.Add(new TextBlock { Text = string.Format(Strings.Def_AlsoAt, string.Join(", ", elsewhere)), Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, Margin = new Thickness(0, 0, 0, 10) });

        var required = new CheckBox { Content = Strings.Def_RequiredLong, IsChecked = node.Mandatory, Margin = new Thickness(0, 0, 0, 6) };
        required.Checked += (_, _) => { node.Mandatory = true; summarise(); Changed(structure: false); };
        required.Unchecked += (_, _) => { node.Mandatory = false; summarise(); Changed(structure: false); };
        var repeat = new CheckBox { Content = Strings.Def_CanRepeatLong, IsChecked = node.Multiple, Margin = new Thickness(0, 0, 0, 6) };
        if (field.Type == FieldType.Boolean)
        {
            repeat.IsEnabled = false;
            ToolTipService.SetShowOnDisabled(repeat, true);
            repeat.ToolTip = Strings.Def_BooleanOnce;
            AutomationProperties.SetHelpText(repeat, Strings.Def_BooleanOnce);
        }
        repeat.Checked += (_, _) => { node.Multiple = true; summarise(); Changed(structure: false); };
        repeat.Unchecked += (_, _) => { node.Multiple = false; summarise(); Changed(structure: false); };
        var history = new CheckBox { Content = Strings.Def_History, IsChecked = field.History, Margin = new Thickness(0, 0, 0, 10) };
        history.Checked += (_, _) => { field.History = true; Changed(structure: false); };
        history.Unchecked += (_, _) => { field.History = false; Changed(structure: false); };
        details.Children.Add(required);
        details.Children.Add(repeat);
        details.Children.Add(history);

        var description = new TextBox { Text = field.Description, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44 };
        description.TextChanged += (_, _) => { field.Description = description.Text; Changed(structure: false); };
        details.Children.Add(Labelled(Strings.Def_FieldDescription, description));

        // Sub-fields: fields inside this one (as a source inside a definition); one level deep.
        if (!sub)
        {
            var subs = node.Children.Where(c => c.Level == StructureLevel.Field).ToList();
            var subPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            subPanel.Children.Add(UiKit.Text(Strings.Def_SubFields.ToUpper(CultureInfo.CurrentCulture), "SectionLabel"));
            foreach (var s in subs) subPanel.Children.Add(FieldRow(node, place, s, subs, sub: true));
            subPanel.Children.Add(AddFieldButton(node, place, sub: true));
            details.Children.Add(subPanel);
        }
        return details;
    }

    /// <summary>After a field's name is typed: the Add field menus and the fields drawn again with it.</summary>
    private void DrawFieldsLater() => Dispatcher.BeginInvoke(() =>
    {
        // Keep the focus where it went (another field's box, a button) if it is still there afterwards.
        if (Keyboard.FocusedElement is DependencyObject d && _fields.IsAncestorOf(d)) return;
        DrawFields();
    }, DispatcherPriority.Background);

    private FrameworkElement PicklistEditor(StructureNode node, FieldDefinition field)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(new TextBlock { Text = Strings.Def_Values, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        for (var i = 0; i < field.Picklist.Count; i++)
        {
            var at = i;
            var value = field.Picklist[i];
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(actions, Dock.Right);
            var up = Small("ArrowDown", string.Format(Strings.Def_MoveUp, value), () => SwapValue(node, field, at, -1), rotate: 180);
            up.IsEnabled = at > 0;
            var down = Small("ArrowDown", string.Format(Strings.Def_MoveDown, value), () => SwapValue(node, field, at, +1));
            down.IsEnabled = at < field.Picklist.Count - 1;
            var inUse = ValueInUse(field, value);
            var rename = Small("Edit", string.Format(Strings.Def_RenameValue, value), () => { });
            var remove = Small("Close", string.Format(Strings.Def_RemoveValue, value), () => { });
            // One entries use asks what they get instead (#57).
            remove.Click += (_, _) =>
            {
                if (inUse) ValueMenu(remove, node, field, at);
                else RemoveValue(node, field, at, replacement: null);
            };
            if (inUse) remove.ToolTip = Strings.Def_ValueEntriesAsked;
            actions.Children.Add(up);
            actions.Children.Add(down);
            actions.Children.Add(rename);
            actions.Children.Add(remove);
            row.Children.Add(actions);
            var shown = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center, Content = new TextBlock { Text = value }.OwnDirection() };
            row.Children.Add(shown);
            // Renamed in place: Enter or leaving the box keeps the new name, Esc doesn't.
            rename.Click += (_, _) =>
            {
                var box = new TextBox { Text = value, MaxLength = 200 };
                AutomationProperties.SetName(box, string.Format(Strings.Def_RenameValue, value));
                var done = false;
                void Finish(bool keep)
                {
                    if (done) return;
                    done = true;
                    var now = box.Text.Trim();
                    if (keep && now.Length > 0 && now != value && !field.Picklist.Contains(now)) RenameValue(node, field, at, now);
                    else DrawFields((node, "value"));
                }
                box.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
                    else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
                };
                box.LostKeyboardFocus += (_, _) => Finish(true);
                shown.Content = box;
                Dispatcher.BeginInvoke(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
            };
            panel.Children.Add(row);
        }
        var add = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var box = new TextBox { MaxLength = 200 };
        AutomationProperties.SetName(box, Strings.Def_NewValue);
        box.ToolTip = Strings.Def_NewValueTip;
        _focusable[(node, "value")] = box;
        void AddValue()
        {
            var v = box.Text.Trim();
            if (v.Length == 0 || field.Picklist.Contains(v)) return;
            field.Picklist.Add(v);
            DrawFields((node, "value"));
            Changed(structure: true);
        }
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { AddValue(); e.Handled = true; } };
        var addButton = UiKit.Button("SecondaryButton", Strings.Def_AddValue, (_, _) => AddValue());
        addButton.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(addButton, Dock.Right);
        add.Children.Add(addButton);
        add.Children.Add(box);
        panel.Children.Add(add);
        return panel;
    }

    /// <summary>Renames a value; entries using it get the new name when the definition is saved (#57).</summary>
    private void RenameValue(StructureNode node, FieldDefinition field, int at, string now)
    {
        var old = field.Picklist[at];
        var names = _valueOrigin.TryGetValue(field, out var n) ? n : _valueOrigin[field] = new(StringComparer.Ordinal);
        var stored = StoredValue(field, old);
        names.Remove(old);
        if (now != stored) names[now] = stored;
        field.Picklist[at] = now;
        DrawFields((node, "value"));
        Changed(structure: true);
    }

    /// <summary>Removes a value; for one entries use, <paramref name="replacement"/> is what they get instead (null for none).</summary>
    private void RemoveValue(StructureNode node, FieldDefinition field, int at, string? replacement)
    {
        var value = field.Picklist[at];
        if (ValueInUse(field, value) && _fieldOrigin.TryGetValue(field, out var storedField))
            _replacements[(storedField, StoredValue(field, value))] = replacement;
        if (_valueOrigin.TryGetValue(field, out var names)) names.Remove(value);
        field.Picklist.RemoveAt(at);
        DrawFields((node, "value"));
        Changed(structure: true);
    }

    /// <summary>What entries with a value get when it is removed: another value of the list, or none (the field goes).</summary>
    private void ValueMenu(Button button, StructureNode node, FieldDefinition field, int at)
    {
        var value = field.Picklist[at];
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        menu.Items.Add(new MenuItem { Header = string.Format(Strings.Def_ValueReplaceTitle, value), IsEnabled = false });
        foreach (var other in field.Picklist.Where(v => v != value))
        {
            var item = new MenuItem { Header = other };
            item.Click += (_, _) => RemoveValue(node, field, at, other);
            menu.Items.Add(item);
        }
        var none = new MenuItem { Header = Strings.Def_ValueNothing };
        none.Click += (_, _) => RemoveValue(node, field, at, null);
        menu.Items.Add(none);
        menu.IsOpen = true;
    }

    private void SwapValue(StructureNode node, FieldDefinition field, int at, int by)
    {
        var to = at + by;
        if (to < 0 || to >= field.Picklist.Count) return;
        (field.Picklist[at], field.Picklist[to]) = (field.Picklist[to], field.Picklist[at]);
        DrawFields((node, "value"));
        Changed(structure: true);
    }

    // ---- checking and the preview ----

    private void Changed(bool structure)
    {
        _changed = true;
        Check();
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    /// <summary>What still stops Create or Save, shown beside the button.</summary>
    private List<string> Problems()
    {
        var problems = DefinitionCheck.Check(_def).Select(Describe).ToList();
        if (IsNew)
        {
            var path = _path.Text.Trim();
            if (path.Length == 0) problems.Add(Strings.Def_PathEmpty);
            else if (!path.EndsWith(".ttb", StringComparison.OrdinalIgnoreCase)) problems.Add(Strings.Def_PathNotTtb);
            else if (File.Exists(path)) problems.Add(string.Format(Strings.Def_PathExists, LanguageManager.Data(Path.GetFileName(path))));
        }
        return problems;
    }

    public static string Describe(DefinitionProblem p)
    {
        var text = Strings.ResourceManager.GetString("Dp_" + p.Kind, Strings.Culture) ?? p.Kind.ToString();
        return string.Format(CultureInfo.CurrentCulture, text, p.Values.Select(v => (object)LanguageManager.Data(v)).ToArray());
    }

    private void Check()
    {
        var problems = Problems();
        _primary.IsEnabled = problems.Count == 0;
        if (problems.Count == 0)
        {
            _note.Text = IsNew ? "" : Strings.Def_CloseElsewhere;
            _note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        }
        else
        {
            _note.Text = problems.Count == 1 ? problems[0] : string.Format(CultureInfo.CurrentCulture, Strings.Def_AndMore, problems[0], problems.Count - 1);
            _note.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        }
    }

    private FrameworkElement PreviewSection()
    {
        var panel = new DockPanel { Margin = new Thickness(16, 0, 0, 0) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var title = UiKit.Text(Strings.Def_Preview, "H3");
        title.VerticalAlignment = VerticalAlignment.Center;
        var choice = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var r in new[] { _previewEntry, _previewEditor })
        {
            r.Style = UiKit.Res<Style>("ToggleChip");
            r.Margin = new Thickness(6, 0, 0, 0);
            choice.Children.Add(r);
        }
        DockPanel.SetDock(choice, Dock.Right);
        head.Children.Add(choice);
        head.Children.Add(title);
        DockPanel.SetDock(head, Dock.Top);
        panel.Children.Add(head);
        var caption = new TextBlock { Text = Strings.Def_PreviewCaption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(caption, Dock.Top);
        panel.Children.Add(caption);
        var frame = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = _previewHost, ClipToBounds = true };
        frame.SetResourceReference(Border.BorderBrushProperty, "Border");
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        panel.Children.Add(frame);
        return new NamedGroup(Strings.Def_Preview) { Content = panel };
    }

    private void DrawPreview()
    {
        if (_def.Languages.Count == 0)
        {
            DropScratch();
            _previewHost.Content = UiKit.EmptyState("Termbase", Strings.Def_PreviewEmptyTitle, Strings.Def_PreviewEmptyText);
            return;
        }
        if (_previewEditor.IsChecked == true) DrawEditorPreview();
        else
        {
            DropScratch();
            var entry = Sample(_def);
            var options = new EntryRenderOptions
            {
                View = EntryViewKind.Full,
                FieldsPlace = EntryFieldsPlace.Above,
                TermbaseName = _def.Name,
                LanguageOrder = _def.Languages.Select(l => l.Name).ToList(),
            };
            var viewer = new FlowDocumentScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsToolBarVisible = false, Document = EntryRenderer.Render(entry, options, _ => null, _ => { }) };
            AutomationProperties.SetName(viewer, Strings.Def_Preview);
            AutomationProperties.SetName(viewer.Document, Strings.Def_Preview);
            _previewHost.Content = viewer;
        }
    }

    /// <summary>
    /// The editor as it will be: the real editor on a scratch termbase made from the definition as it stands.  Saving
    /// there changes nothing; the scratch termbase is made again for each change and removed with the window.
    /// </summary>
    private void DrawEditorPreview()
    {
        DropScratch();
        if (DefinitionCheck.Check(_def).Count > 0 || _def.Name.Length == 0)
        {
            _previewHost.Content = UiKit.EmptyState("Edit", Strings.Def_PreviewEmptyTitle, Strings.Def_PreviewEditorIncomplete);
            return;
        }
        try
        {
            _scratchFolder = Path.Combine(Path.GetTempPath(), "Vocabula", "Preview", Guid.NewGuid().ToString("N"));
            _scratch = TtbTermbase.Create(Path.Combine(_scratchFolder, "Preview.ttb"), _def.Clone());
            var open = new OpenTermbase(_scratch, OpenTermbase.Summarise(_scratch));
            var entry = EntryEditor.NewEntry(_scratch.Definition, _scratch.Definition.Languages);
            var editor = new EntryEditor(open, entry, isNew: true, user: "", _def.Languages.Select(l => l.Name).ToList(),
                new AppSettings { ReadOnly = true }, _ => DrawPreview(), () => DrawPreview());
            _previewHost.Content = editor;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TermbaseException or Microsoft.Data.Sqlite.SqliteException)
        {
            Log.Warn($"The editor preview could not be made: {ex.Message}");
            DropScratch();
            _previewHost.Content = UiKit.EmptyState("Warning", Strings.Def_PreviewEmptyTitle, Strings.Def_PreviewEditorIncomplete);
        }
    }

    private void DropScratch()
    {
        if (_scratch is null && _scratchFolder is null) return;
        _previewHost.Content = null;
        _scratch?.Dispose();
        _scratch = null;
        if (_scratchFolder is { } folder)
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        _scratchFolder = null;
    }

    /// <summary>A sample entry for the preview: a term in each language, and every field with a value of its type.</summary>
    private static Entry Sample(TermbaseDefinition def)
    {
        var entry = Entry.New();
        entry.Id = 1;
        string Value(string name) => def.Field(name)?.Type switch
        {
            FieldType.Picklist => def.Field(name)!.Picklist.FirstOrDefault() ?? "",
            FieldType.Number => (12).ToString(CultureInfo.InvariantCulture),
            FieldType.Date => FieldValues.FormatDate(DateTime.Today),
            FieldType.Boolean => FieldValues.BooleanTrue,
            FieldType.Multimedia => Strings.Def_SampleFile,
            _ => string.Format(CultureInfo.CurrentCulture, Strings.Def_SampleValue, name),
        };
        void Fill(StructureNode? level, Func<string, string, Field> add)
        {
            foreach (var node in level?.Children.Where(c => c.Level == StructureLevel.Field) ?? [])
            {
                if (node.Name.Length == 0) continue;
                var f = add(node.Name, Value(node.Name));
                foreach (var s in node.Children.Where(c => c.Level == StructureLevel.Field && c.Name.Length > 0))
                    f.AddSubField(s.Name, Value(s.Name));
            }
        }
        Fill(def.Structure, entry.AddField);
        foreach (var l in def.Languages)
        {
            var lg = entry.AddLanguage(l.Name, l.Locale);
            Fill(def.IndexLevel, lg.AddField);
            var term = lg.AddTerm(Strings.Def_SampleTerm);
            Fill(def.TermLevel, term.AddField);
        }
        return entry;
    }

    // ---- what the change does to the entries (#57) ----

    /// <summary>What the definition as it stands renames and removes of what the entries use, by stored names.</summary>
    private DefinitionChanges Changes()
    {
        var changes = new DefinitionChanges();
        // Languages: each stored one is still here (perhaps renamed) or was removed.
        foreach (var (now, stored) in _languageOrigin)
        {
            if (!_def.Languages.Any(l => ReferenceEquals(l, now))) continue;
            if (now.Name != stored.Name || !now.Locale.Equals(stored.Locale, StringComparison.OrdinalIgnoreCase))
                changes.LanguageRenames.Add(new LanguageRename(stored.Name, stored.Locale, now.Name, now.Locale));
        }
        foreach (var stored in _editing?.Termbase.Definition.Languages ?? [])
            if (!_languageOrigin.Any(p => p.Value.Name == stored.Name && _def.Languages.Any(l => ReferenceEquals(l, p.Key))))
                changes.RemovedLanguages.Add(stored.Name);

        // Fields: renamed or removed; then where entries use one it no longer goes; then picklist values.
        var current = _fieldOrigin.Where(p => _def.Fields.Any(f => ReferenceEquals(f, p.Key))).ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);
        foreach (var stored in _fieldOrigin.Values.Distinct(StringComparer.Ordinal))
        {
            if (!current.TryGetValue(stored, out var field)) { changes.RemovedFields.Add(stored); continue; }
            if (field.Name != stored) changes.FieldRenames[stored] = field.Name;
        }
        foreach (var ((stored, place), _) in _usage.Places)
            if (current.TryGetValue(stored, out var field) && !PlacedAt(field.Name, place)) changes.RemovedPlaces.Add((stored, place));
        foreach (var (stored, field) in current)
        {
            if (field.Type != FieldType.Picklist || !_usage.PicklistValues.TryGetValue(stored, out var used)) continue;
            foreach (var value in used)
            {
                var now = field.Picklist.FirstOrDefault(v => StoredValue(field, v) == value);
                if (now is not null)
                {
                    if (now != value) changes.Values.Add(new ValueChange(stored, value, now));
                }
                else if (_replacements.TryGetValue((stored, value), out var instead))
                    changes.Values.Add(new ValueChange(stored, value, instead is not null && field.Picklist.Contains(instead) ? instead : null));
            }
        }
        // Only what entries use needs saying; the rest is the definition alone.
        changes.RemovedLanguages.RemoveWhere(l => _usage.TermsIn(l) == 0);
        changes.RemovedFields.RemoveWhere(f => _usage.EntriesUsing(f) == 0);
        return changes;
    }

    /// <summary>Whether the structure places a field at a place: the entry, a language or term level, or inside a field.</summary>
    private bool PlacedAt(string field, DefinitionUsage.Place place) => place switch
    {
        DefinitionUsage.Place.Entry => Placed(_def.Structure, field),
        DefinitionUsage.Place.Language => _def.IndexLevel is { } i && Placed(i, field),
        DefinitionUsage.Place.Term => _def.TermLevel is { } t && Placed(t, field),
        _ => _def.Structure.Descendants().Any(n => n.Level == StructureLevel.Field && Placed(n, field)),
    };

    /// <summary>The preview's lines, worded.</summary>
    private List<string> Effects(DefinitionChanges changes)
    {
        if (_editing is null || changes.IsEmpty) return [];
        List<DefinitionEffect> effects;
        try { effects = _editing.Termbase.PreviewDefinition(changes); }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            Log.Warn($"Could not preview the definition change: {ex.Message}");
            return [];
        }
        return effects.Select(Describe).ToList();
    }

    public static string Describe(DefinitionEffect e)
    {
        var text = Strings.ResourceManager.GetString("Eff_" + e.Kind, Strings.Culture) ?? e.Kind.ToString();
        var place = e.Place is { } p ? Strings.ResourceManager.GetString("Eff_Place" + p, Strings.Culture) ?? p.ToString() : "";
        string D(string? v) => LanguageManager.Data(v ?? "");
        var count = e.Entries.ToString("N0", CultureInfo.CurrentCulture);
        return e.Kind switch
        {
            EffectKind.RenameLanguage or EffectKind.RenameField => string.Format(text, D(e.Name), D(e.To), count),
            EffectKind.RemoveLanguage or EffectKind.RemoveField => string.Format(text, D(e.Name), count),
            EffectKind.EntriesDeleted => string.Format(text, count),
            EffectKind.RemoveFieldAt => string.Format(text, D(e.Name), place, count),
            EffectKind.ChangeValue => string.Format(text, D(e.Field), D(e.Name), D(e.To), count),
            _ => string.Format(text, D(e.Field), D(e.Name), count),
        };
    }

    /// <summary>The "Changes to entries" section: shown while the definition renames or removes what entries use.</summary>
    private void DrawEffects()
    {
        if (_effectsSection is null) return;
        _effects.Children.Clear();
        var lines = Effects(Changes());
        foreach (var line in lines)
            _effects.Children.Add(new TextBlock { Text = "• " + line, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, Margin = new Thickness(0, 0, 0, 4) });
        _effectsSection.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- create or save ----

    private async Task Commit()
    {
        if (Problems().Count > 0) return;
        var changes = IsNew ? null : Changes();
        if (changes is { IsEmpty: false })
        {
            var lines = string.Join(Environment.NewLine, Effects(changes).Select(e => "• " + e));
            if (MessageDialog.Show(this, string.Format(Strings.Def_ConfirmChanges, lines), Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
        }
        _primary.IsEnabled = false;
        try
        {
            var path = IsNew ? Path.GetFullPath(_path.Text.Trim()) : null;
            if (await _commit(_def.Clone(), path, changes is { IsEmpty: false } ? changes : null))
            {
                _committed = true;
                DialogResult = true;
            }
        }
        finally
        {
            if (!_committed) Check();
        }
    }

    /// <summary>A field's heading line: opens and closes its details, and says so to screen readers.</summary>
    private sealed class FieldHeading : Button
    {
        private bool _open;

        public FieldHeading(bool open)
        {
            _open = open;
            Style = UiKit.Res<Style>("FoldHeading");
            Padding = new Thickness(4, 3, 4, 3);
            Click += (_, _) => { _open = !_open; Toggled?.Invoke(_open); };
            ToolTip = open ? Strings.Def_CloseDetails : Strings.Def_OpenDetails;
        }

        public event Action<bool>? Toggled;

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer(FieldHeading owner) : System.Windows.Automation.Peers.ButtonAutomationPeer(owner), System.Windows.Automation.Provider.IExpandCollapseProvider
        {
            public override object GetPattern(System.Windows.Automation.Peers.PatternInterface patternInterface) =>
                patternInterface == System.Windows.Automation.Peers.PatternInterface.ExpandCollapse ? this : base.GetPattern(patternInterface);

            public ExpandCollapseState ExpandCollapseState => owner._open ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

            public void Expand() { if (!owner._open) owner.OnClick(); }

            public void Collapse() { if (owner._open) owner.OnClick(); }
        }
    }
}
