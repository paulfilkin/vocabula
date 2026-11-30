using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Convert workspace (#19, TDD 4.6): glossaries and termbases converted in a batch.  Files: the files dropped or
/// added (folders by the files in them vocabula reads).  Output: a preset, the format, where the files go and what
/// happens to one already there, forced bilingual output, the termbase properties, and Convert.  Log: what each file
/// gave, saved beside the outputs.  The conversion is the library's <see cref="Converter"/>.
/// </summary>
public sealed partial class ConvertWorkspace : ContentControl
{
    private readonly AppSettings _settings;
    private readonly Action<string> _status;
    private readonly FoldPanel _filesPanel, _outputPanel, _logPanel;
    private readonly ListBox _files = new() { SelectionMode = SelectionMode.Extended, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly TextBlock _filesInfo = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _preset = new() { IsEditable = true, MinWidth = 180 };
    private readonly ComboBox _format = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly RadioButton _beside = new() { Content = Strings.Cnv_Beside, GroupName = "cnvWhere", Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton _inFolder = new() { Content = Strings.Cnv_InFolder, GroupName = "cnvWhere", Margin = new Thickness(0, 2, 0, 2) };
    private readonly TextBox _folder = new();
    private readonly ComboBox _existing = new();
    private readonly CheckBox _bilingual = new() { Content = Strings.Cnv_Bilingual, Margin = new Thickness(0, 10, 0, 0) };

    // Format settings (#81): what the chosen format can take.
    private readonly StackPanel _formatSettings = new();
    private readonly CheckBox _pictures = new() { Content = Strings.Cnv_Pictures, Margin = new Thickness(0, 2, 0, 2) };
    private readonly TextBlock _picturesNote = new() { FontSize = 12, Margin = new Thickness(22, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _sheet = new();
    private readonly CheckBox _sheetTags = new() { Content = Strings.Cnv_SheetTags, Margin = new Thickness(0, 2, 0, 2) };
    private readonly CheckBox _sheetHistory = new() { Content = Strings.Exp_HistoryColumns, Margin = new Thickness(0, 2, 0, 2) };
    private readonly CheckBox _sheetRows = new() { Content = Strings.Exp_RowPerSynonym, Margin = new Thickness(0, 2, 0, 2) };
    private readonly CheckBox _sheetGroup = new() { Content = Strings.Exp_Group, Margin = new Thickness(0, 2, 0, 2) };
    private readonly TextBox _sheetSeparator = new() { Width = 80, MaxLength = 5, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _formatNote = new() { FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _source = new(), _target = new();
    private readonly StackPanel _languages = new() { Margin = new Thickness(22, 4, 0, 0) };
    private readonly StackPanel _properties = new();
    // Merging and the content filter (#57).
    private readonly CheckBox _merge = new() { Content = Strings.Cnv_Merge, Margin = new Thickness(0, 12, 0, 0) };
    private readonly StackPanel _mergeOptions = new() { Margin = new Thickness(22, 4, 0, 0) };
    private readonly ComboBox _mergeMode = new();
    private readonly TextBox _mergeBy = new();
    private readonly CheckBox _subLanguages = new() { Content = Strings.Cnv_SubLanguages, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBox _master = new();
    private readonly TextBox _filter = new() { AcceptsReturn = false, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _filterState = new() { FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly TextBox _name = new(), _description = new(), _copyright = new();
    private readonly Button _convert;
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Hidden };
    private readonly TextBlock _state = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBox _log = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0), AcceptsReturn = true };
    private CancellationTokenSource? _cancel;
    private bool _quiet;

    // The formats, as the Export window lists them, with the termbases first (#19).
    private static readonly (ConvertFormat Format, Func<string> Label)[] Formats =
    [
        (ConvertFormat.Ttb, () => Strings.Cnv_FormatTtb),
        (ConvertFormat.Sdltb, () => Strings.Cnv_FormatSdltb),
        (ConvertFormat.MultiTermXml, () => Strings.Exp_FormatXml),
        (ConvertFormat.Excel, () => Strings.Exp_FormatExcel),
        (ConvertFormat.Csv, () => Strings.Exp_FormatCsv),
        (ConvertFormat.Txt, () => Strings.Exp_FormatTxt),
        (ConvertFormat.Tbx3Basic, () => Strings.Exp_FormatTbx3Basic),
        (ConvertFormat.Tbx3Min, () => Strings.Exp_FormatTbx3Min),
        (ConvertFormat.Tbx3Core, () => Strings.Exp_FormatTbx3Core),
        (ConvertFormat.Tbx2Basic, () => Strings.Exp_FormatTbx2Basic),
        (ConvertFormat.Tbx2, () => Strings.Exp_FormatTbx2),
        (ConvertFormat.Tbx2002, () => Strings.Exp_FormatTbx2002),
        (ConvertFormat.Utx, () => Strings.Exp_FormatUtx),
        (ConvertFormat.Tmx, () => Strings.Exp_FormatTmx),
    ];

    public ConvertWorkspace(AppSettings settings, Action<string> status)
    {
        _settings = settings;
        _status = status;
        Focusable = false;

        // Files.
        var addFiles = UiKit.Button("SecondaryButton", Strings.Cnv_AddFiles, (_, _) => AddFiles(), icon: "Plus");
        var addFolder = UiKit.Button("SecondaryButton", Strings.Cnv_AddFolder, (_, _) => AddFolder(), icon: "Open");
        var remove = UiKit.Button("GhostButton", Strings.Cnv_Remove, (_, _) => Remove(), icon: "Close");
        var clear = UiKit.Button("GhostButton", Strings.Cnv_Clear, (_, _) => { _files.Items.Clear(); ShowFiles(); }, icon: "Trash");
        Shortcuts.Show(addFiles, "Convert.Add", Strings.Cnv_AddFiles);
        foreach (var b in new[] { addFiles, addFolder, remove, clear }) b.Margin = new Thickness(0, 0, 6, 6);
        var fileButtons = new WrapPanel { Children = { addFiles, addFolder, remove, clear } };
        DockPanel.SetDock(fileButtons, Dock.Top);
        _filesInfo.Themed(TextBlock.ForegroundProperty, "Muted");
        DockPanel.SetDock(_filesInfo, Dock.Bottom);
        AutomationProperties.SetName(_files, Strings.Cnv_Files);
        var filesBody = new DockPanel { Margin = new Thickness(12, 10, 12, 12), Children = { fileButtons, _filesInfo, _files } };

        // Output.
        var page = new StackPanel { Margin = new Thickness(14, 10, 14, 14) };
        page.Children.Add(Heading(Strings.Cnv_Preset, 0));
        AutomationProperties.SetName(_preset, Strings.Cnv_Preset);
        _preset.SelectionChanged += (_, _) => { if (!_quiet && _preset.SelectedItem is ComboBoxItem { Tag: ConvertPreset p }) LoadPreset(p); };
        var savePreset = UiKit.Button("GhostButton", Strings.Cnv_SavePreset, (_, _) => SavePreset());
        var deletePreset = UiKit.Button("GhostButton", Strings.Cnv_DeletePreset, (_, _) => DeletePreset());
        DockPanel.SetDock(deletePreset, Dock.Right);
        DockPanel.SetDock(savePreset, Dock.Right);
        page.Children.Add(new DockPanel { Children = { deletePreset, savePreset, _preset } });
        page.Children.Add(Note(Strings.Cnv_PresetHint));

        page.Children.Add(Heading(Strings.Cnv_Format, 12));
        foreach (var (format, label) in Formats) _format.Items.Add(new ComboBoxItem { Content = label(), Tag = format });
        AutomationProperties.SetName(_format, Strings.Cnv_Format);
        _format.SelectionChanged += (_, _) => { if (!_quiet) Changed(); };
        page.Children.Add(_format);
        page.Children.Add(FormatSettings());
        page.Children.Add(FieldsSection());

        page.Children.Add(Heading(Strings.Cnv_Where, 12));
        page.Children.Add(_beside);
        page.Children.Add(_inFolder);
        var chooseFolder = UiKit.Button("SecondaryButton", Strings.Imp_Choose, (_, _) => ChooseFolder(), icon: "Open");
        chooseFolder.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(chooseFolder, Dock.Right);
        _folder.LeftToRight();
        AutomationProperties.SetName(_folder, Strings.Cnv_InFolder);
        page.Children.Add(new DockPanel { Margin = new Thickness(22, 2, 0, 0), Children = { chooseFolder, _folder } });
        foreach (var r in new[] { _beside, _inFolder }) r.Click += (_, _) => Changed();
        _folder.LostKeyboardFocus += (_, _) => Changed();

        page.Children.Add(Heading(Strings.Cnv_Existing, 12));
        foreach (var (value, label) in new[] { (ExistingFiles.Number, Strings.Cnv_Number), (ExistingFiles.Replace, Strings.Cnv_Replace), (ExistingFiles.Skip, Strings.Cnv_Skip) })
            _existing.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        AutomationProperties.SetName(_existing, Strings.Cnv_Existing);
        _existing.SelectionChanged += (_, _) => { if (!_quiet) Changed(); };
        page.Children.Add(_existing);

        _bilingual.Click += (_, _) => Changed();
        page.Children.Add(_bilingual);
        _languages.Children.Add(Heading(Strings.Cnv_Source, 4));
        _languages.Children.Add(_source);
        _languages.Children.Add(Heading(Strings.Cnv_Target, 6));
        _languages.Children.Add(_target);
        _languages.Children.Add(Note(Strings.Cnv_LanguageHint));
        AutomationProperties.SetName(_source, Strings.Cnv_Source);
        AutomationProperties.SetName(_target, Strings.Cnv_Target);
        foreach (var box in new[] { _source, _target }) { box.LeftToRight(); box.LostKeyboardFocus += (_, _) => Changed(); }
        page.Children.Add(_languages);

        _properties.Children.Add(Heading(Strings.Cnv_Properties, 12));
        _properties.Children.Add(Note(Strings.Cnv_PropertiesHint));
        foreach (var (box, label) in new[] { (_name, Strings.Cnv_Name), (_description, Strings.Cnv_Description), (_copyright, Strings.Cnv_Copyright) })
        {
            _properties.Children.Add(Heading(label, 6));
            AutomationProperties.SetName(box, label);
            box.LostKeyboardFocus += (_, _) => Changed();
            _properties.Children.Add(box);
        }
        page.Children.Add(_properties);

        // Merging into one (#57).
        _merge.Click += (_, _) => Changed();
        page.Children.Add(_merge);
        _mergeOptions.Children.Add(Heading(Strings.Cnv_MergeHow, 4));
        foreach (var (mode, label) in new[] { (MergeMode.Append, Strings.Cnv_MergeAppend), (MergeMode.Term, Strings.Cnv_MergeTerm), (MergeMode.Field, Strings.Cnv_MergeField) })
            _mergeMode.Items.Add(new ComboBoxItem { Content = label, Tag = mode });
        AutomationProperties.SetName(_mergeMode, Strings.Cnv_MergeHow);
        _mergeMode.SelectionChanged += (_, _) => { if (!_quiet) Changed(); };
        _mergeOptions.Children.Add(_mergeMode);
        _mergeBy.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetName(_mergeBy, Strings.Cnv_MergeBy);
        _mergeBy.ToolTip = Strings.Cnv_MergeBy;
        _mergeBy.LostKeyboardFocus += (_, _) => Changed();
        _mergeOptions.Children.Add(_mergeBy);
        _subLanguages.Click += (_, _) => Changed();
        _mergeOptions.Children.Add(_subLanguages);
        _mergeOptions.Children.Add(Heading(Strings.Cnv_Master, 8));
        var chooseMaster = UiKit.Button("SecondaryButton", Strings.Imp_Choose, (_, _) => ChooseMaster(), icon: "Open");
        chooseMaster.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(chooseMaster, Dock.Right);
        _master.LeftToRight();
        AutomationProperties.SetName(_master, Strings.Cnv_Master);
        _master.LostKeyboardFocus += (_, _) => Changed();
        _mergeOptions.Children.Add(new DockPanel { Children = { chooseMaster, _master } });
        _mergeOptions.Children.Add(Note(Strings.Cnv_MasterHint));
        page.Children.Add(_mergeOptions);

        // The content filter (#57), checked as it is typed.
        page.Children.Add(Heading(Strings.Cnv_Filter, 12));
        _filter.LeftToRight();
        AutomationProperties.SetName(_filter, Strings.Cnv_Filter);
        _filter.TextChanged += (_, _) => ShowFilter();
        _filter.LostKeyboardFocus += (_, _) => Changed();
        page.Children.Add(_filter);
        _filterState.Themed(TextBlock.ForegroundProperty, "Warning");
        AutomationProperties.SetLiveSetting(_filterState, AutomationLiveSetting.Polite);
        page.Children.Add(_filterState);
        page.Children.Add(Note(Strings.Cnv_FilterHint));

        _convert = UiKit.Button("PrimaryButton", Strings.Cnv_Convert, async (_, _) => await ConvertOrStop(), icon: "Convert");
        _convert.HorizontalAlignment = HorizontalAlignment.Left;
        Shortcuts.Show(_convert, "Convert.Run", Strings.Cnv_Convert);
        _state.Themed(TextBlock.ForegroundProperty, "Muted");
        AutomationProperties.SetLiveSetting(_state, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_progress, Strings.Cnv_Convert);
        var footer = new StackPanel { Margin = new Thickness(14, 10, 14, 12), Children = { _convert, _progress, _state } };
        var foot = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = footer }.Themed(Border.BorderBrushProperty, "Border");
        DockPanel.SetDock(foot, Dock.Bottom);
        var outputBody = new DockPanel { Children = { foot, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = page, Focusable = false } } };

        // Log.
        _log.Themed(TextBox.ForegroundProperty, "Ink");
        _log.Background = Brushes.Transparent;
        _log.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        _log.FontSize = 12;
        _log.LeftToRight();
        AutomationProperties.SetName(_log, Strings.Cnv_Log);
        var logBody = new Border { Padding = new Thickness(12, 10, 12, 12), Child = _log };

        _filesPanel = new FoldPanel { Key = "Files", Title = Strings.Cnv_Files, Icon = "Open", Side = FoldSide.Start, Size = new GridLength(360), MinSize = 260, CanRemove = true, Body = filesBody };
        _outputPanel = new FoldPanel { Key = "Output", Title = Strings.Cnv_Output, Icon = "Convert", Side = FoldSide.Start, MinSize = 320, CanRemove = true, Body = outputBody };
        _logPanel = new FoldPanel { Key = "Log", Title = Strings.Cnv_Log, Icon = "History", Side = FoldSide.End, Size = new GridLength(420), MinSize = 280, CanRemove = true, Body = logBody };
        Layout = new FoldLayout(settings, "Convert") { Margin = new Thickness(12) };
        Layout.SetPanels(_filesPanel, _outputPanel, _logPanel);
        Content = Layout;

        // Files and folders dropped anywhere on the workspace.
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && !IsBusy ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (!IsBusy && e.Data.GetData(DataFormats.FileDrop) is string[] paths) Add(paths);
        };
        KeyDown += (_, e) => Shortcuts.Run(e,
        [
            ("Convert.Run", async () => await ConvertOrStop()),
            ("Convert.Add", () => AddFiles()),
        ]);

        LoadPresets();
        Show(_settings.Convert.Current);
        ShowFiles();
        Running(false);
    }

    public FoldLayout Layout { get; }
    public bool IsBusy => _cancel is not null;

    /// <summary>
    /// Format settings (#81) under the format: pictures beside the file, for spreadsheets and TBX; for spreadsheets the
    /// headings' tags, history columns, a row per synonym, grouped field columns (Excel) and the separator; and what a
    /// format can't hold.  Shown for the formats they apply to (<see cref="ShowParts"/>), kept with presets.
    /// </summary>
    private FrameworkElement FormatSettings()
    {
        _formatSettings.Children.Add(Heading(Strings.Cnv_FormatSettings, 10));
        _formatSettings.Children.Add(_pictures);
        _picturesNote.Text = Strings.Cnv_PicturesHint;
        _picturesNote.Themed(TextBlock.ForegroundProperty, "Muted");
        _formatSettings.Children.Add(_picturesNote);
        foreach (var box in new[] { _sheetTags, _sheetHistory, _sheetRows, _sheetGroup }) _sheet.Children.Add(box);
        _sheet.Children.Add(Heading(Strings.Cnv_SheetSeparator, 6));
        _sheetSeparator.LeftToRight();
        AutomationProperties.SetName(_sheetSeparator, Strings.Cnv_SheetSeparator);
        _sheet.Children.Add(_sheetSeparator);
        _formatSettings.Children.Add(_sheet);
        _formatNote.Themed(TextBlock.ForegroundProperty, "Muted");
        _formatSettings.Children.Add(_formatNote);
        foreach (var box in new[] { _pictures, _sheetTags, _sheetHistory, _sheetRows, _sheetGroup }) box.Click += (_, _) => Changed();
        _sheetSeparator.LostKeyboardFocus += (_, _) => Changed();
        return _formatSettings;
    }

    private static TextBlock Heading(string text, double above) =>
        new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, above, 0, 4), TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Ink");

    private static TextBlock Note(string text) =>
        new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Muted");

    // ---- files ----

    /// <summary>Adds files and the files in folders vocabula can convert, each once.</summary>
    public void Add(IEnumerable<string> paths)
    {
        var have = _files.Items.OfType<ListBoxItem>().Select(i => (string)i.Tag).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            IEnumerable<string> found = Directory.Exists(path) ? Converter.FilesIn(path) : Converter.CanRead(path) && File.Exists(path) ? [path] : [];
            foreach (var file in found.Select(Path.GetFullPath).Where(have.Add))
            {
                var name = new TextBlock { Text = LanguageManager.Data(Path.GetFileName(file)), TextTrimming = TextTrimming.CharacterEllipsis };
                var folder = new TextBlock { Text = Path.GetDirectoryName(file), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis }.Themed(TextBlock.ForegroundProperty, "Muted").LeftToRight();
                var item = new ListBoxItem { Content = new StackPanel { Children = { name, folder } }, Tag = file, ToolTip = file };
                AutomationProperties.SetName(item, Path.GetFileName(file));
                _files.Items.Add(item);
            }
        }
        ShowFiles();
    }

    private void AddFiles()
    {
        if (IsBusy) return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Strings.Cnv_FileFilter, Multiselect = true, CheckFileExists = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Add(dialog.FileNames);
    }

    private void AddFolder()
    {
        if (IsBusy) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Add(dialog.FolderNames);
    }

    private void Remove()
    {
        if (IsBusy) return;
        foreach (var item in _files.SelectedItems.OfType<ListBoxItem>().ToList()) _files.Items.Remove(item);
        ShowFiles();
    }

    private List<string> Files => _files.Items.OfType<ListBoxItem>().Select(i => (string)i.Tag).ToList();

    private void ShowFiles()
    {
        _filesInfo.Text = _files.Items.Count == 0 ? Strings.Cnv_DropHint : string.Format(CultureInfo.CurrentCulture, Strings.Cnv_FileCount, _files.Items.Count);
        // The field list takes in what is new in the files (#83).
        SurveyFiles();
    }

    // ---- choices and presets ----

    private ConvertFormat Format => (_format.SelectedItem as ComboBoxItem)?.Tag is ConvertFormat f ? f : ConvertFormat.Excel;

    /// <summary>The choices on screen into the settings, saved; then what shows follows them.</summary>
    private void Changed()
    {
        _settings.Convert.Current = Choices();
        _settings.Save();
        ShowParts();
    }

    private ConvertChoices Choices() => new()
    {
        Format = Format.ToString(),
        UseFolder = _inFolder.IsChecked == true,
        Folder = _folder.Text.Trim(),
        Existing = ((_existing.SelectedItem as ComboBoxItem)?.Tag as ExistingFiles? ?? ExistingFiles.Number).ToString(),
        Bilingual = _bilingual.IsChecked == true,
        Source = _source.Text.Trim(),
        Target = _target.Text.Trim(),
        Name = _name.Text.Trim(),
        Description = _description.Text.Trim(),
        Copyright = _copyright.Text.Trim(),
        Merge = _merge.IsChecked == true,
        MergeMode = ((_mergeMode.SelectedItem as ComboBoxItem)?.Tag as MergeMode? ?? MergeMode.Append).ToString(),
        MergeLanguage = MergeModeChosen == MergeMode.Term ? _mergeBy.Text.Trim() : _settings.Convert.Current.MergeLanguage,
        MergeField = MergeModeChosen == MergeMode.Field ? _mergeBy.Text.Trim() : _settings.Convert.Current.MergeField,
        SubLanguages = _subLanguages.IsChecked == true,
        Master = _master.Text.Trim(),
        Filter = _filter.Text.Trim(),
        Pictures = _pictures.IsChecked == true,
        SheetTags = _sheetTags.IsChecked == true,
        SheetHistory = _sheetHistory.IsChecked == true,
        SheetRowPerSynonym = _sheetRows.IsChecked == true,
        SheetGroupFields = _sheetGroup.IsChecked == true,
        SheetSeparator = _sheetSeparator.Text.Length > 0 ? _sheetSeparator.Text : "|",
        Fields = _fieldList.Copy(),
    };

    private MergeMode MergeModeChosen => (_mergeMode.SelectedItem as ComboBoxItem)?.Tag as MergeMode? ?? MergeMode.Append;

    private void Show(ConvertChoices c)
    {
        _quiet = true;
        var format = Enum.TryParse<ConvertFormat>(c.Format, out var f) ? f : ConvertFormat.Excel;
        _format.SelectedItem = _format.Items.OfType<ComboBoxItem>().First(i => (ConvertFormat)i.Tag == format);
        _beside.IsChecked = !c.UseFolder;
        _inFolder.IsChecked = c.UseFolder;
        _folder.Text = c.Folder;
        var existing = Enum.TryParse<ExistingFiles>(c.Existing, out var e) ? e : ExistingFiles.Number;
        _existing.SelectedItem = _existing.Items.OfType<ComboBoxItem>().First(i => (ExistingFiles)i.Tag == existing);
        _bilingual.IsChecked = c.Bilingual;
        _source.Text = c.Source;
        _target.Text = c.Target;
        _name.Text = c.Name;
        _description.Text = c.Description;
        _copyright.Text = c.Copyright;
        _merge.IsChecked = c.Merge;
        var mode = Enum.TryParse<MergeMode>(c.MergeMode, out var m) ? m : MergeMode.Append;
        _mergeMode.SelectedItem = _mergeMode.Items.OfType<ComboBoxItem>().First(i => (MergeMode)i.Tag == mode);
        _mergeBy.Text = mode == MergeMode.Term ? c.MergeLanguage : mode == MergeMode.Field ? c.MergeField : "";
        _subLanguages.IsChecked = c.SubLanguages;
        _master.Text = c.Master;
        _filter.Text = c.Filter;
        _pictures.IsChecked = c.Pictures;
        _sheetTags.IsChecked = c.SheetTags;
        _sheetHistory.IsChecked = c.SheetHistory;
        _sheetRows.IsChecked = c.SheetRowPerSynonym;
        _sheetGroup.IsChecked = c.SheetGroupFields;
        _sheetSeparator.Text = c.SheetSeparator;
        _fieldList = c.Fields.Copy();
        ShowFieldsState();
        _quiet = false;
        ShowParts();
        ShowFilter();
    }

    /// <summary>Whether the filter reads; where it doesn't, said below it.</summary>
    private bool ShowFilter()
    {
        var text = _filter.Text.Trim();
        var error = text.Length == 0 ? null : ContentFilter.Check(text);
        _filterState.Text = error is null ? "" : LibraryText.Describe(error);
        _filterState.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        return error is null;
    }

    private void ChooseMaster()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Strings.Cnv_MasterFilter, CheckFileExists = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        _master.Text = dialog.FileName;
        Changed();
    }

    /// <summary>The bilingual languages while bilingual (UTX always is); the properties for a termbase or MultiTerm XML.</summary>
    private void ShowParts()
    {
        var utx = Format == ConvertFormat.Utx;
        _bilingual.IsEnabled = !utx;
        if (utx) _bilingual.IsChecked = true;
        _languages.Visibility = _bilingual.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _properties.Visibility = Format is ConvertFormat.Ttb or ConvertFormat.Sdltb or ConvertFormat.MultiTermXml ? Visibility.Visible : Visibility.Collapsed;
        _mergeOptions.Visibility = _merge.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _mergeBy.Visibility = MergeModeChosen == MergeMode.Append ? Visibility.Collapsed : Visibility.Visible;
        _subLanguages.IsEnabled = _merge.IsChecked == true;
        _folder.IsEnabled = _inFolder.IsChecked == true;
        // Format settings (#81).
        var sheet = Format is ConvertFormat.Excel or ConvertFormat.Csv or ConvertFormat.Txt;
        var names = sheet || Format is ConvertFormat.Tbx3Basic or ConvertFormat.Tbx3Min or ConvertFormat.Tbx2Basic or ConvertFormat.Tbx2 or ConvertFormat.Tbx2002;
        var bare = Format is ConvertFormat.Utx or ConvertFormat.Tmx or ConvertFormat.Tbx3Core;
        _pictures.Visibility = _picturesNote.Visibility = names ? Visibility.Visible : Visibility.Collapsed;
        _sheet.Visibility = sheet ? Visibility.Visible : Visibility.Collapsed;
        _sheetGroup.IsEnabled = Format == ConvertFormat.Excel;
        _formatNote.Text = bare ? Strings.Cnv_FormatBare
            : Format == ConvertFormat.MultiTermXml ? Strings.Exp_Media
            : Format is ConvertFormat.Ttb or ConvertFormat.Sdltb ? Strings.Cnv_FormatTermbase
            : "";
        _formatNote.Visibility = _formatNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LoadPresets()
    {
        _quiet = true;
        _preset.Items.Clear();
        foreach (var p in _settings.Convert.Presets.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
            _preset.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(p.Name), Tag = p });
        _preset.Text = _settings.Convert.Preset;
        _quiet = false;
    }

    private void LoadPreset(ConvertPreset preset)
    {
        _settings.Convert.Preset = preset.Name;
        Show(preset.Choices.Copy());
        Changed();
    }

    /// <summary>Save: the choices under the name typed, replacing a preset of that name.</summary>
    private void SavePreset()
    {
        var name = _preset.Text.Trim();
        if (name.Length == 0) { _preset.Focus(); return; }
        var presets = _settings.Convert.Presets;
        presets.RemoveAll(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
        presets.Add(new ConvertPreset { Name = name, Choices = Choices() });
        _settings.Convert.Preset = name;
        _settings.Save();
        // So a preset that goes missing can be traced (#85).
        Log.Info($"Convert preset saved: {name}; {presets.Count} presets.");
        LoadPresets();
        _status(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_PresetSaved, LanguageManager.Data(name)));
    }

    private void DeletePreset()
    {
        var name = _preset.Text.Trim();
        if (_settings.Convert.Presets.RemoveAll(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)) == 0) return;
        _settings.Convert.Preset = "";
        _settings.Save();
        Log.Info($"Convert preset deleted: {name}; {_settings.Convert.Presets.Count} presets.");
        LoadPresets();
        _preset.Text = "";
    }

    private void ChooseFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Strings.Cnv_ChooseFolder };
        if (Directory.Exists(_folder.Text.Trim())) dialog.InitialDirectory = _folder.Text.Trim();
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        _folder.Text = dialog.FolderName;
        _inFolder.IsChecked = true;
        Changed();
    }

    // ---- converting ----

    /// <summary>Convert (F5), or Stop while converting.</summary>
    public async Task ConvertOrStop()
    {
        if (IsBusy)
        {
            _cancel!.Cancel();
            return;
        }
        var files = Files;
        if (files.Count == 0)
        {
            _state.Text = Strings.Cnv_NoFiles;
            return;
        }
        Changed();
        var choices = _settings.Convert.Current;
        if (choices.UseFolder && choices.Folder.Length == 0)
        {
            ChooseFolder();
            if (_folder.Text.Trim().Length == 0) return;
            choices = _settings.Convert.Current;
        }
        if (!ShowFilter())
        {
            _state.Text = _filterState.Text;
            _filter.Focus();
            return;
        }
        var merge = choices.Merge
            ? new MergeOptions
            {
                Mode = Enum.TryParse<MergeMode>(choices.MergeMode, out var mode) ? mode : MergeMode.Append,
                Language = choices.MergeLanguage,
                Field = choices.MergeField,
                SubLanguages = choices.SubLanguages,
                Master = choices.Master.Length > 0 ? choices.Master : null,
            }
            : null;
        // A master termbase is changed in place: asked first.
        if (merge?.Master is { } master && MessageDialog.Show(Window.GetWindow(this),
                string.Format(CultureInfo.CurrentCulture, Strings.Cnv_MasterAsk, LanguageManager.Data(Path.GetFileName(master))), Strings.Ws_Convert,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        var options = new ConvertOptions
        {
            Filter = choices.Filter.Length > 0 ? ContentFilter.Parse(choices.Filter) : null,
            Format = Format,
            OutputFolder = choices.UseFolder ? choices.Folder : null,
            Existing = Enum.TryParse<ExistingFiles>(choices.Existing, out var e) ? e : ExistingFiles.Number,
            Bilingual = choices.Bilingual,
            Source = choices.Source,
            Target = choices.Target,
            Name = choices.Name,
            Description = choices.Description,
            Copyright = choices.Copyright,
            User = _settings.UserName,
            Pictures = choices.Pictures,
            Sheet = new SheetOptions(choices.SheetHistory, choices.SheetRowPerSynonym, choices.SheetGroupFields, choices.SheetTags, choices.SheetSeparator),
            Fields = choices.Fields.IsEmpty ? null : choices.Fields.Copy(),
        };
        var formatLabel = (_format.SelectedItem as ComboBoxItem)?.Content as string ?? Format.ToString();
        var log = new StringBuilder();
        void Line(string text)
        {
            log.AppendLine(text);
            _log.Text = log.ToString();
            _log.ScrollToEnd();
        }
        // What a format left out, and the pictures written beside an output (#81).
        void Notes(string name, ConvertedFile f)
        {
            if (f.Pictures > 0 && f.Outputs.Count > 0)
                Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogPictures, name, f.Pictures, Path.GetFileName(Pictures.Folder(f.Outputs[0]))));
            if (f.PicturesLeftOut > 0)
                Line(string.Format(CultureInfo.CurrentCulture, choices.Pictures || Format is ConvertFormat.Utx or ConvertFormat.Tmx or ConvertFormat.Tbx3Core ? Strings.Cnv_LogPicturesLeftOut : Strings.Cnv_LogPicturesNotWanted,
                    name, f.PicturesLeftOut, formatLabel));
            if (f.FieldsLeftOut is { Count: > 0 } fields)
                Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogFieldsLeftOut, name, formatLabel, string.Join(", ", fields)));
        }
        Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogStart, DateTime.Now.ToString("g", CultureInfo.CurrentCulture), files.Count, formatLabel));
        // The field list in effect (#83): what it holds and what it ignores.
        if (!choices.Fields.IsEmpty)
        {
            var ignored = choices.Fields.Rows.Where(r => r.Ignore).Select(r => r.Name).ToList();
            Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogFields, choices.Fields.Rows.Count(r => r.Kind == FieldKind.Language),
                choices.Fields.Rows.Count(r => r.Kind != FieldKind.Language), ignored.Count == 0 ? Strings.Cnv_LogFieldsNone : string.Join(", ", ignored)));
        }
        _cancel = new CancellationTokenSource();
        Running(true);
        var converted = 0;
        var failed = 0;
        var work = Path.Combine(Path.GetTempPath(), "Vocabula", "Convert");
        try
        {
            if (merge is not null)
            {
                // Merged: each file's reading, then the one output (or the master).
                _state.Text = string.Format(CultureInfo.CurrentCulture, Strings.Cnv_Converting, LanguageManager.Data(Path.GetFileName(files[0])), 1, files.Count);
                var token = _cancel.Token;
                var progress = new Progress<double>(p => _progress.Value = p);
                var (total, each) = await Task.Run(() => Converter.Merge(files, options, merge, work, progress, token), token);
                foreach (var f in each)
                {
                    var name = Path.GetFileName(f.Input);
                    if (f.Error is { } fileError)
                    {
                        failed++;
                        Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogError, name, fileError is TermbaseException fe ? LibraryText.Describe(fe) : fileError.Message));
                        continue;
                    }
                    converted++;
                    Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogMergeFile, name, f.Read, f.LeftOut));
                    if (f.Filtered > 0) Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogFiltered, name, f.Filtered));
                }
                if (total.Error is { } error)
                {
                    Log.Warn($"Merging: {error.Message}");
                    Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogError, Path.GetFileName(total.Input), error is TermbaseException te ? LibraryText.Describe(te) : error.Message));
                    converted = 0;
                    failed = files.Count;
                }
                else
                {
                    foreach (var skipped in total.Skipped)
                        Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogSkipped, Path.GetFileName(total.Input), Path.GetFileName(skipped)));
                    if (total.Outputs.Count > 0)
                        Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogMerged, total.Combined, total.Failed, total.Written,
                            string.Join(", ", total.Outputs.Select(Path.GetFileName))));
                    Notes(Path.GetFileName(total.Input), total);
                }
            }
            else for (var i = 0; i < files.Count; i++)
            {
                var file = files[i];
                _state.Text = string.Format(CultureInfo.CurrentCulture, Strings.Cnv_Converting, LanguageManager.Data(Path.GetFileName(file)), i + 1, files.Count);
                _progress.Value = (double)i / files.Count;
                var token = _cancel.Token;
                var result = await Task.Run(() => Converter.Convert(file, options, work, null, token), token);
                var name = Path.GetFileName(file);
                if (result.Error is { } error)
                {
                    failed++;
                    Log.Warn($"Converting {name}: {error.Message}");
                    Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogError, name, error is TermbaseException te ? LibraryText.Describe(te) : error.Message));
                    continue;
                }
                foreach (var skipped in result.Skipped)
                    Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogSkipped, name, Path.GetFileName(skipped)));
                if (result.Outputs.Count == 0) continue;
                converted++;
                Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogFile, name, result.Read, result.LeftOut, result.Failed, result.Written,
                    string.Join(", ", result.Outputs.Select(Path.GetFileName))));
                if (result.Filtered > 0) Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogFiltered, name, result.Filtered));
                Notes(name, result);
            }
        }
        catch (OperationCanceledException)
        {
            Line(Strings.Cnv_LogStopped);
        }
        finally
        {
            _cancel = null;
            Running(false);
        }
        // The log beside the outputs: in the output folder, or the first file's.
        var logFolder = options.OutputFolder ?? Path.GetDirectoryName(files[0])!;
        var logPath = Path.Combine(logFolder, $"vocabula convert {DateTime.Now:yyyy-MM-dd HHmmss}.log");
        Line(string.Format(CultureInfo.CurrentCulture, Strings.Cnv_LogEnd, converted, failed, logPath));
        try
        {
            Directory.CreateDirectory(logFolder);
            File.WriteAllText(logPath, log.ToString(), new UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not write the conversion log {logPath}: {ex.Message}");
        }
        var done = string.Format(CultureInfo.CurrentCulture, Strings.Cnv_Done, converted, failed);
        _state.Text = done;
        _status(done);
    }

    private void Running(bool running)
    {
        _convert.Content = running ? UiKit.IconText("Stop", Strings.Ex_Stop) : UiKit.IconText("Convert", Strings.Cnv_Convert);
        AutomationProperties.SetName(_convert, running ? Strings.Ex_Stop : Strings.Cnv_Convert);
        _progress.Visibility = running ? Visibility.Visible : Visibility.Hidden;
        _filesPanel.IsEnabled = !running;
        foreach (var c in new UIElement[] { _preset, _format, _beside, _inFolder, _folder, _existing, _bilingual, _languages, _properties, _merge, _mergeOptions, _filter }) c.IsEnabled = !running;
        if (!running) ShowParts();
    }

    /// <summary>
    /// --convert: the files added and converted with the choices as they are, for check pictures; with --convert-merge,
    /// merged by a shared term in that language and filtered by --convert-filter (#57).
    /// </summary>
    internal async Task ConvertForCheck(IEnumerable<string> files, string? mergeLanguage = null, string? filter = null)
    {
        Add(files);
        if (mergeLanguage is not null || filter is not null)
        {
            var c = Choices();
            if (mergeLanguage is not null)
            {
                c.Merge = true;
                c.MergeMode = nameof(MergeMode.Term);
                c.MergeLanguage = mergeLanguage;
                c.SubLanguages = true;
            }
            if (filter is not null) c.Filter = filter;
            Show(c);
        }
        await ConvertOrStop();
    }
}
