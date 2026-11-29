using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// Import a file into an open termbase (#81, #82, TDD 4, 9.15 and 9.16): the file (MultiTerm XML or a spreadsheet), for a
/// spreadsheet where each column goes, how its entries find the termbase's (not at all, by entry number, or by a term in
/// a language), and what happens to those that match and those that don't.  The file is compared with the termbase as
/// soon as these are chosen, and the summary says what an import would do and what the termbase has no place for.
/// Import writes it in one go and offers Undo in the status bar.
/// </summary>
public sealed class ImportWindow : Window
{
    private readonly OpenTermbase _open;
    private readonly AppSettings _settings;
    private readonly Action<BatchUndo, string> _offerUndo;
    private TtbTermbase Tb => _open.Termbase;

    private readonly TextBox _file = new() { MinWidth = 300, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly RadioButton _asNew = new() { Content = Strings.Imp_MatchNone, GroupName = "match", IsChecked = true, Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton _byNumber = new() { Content = Strings.Imp_MatchNumber, GroupName = "match", Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton _byTerm = new() { Content = Strings.Imp_MatchTerm, GroupName = "match", VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _termLanguage = new() { Margin = new Thickness(8, 0, 0, 0), MinWidth = 140, VerticalAlignment = VerticalAlignment.Center };
    private readonly RadioButton _merge = new() { Content = Strings.Imp_Merge, GroupName = "matched", IsChecked = true, Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton _overwrite = new() { Content = Strings.Imp_Overwrite, GroupName = "matched", Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton _leave = new() { Content = Strings.Imp_Leave, GroupName = "matched", Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton _add = new() { Content = Strings.Imp_Add, GroupName = "unmatched", IsChecked = true, Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton _skip = new() { Content = Strings.Imp_Skip, GroupName = "unmatched", Margin = new Thickness(0, 2, 0, 2) };
    private readonly StackPanel _matchedChoices = new(), _unmatchedChoices = new();
    // A spreadsheet's columns (#82): each header, an example and where it goes.
    private readonly StackPanel _columnsSection = new() { Visibility = Visibility.Collapsed };
    private readonly Grid _columns = new();
    private readonly TextBox _separator = new() { Width = 48, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private SheetTable? _table;
    private string? _tablePath;
    private List<SheetColumn> _mapping = [];
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
    private readonly StackPanel _notes = new();
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Hidden };
    private readonly Button _import, _close;
    private ImportComparison? _comparison;
    private CancellationTokenSource? _work;
    private bool _running;

    public ImportWindow(OpenTermbase open, AppSettings settings, Action<BatchUndo, string> offerUndo, string? file = null)
    {
        _open = open;
        _settings = settings;
        _offerUndo = offerUndo;
        Title = string.Format(Strings.Imp_Title, LanguageManager.Data(open.Summary.Name));
        Width = 640;
        SizeToContent = SizeToContent.Height;
        MinWidth = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        AutomationProperties.SetName(_file, Strings.Imp_File);
        _file.LeftToRight();
        var choose = UiKit.Button("SecondaryButton", Strings.Imp_Choose, (_, _) => Choose(), icon: "Open");
        var fileRow = new DockPanel();
        DockPanel.SetDock(choose, Dock.Right);
        fileRow.Children.Add(choose);
        fileRow.Children.Add(_file);

        // The columns of a spreadsheet, and the separator inside its cells.
        var columnsScroll = new ScrollViewer { Content = _columns, MaxHeight = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var columnsBox = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 4, 8, 4), Child = columnsScroll };
        columnsBox.SetResourceReference(Border.BorderBrushProperty, "Border");
        var columnsNote = new TextBlock { Text = Strings.Imp_ColumnsNote, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        columnsNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _separator.Text = settings.SheetSeparator;
        AutomationProperties.SetName(_separator, Strings.Imp_Separator);
        _separator.LeftToRight();
        var separatorRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        separatorRow.Children.Add(new TextBlock { Text = Strings.Imp_Separator, VerticalAlignment = VerticalAlignment.Center });
        separatorRow.Children.Add(_separator);
        _columnsSection.Children.Add(Label(Strings.Imp_Columns));
        _columnsSection.Children.Add(columnsNote);
        _columnsSection.Children.Add(columnsBox);
        _columnsSection.Children.Add(separatorRow);
        _separator.LostFocus += async (_, _) =>
        {
            if (_separator.Text == _settings.SheetSeparator) return;
            _settings.SheetSeparator = _separator.Text;
            _settings.Save();
            await Compare();
        };

        foreach (var index in Tb.Indexes) _termLanguage.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(index.Name), Tag = index.Name });
        _termLanguage.SelectedIndex = _termLanguage.Items.Count > 0 ? 0 : -1;
        AutomationProperties.SetName(_termLanguage, Strings.Imp_TermLanguage);
        var termRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        termRow.Children.Add(_byTerm);
        termRow.Children.Add(_termLanguage);
        var match = new StackPanel { Children = { _asNew, _byNumber, termRow } };
        _matchedChoices.Children.Add(_merge);
        _matchedChoices.Children.Add(_overwrite);
        _matchedChoices.Children.Add(_leave);
        _unmatchedChoices.Children.Add(_add);
        _unmatchedChoices.Children.Add(_skip);

        var summaryBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 14, 0, 0), Child = new StackPanel { Children = { _summary, _notes } } };
        summaryBox.SetResourceReference(Border.BackgroundProperty, "BrandSoft");
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_progress, Strings.Imp_Heading);

        _import = UiKit.Button("PrimaryButton", Strings.Imp_Import, async (_, _) => await Import());
        _import.IsDefault = true;
        _import.IsEnabled = false;
        _import.MinWidth = 90;
        _close = UiKit.Button("SecondaryButton", Strings.Batch_Close, (_, _) => { if (_running) _work?.Cancel(); else Close(); });
        _close.IsCancel = true;
        _close.MinWidth = 90;
        _close.Margin = new Thickness(8, 0, 0, 0);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { _import, _close } };

        var heading = UiKit.Text(Strings.Imp_Heading, "H3");
        heading.Margin = new Thickness(0, 0, 0, 10);
        var form = new StackPanel
        {
            Children =
            {
                heading,
                Label(Strings.Imp_File), fileRow,
                _columnsSection,
                Label(Strings.Imp_MatchLabel), match,
                Label(Strings.Imp_MatchedLabel), _matchedChoices,
                Label(Strings.Imp_UnmatchedLabel), _unmatchedChoices,
                summaryBox, _progress, footer,
            },
        };
        var frame = new Border { Padding = new Thickness(20, 16, 20, 16), Child = form };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Content = frame;
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.ImportExport);

        // At the start of the line, which mirrors with the interface.
        foreach (var radio in new[] { _asNew, _byNumber, _byTerm, _merge, _overwrite, _leave, _add, _skip }) radio.HorizontalAlignment = HorizontalAlignment.Left;
        foreach (var radio in new[] { _asNew, _byNumber, _byTerm }) radio.Checked += async (_, _) => await Compare();
        _termLanguage.SelectionChanged += async (_, _) => { if (_byTerm.IsChecked == true) await Compare(); };
        foreach (var radio in new[] { _merge, _overwrite, _leave, _add, _skip }) radio.Checked += (_, _) => ShowSummary();
        _file.LostFocus += async (_, _) => { if (_file.Text.Trim() != _comparison?.File) await Compare(); };
        Closing += (_, e) =>
        {
            // Closing while importing stops it first; nothing is written.
            if (_running) { _work?.Cancel(); e.Cancel = true; }
            else _work?.Cancel();
        };
        _file.Text = file ?? "";
        Loaded += async (_, _) =>
        {
            if (_file.Text.Length > 0) await Compare();
            else ShowSummary();
            _file.Focus();
        };
    }

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };

    // ---- a spreadsheet's columns (#82) ----

    /// <summary>The key a mapping is kept under: the headers, lower case, in order.</summary>
    private static string MappingKey(IEnumerable<string> headers) => string.Join("\u001f", headers.Select(h => h.Trim().ToLowerInvariant()));

    private static string Encode(SheetColumn c) => $"{c.Kind}|{c.Language}|{c.Field}";

    private static SheetColumn? Decode(string text)
    {
        var parts = text.Split('|');
        return parts.Length == 3 && Enum.TryParse<ColumnKind>(parts[0], out var kind)
            ? new SheetColumn(kind, parts[1].Length == 0 ? null : parts[1], parts[2].Length == 0 ? null : parts[2])
            : null;
    }

    /// <summary>The mapping kept for files with these headers, or the one guessed from them.</summary>
    private List<SheetColumn> MappingFor(SheetTable table)
    {
        if (_settings.SheetMappings.TryGetValue(MappingKey(table.Headers), out var kept) && kept.Count == table.Headers.Count
            && kept.Select(Decode).ToList() is var decoded && decoded.All(c => c is not null))
            return decoded.Select(c => c!).ToList();
        return Spreadsheet.Guess(table.Headers, Tb.Definition);
    }

    /// <summary>Where a column can go in this termbase: left out, the entry number, history, terms in each language, and each field where the definition places it.</summary>
    private List<(SheetColumn Column, string Label)> Targets()
    {
        var def = Tb.Definition;
        var list = new List<(SheetColumn, string)>
        {
            (new SheetColumn(ColumnKind.Ignore), Strings.Imp_ColLeaveOut),
            (new SheetColumn(ColumnKind.EntryNumber), Strings.Imp_ColEntryNumber),
        };
        foreach (var l in def.Languages) list.Add((new SheetColumn(ColumnKind.Term, l.Name), string.Format(Strings.Imp_ColTerms, LanguageManager.Data(l.Name))));
        foreach (var n in Terminology.Definition.EntryValidator.FieldsAt(def.Structure))
            list.Add((new SheetColumn(ColumnKind.EntryField, null, n.Name), string.Format(Strings.Imp_ColEntryField, LanguageManager.Data(n.Name))));
        foreach (var l in def.Languages)
        {
            if (def.IndexLevel is { } index)
                foreach (var n in Terminology.Definition.EntryValidator.FieldsAt(index))
                    list.Add((new SheetColumn(ColumnKind.LanguageField, l.Name, n.Name), string.Format(Strings.Imp_ColLanguageField, LanguageManager.Data(n.Name), LanguageManager.Data(l.Name))));
            if (def.TermLevel is { } term)
                foreach (var n in Terminology.Definition.EntryValidator.FieldsAt(term))
                    list.Add((new SheetColumn(ColumnKind.TermField, l.Name, n.Name), string.Format(Strings.Imp_ColTermField, LanguageManager.Data(n.Name), LanguageManager.Data(l.Name))));
        }
        foreach (var name in def.Structure.Descendants().Where(n => n.Level == Terminology.Definition.StructureLevel.Field).SelectMany(n => Terminology.Definition.EntryValidator.FieldsAt(n)).Select(n => n.Name).Distinct())
            list.Add((new SheetColumn(ColumnKind.SubField, null, name), string.Format(Strings.Imp_ColSubField, LanguageManager.Data(name))));
        list.Add((new SheetColumn(ColumnKind.CreatedBy), Strings.Imp_ColCreatedBy));
        list.Add((new SheetColumn(ColumnKind.CreatedOn), Strings.Imp_ColCreatedOn));
        list.Add((new SheetColumn(ColumnKind.ChangedBy), Strings.Imp_ColChangedBy));
        list.Add((new SheetColumn(ColumnKind.ChangedOn), Strings.Imp_ColChangedOn));
        return list;
    }

    /// <summary>A row for each column: its header, an example from its first values, and where it goes.</summary>
    private void ShowColumns()
    {
        _columns.Children.Clear();
        _columns.RowDefinitions.Clear();
        _columns.ColumnDefinitions.Clear();
        if (_table is not { } table) { _columnsSection.Visibility = Visibility.Collapsed; return; }
        _columnsSection.Visibility = Visibility.Visible;
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 100 });
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 100 });
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star), MinWidth = 180 });
        void Cell(UIElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            _columns.Children.Add(element);
        }
        _columns.RowDefinitions.Add(new RowDefinition());
        foreach (var (text, column) in new[] { (Strings.Imp_ColHeader, 0), (Strings.Imp_ColExample, 1), (Strings.Imp_ColTarget, 2) })
        {
            var head = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 8, 4) };
            head.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Cell(head, 0, column);
        }
        var targets = Targets();
        for (var i = 0; i < table.Headers.Count; i++)
        {
            _columns.RowDefinitions.Add(new RowDefinition());
            var header = table.Headers[i];
            Cell(new TextBlock { Text = header.Length == 0 ? "–" : header, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2), ToolTip = header }, i + 1, 0);
            var index = i;
            var example = string.Join(" · ", table.Rows.Select(r => r[index].Trim()).Where(v => v.Length > 0).Take(3));
            var sample = new TextBlock { Text = example, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2), ToolTip = example.Length == 0 ? null : example };
            sample.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Cell(sample, i + 1, 1);
            var box = new ComboBox { Margin = new Thickness(0, 2, 0, 2), MinWidth = 180 };
            AutomationProperties.SetName(box, string.Format(Strings.Imp_ColTargetOf, header));
            var current = _mapping[i];
            foreach (var (column, label) in targets) box.Items.Add(new ComboBoxItem { Content = label, Tag = column });
            var chosen = box.Items.Cast<ComboBoxItem>().FirstOrDefault(item => Equals(item.Tag, current));
            if (chosen is null)
            {
                // A language or field this termbase doesn't have: shown as it is, and left out when compared.
                chosen = new ComboBoxItem { Content = string.Format(Strings.Imp_ColMissing, LanguageManager.Data(current.Field ?? current.Language ?? header)), Tag = current };
                box.Items.Insert(1, chosen);
            }
            box.SelectedItem = chosen;
            box.SelectionChanged += async (_, _) =>
            {
                if (box.SelectedItem is not ComboBoxItem { Tag: SheetColumn picked }) return;
                _mapping[index] = picked;
                _settings.SheetMappings[MappingKey(table.Headers)] = _mapping.Select(Encode).ToList();
                _settings.Save();
                await Compare(rereadTable: false);
            };
            Cell(box, i + 1, 2);
        }
    }

    private void Choose()
    {
        var dialog = new OpenFileDialog { Title = Strings.Imp_ChooseTitle, Filter = Strings.Imp_FileFilter, CheckFileExists = true };
        if (_file.Text.Trim() is { Length: > 0 } current && Path.GetDirectoryName(current) is { Length: > 0 } folder && Directory.Exists(folder))
            dialog.InitialDirectory = folder;
        if (dialog.ShowDialog(this) != true) return;
        _file.Text = dialog.FileName;
        _ = Compare();
    }

    private ImportOptions Options() =>
        _byNumber.IsChecked == true ? new ImportOptions(ImportMatch.EntryNumber)
        : _byTerm.IsChecked == true ? new ImportOptions(ImportMatch.Term, (_termLanguage.SelectedItem as ComboBoxItem)?.Tag as string)
        : new ImportOptions(ImportMatch.AddAsNew);

    /// <summary>Reads the file and compares it with the termbase; nothing is written.  A spreadsheet is read once and its columns shown.</summary>
    internal async Task Compare(bool rereadTable = true)
    {
        if (_running) return;
        _work?.Cancel();
        _comparison = null;
        var path = _file.Text.Trim();
        if (path.Length == 0 || !File.Exists(path))
        {
            ShowSummary(path.Length == 0 ? null : string.Format(Strings.Imp_NoFile, LanguageManager.Data(Path.GetFileName(path))));
            return;
        }
        var cancel = _work = new CancellationTokenSource();
        var options = Options();
        var table = ExchangeFormats.Of(path) is { } format && ExchangeFormats.IsTable(format);
        if (!table) { _table = null; _tablePath = null; ShowColumns(); }
        _summary.Text = Strings.Imp_Reading;
        _notes.Children.Clear();
        _import.IsEnabled = false;
        var read = new Progress<int>(n => { if (!cancel.IsCancellationRequested) _summary.Text = string.Format(CultureInfo.CurrentCulture, Strings.Imp_ReadingCount, n.ToString("N0", CultureInfo.CurrentCulture)); });
        try
        {
            if (table && (rereadTable || _table is null || _tablePath != path))
            {
                _table = await Task.Run(() => SheetTable.Read(path, cancel.Token), cancel.Token);
                _tablePath = path;
                _mapping = MappingFor(_table);
                ShowColumns();
            }
            var sheet = table ? _table : null;
            var mapping = _mapping.ToList();
            var separator = _settings.SheetSeparator;
            var comparison = await Task.Run(() => sheet is not null
                ? TermbaseImport.Compare(Tb, Spreadsheet.ToConcepts(sheet, mapping, Tb.Definition, separator, cancel.Token), path, options, read, cancel.Token)
                : TermbaseImport.Compare(Tb, path, options, read, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested) return;
            _comparison = comparison;
            ShowSummary();
        }
        catch (OperationCanceledException) { }
        catch (TermbaseException ex)
        {
            Log.Warn($"Import from {Path.GetFileName(path)}: {ex.Message}");
            if (!cancel.IsCancellationRequested) ShowSummary(LibraryText.Describe(ex));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Import from {Path.GetFileName(path)}: {ex.Message}");
            if (!cancel.IsCancellationRequested) ShowSummary(string.Format(Strings.Imp_FileUnreadable, LanguageManager.Data(Path.GetFileName(path)), ex.Message));
        }
    }

    /// <summary>The summary of the comparison for the choices made, or a problem; Import is offered when it would change something.</summary>
    private void ShowSummary(string? problem = null)
    {
        var addAsNew = _asNew.IsChecked == true;
        _matchedChoices.IsEnabled = !addAsNew;
        _unmatchedChoices.IsEnabled = !addAsNew;
        _notes.Children.Clear();
        if (_comparison is not { } c)
        {
            _summary.Text = problem ?? Strings.Imp_ChooseFile;
            _summary.SetResourceReference(TextBlock.ForegroundProperty, problem is null ? "Ink" : "Danger");
            _import.IsEnabled = false;
            return;
        }
        _summary.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
        int fresh = c.Count(ImportChangeKind.New), changed = c.Count(ImportChangeKind.Changed), same = c.Count(ImportChangeKind.Unchanged), ambiguous = c.Count(ImportChangeKind.Ambiguous);
        _summary.Text = c.Read == 0 ? Strings.Imp_NoEntries
            : addAsNew ? string.Format(CultureInfo.CurrentCulture, Strings.Imp_SummaryNew, N(c.Read), N(fresh))
            : string.Format(CultureInfo.CurrentCulture, Strings.Imp_Summary, N(c.Read), N(fresh), N(changed), N(same));
        if (ambiguous > 0) Note(string.Format(CultureInfo.CurrentCulture, Strings.Imp_Ambiguous, N(ambiguous)));
        if (c.OnlyInTermbase.Count > 0) Note(string.Format(CultureInfo.CurrentCulture, Strings.Imp_OnlyInTermbase, N(c.OnlyInTermbase.Count)));
        if (c.Empty > 0) Note(string.Format(CultureInfo.CurrentCulture, Strings.Imp_Empty, N(c.Empty)));
        if (c.LeftOutLanguages.Count > 0) Note(string.Format(CultureInfo.CurrentCulture, Strings.Imp_LeftOutLanguages, Items(c.LeftOutLanguages)), warn: true);
        if (c.LeftOutFields.Count > 0) Note(string.Format(CultureInfo.CurrentCulture, Strings.Imp_LeftOutFields, Items(c.LeftOutFields)), warn: true);
        if (c.MissingFiles > 0) Note(string.Format(CultureInfo.CurrentCulture, Strings.Imp_MissingFiles, N(c.MissingFiles), LanguageManager.Data(Path.GetFileName(c.MediaFolder))), warn: true);

        var writes = (addAsNew || _add.IsChecked == true ? fresh : 0) + (!addAsNew && _leave.IsChecked != true ? changed : 0);
        _import.IsEnabled = writes > 0 && !_running;
    }

    private static string Items(IReadOnlyDictionary<string, int> counts) =>
        string.Join(CultureInfo.CurrentCulture.TextInfo.ListSeparator + " ",
            counts.Select(kv => string.Format(CultureInfo.CurrentCulture, Strings.Imp_LeftOutItem, LanguageManager.Data(kv.Key), kv.Value)));

    private void Note(string text, bool warn = false)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, warn ? "Warning" : "Muted");
        _notes.Children.Add(t);
    }

    /// <summary>Writes the comparison as chosen, in one go, and offers Undo in the status bar.</summary>
    internal async Task Import()
    {
        if (_comparison is not { } comparison || _running) return;
        var addAsNew = _asNew.IsChecked == true;
        var matched = addAsNew ? ImportMatchAction.Leave : _overwrite.IsChecked == true ? ImportMatchAction.Overwrite : _leave.IsChecked == true ? ImportMatchAction.Leave : ImportMatchAction.Merge;
        var unmatched = addAsNew || _add.IsChecked == true ? ImportNewAction.Add : ImportNewAction.Leave;
        var cancel = _work = new CancellationTokenSource();
        Running(true);
        var progress = new Progress<double>(p => _progress.Value = p);
        try
        {
            var result = await Task.Run(() => Tb.ApplyImport(comparison, matched, unmatched, _settings.UserName, progress, cancel.Token));
            Log.Info($"Imported {Path.GetFileName(comparison.File)} into {Path.GetFileName(_open.Path)}: {result.Added} added, {result.Merged} merged, {result.Overwritten} overwritten, {result.Unchanged + result.Left + result.Ambiguous} left.");
            var text = string.Format(CultureInfo.CurrentCulture, Strings.Imp_Done, LanguageManager.Data(_open.Summary.Name),
                result.Added, result.Merged, result.Overwritten, result.Unchanged + result.Left + result.Ambiguous);
            _offerUndo(result.Undo, text);
            Running(false);
            Close();
        }
        catch (OperationCanceledException)
        {
            Running(false);
            ShowSummary();
            _summary.Text = Strings.Imp_Stopped;
        }
        catch (EntryChangedException ex)
        {
            Running(false);
            MessageDialog.Show(this, string.Format(Strings.Imp_ChangedSince, ex.EntryId), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            await Compare();
        }
        catch (TermbaseException ex)
        {
            Log.Warn($"Import into {Path.GetFileName(_open.Path)}: {ex.Message}");
            Running(false);
            MessageDialog.Show(this, LibraryText.Describe(ex), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            ShowSummary();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Import into {Path.GetFileName(_open.Path)}: {ex.Message}");
            Running(false);
            MessageDialog.Show(this, string.Format(Strings.Imp_FileUnreadable, LanguageManager.Data(Path.GetFileName(comparison.File)), ex.Message), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            ShowSummary();
        }
    }

    private void Running(bool running)
    {
        _running = running;
        _progress.Value = 0;
        _progress.Visibility = running ? Visibility.Visible : Visibility.Hidden;
        _close.Content = running ? Strings.Imp_Stop : Strings.Batch_Close;
        foreach (var c in new UIElement[] { _file, _columnsSection, _asNew, _byNumber, _byTerm, _termLanguage, _matchedChoices, _unmatchedChoices }) c.IsEnabled = !running;
        _import.IsEnabled = false;
        if (running) _summary.Text = Strings.Imp_Importing;
    }
}
