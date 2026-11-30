using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// Update a termbase from a changed file (#15, TDD 9.15): a file kept beside the termbase in another format (a
/// spreadsheet exported from it and edited, or MultiTerm XML) is compared with the termbase, entries matched by number
/// and then by a term in a chosen language, and only what the file covers counts (a spreadsheet's columns).  The changes
/// are listed in groups: changed, new, only in the termbase, and matching more than one entry (not updated).  Each has a
/// tick box (all ticked except the deletions), and the one chosen shows what would change, before and after.  Update
/// writes what is ticked in one go and offers Undo in the status bar.
/// </summary>
public sealed class UpdateWindow : Window
{
    private readonly OpenTermbase _open;
    private readonly AppSettings _settings;
    private readonly Action<BatchUndo, string> _offerUndo;
    private TtbTermbase Tb => _open.Termbase;

    private readonly ExchangeFile _source;
    private readonly ComboBox _termLanguage = new() { Margin = new Thickness(8, 0, 0, 0), MinWidth = 140, VerticalAlignment = VerticalAlignment.Center };
    // Until a language is chosen, the first one the file has terms in is used for matching.
    private bool _languageChosen, _choosingLanguage;
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
    private readonly StackPanel _notes = new();
    private readonly StackPanel _list = new() { Margin = new Thickness(0, 0, 6, 0) };
    private readonly StackPanel _detail = new() { Margin = new Thickness(12, 0, 0, 0) };
    private readonly Grid _review = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Hidden };
    private readonly Button _update, _close;
    private ImportComparison? _comparison;
    private readonly List<Item> _items = [];
    private CancellationTokenSource? _work;
    private bool _running;

    /// <summary>One line of the review: a change of the file's, or an entry only in the termbase, ticked or not.</summary>
    private sealed class Item
    {
        public required string Group { get; init; }
        public ImportChange? Change { get; init; }
        public int OnlyId { get; init; }
        public string? OnlyStored { get; init; }
        public required CheckBox Box { get; init; }
        public bool Accepted => Box.IsChecked == true;
    }

    private const string Changed = "changed", New = "new", Only = "only", Ambiguous = "ambiguous";

    public UpdateWindow(OpenTermbase open, AppSettings settings, Action<BatchUndo, string> offerUndo, string? file = null)
    {
        _open = open;
        _settings = settings;
        _offerUndo = offerUndo;
        Title = string.Format(Strings.Upf_Title, LanguageManager.Data(open.Summary.Name));
        Width = 860;
        Height = 700;
        MinWidth = 600;
        MinHeight = 480;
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

        _source = new ExchangeFile(Tb, settings, this) { Changed = reread => Compare(reread) };

        // Entries are matched by number, then by a term in this language.
        foreach (var index in Tb.Indexes) _termLanguage.Items.Add(new ComboBoxItem { Content = LanguageManager.Data(index.Name), Tag = index.Name });
        _termLanguage.SelectedIndex = _termLanguage.Items.Count > 0 ? 0 : -1;
        AutomationProperties.SetName(_termLanguage, Strings.Upf_TermLanguage);
        _termLanguage.SelectionChanged += async (_, _) =>
        {
            if (_choosingLanguage) return;
            _languageChosen = true;
            await Compare(false);
        };
        var matchRow = new StackPanel { Orientation = Orientation.Horizontal };
        matchRow.Children.Add(new TextBlock { Text = Strings.Upf_MatchBy, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        matchRow.Children.Add(_termLanguage);

        var summaryBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 14, 0, 0), Child = new StackPanel { Children = { _summary, _notes } } };
        summaryBox.SetResourceReference(Border.BackgroundProperty, "BrandSoft");
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);

        // The review: the changes on the left, the one chosen on the right.
        _review.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 220 });
        _review.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star), MinWidth = 260 });
        var listScroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var listBox = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 4, 8, 4), Child = listScroll }.Themed(Border.BorderBrushProperty, "Border");
        AutomationProperties.SetName(listScroll, Strings.Upf_Changes);
        _review.Children.Add(listBox);
        var detailScroll = new ScrollViewer { Content = _detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(detailScroll, Strings.Upf_Detail);
        Grid.SetColumn(detailScroll, 1);
        _review.Children.Add(detailScroll);

        _update = UiKit.Button("PrimaryButton", Strings.Upf_Update, async (_, _) => await Update(), icon: "Update");
        _update.IsDefault = true;
        _update.IsEnabled = false;
        _update.MinWidth = 90;
        _close = UiKit.Button("SecondaryButton", Strings.Batch_Close, (_, _) => { if (_running) _work?.Cancel(); else Close(); });
        _close.IsCancel = true;
        _close.MinWidth = 90;
        _close.Margin = new Thickness(8, 0, 0, 0);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { _update, _close } };
        AutomationProperties.SetName(_progress, Strings.Upf_Heading);

        var heading = UiKit.Text(Strings.Upf_Heading, "H3");
        heading.Margin = new Thickness(0, 0, 0, 4);
        var intro = new TextBlock { Text = Strings.Upf_Intro, TextWrapping = TextWrapping.Wrap, FontSize = 12 }.Themed(TextBlock.ForegroundProperty, "Muted");
        var top = new StackPanel
        {
            Children =
            {
                heading, intro,
                Label(Strings.Imp_File), _source.FileRow,
                _source.ColumnsSection,
                Label(Strings.Upf_MatchLabel), matchRow,
                summaryBox,
            },
        };
        var bottom = new StackPanel { Children = { _progress, footer } };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(_review);
        Content = new Border { Padding = new Thickness(20, 16, 20, 16), Child = root }.Themed(Border.BackgroundProperty, "Surface");
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.ImportExport + "#updating-from-a-changed-file");

        Closing += (_, e) =>
        {
            // Closing while updating stops it first; nothing is written.
            if (_running) { _work?.Cancel(); e.Cancel = true; }
            else _work?.Cancel();
        };
        _source.Box.Text = file ?? "";
        Loaded += async (_, _) =>
        {
            if (_source.Path.Length > 0) await Compare();
            else ShowSummary();
            _source.Box.Focus();
        };
    }

    /// <summary>
    /// A file of entries compared: MultiTerm XML holds whole entries; TBX, UTX and TMX replace what their entries hold,
    /// the languages and fields found in them (#17).
    /// </summary>
    private ImportComparison CompareEntries(string path, ImportOptions options, IProgress<int> read, CancellationToken cancel)
    {
        if (ExchangeFormats.Of(path) is ExchangeFormat.MultiTermXml or null)
            return TermbaseImport.Compare(Tb, MultiTermXml.ReadConcepts(path), path, options, read, cancel, FileCoverage.Everything);
        var entries = ExchangeFormats.ReadEntries(path, Tb.Definition).ToList();
        return TermbaseImport.Compare(Tb, entries, path, options, read, cancel, FileCoverage.Found(entries.Select(e => new Entry(e))));
    }

    /// <summary>Selects the first language the spreadsheet has terms in, without comparing again.</summary>
    private void ChooseFileLanguage(IReadOnlyList<SheetColumn> mapping)
    {
        var languages = mapping.Where(c => c.Kind == ColumnKind.Term && c.Language is not null).Select(c => c.Language!).ToList();
        var item = languages.Select(l => _termLanguage.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == l)).FirstOrDefault(i => i is not null);
        if (item is null || ReferenceEquals(item, _termLanguage.SelectedItem)) return;
        _choosingLanguage = true;
        try { _termLanguage.SelectedItem = item; }
        finally { _choosingLanguage = false; }
    }

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };

    /// <summary>Reads the file and compares it with the termbase, counting only what it covers; nothing is written.</summary>
    internal async Task Compare(bool rereadTable = true)
    {
        if (_running) return;
        _work?.Cancel();
        _comparison = null;
        var path = _source.Path;
        _source.Compared = path;
        if (path.Length == 0 || !File.Exists(path))
        {
            ShowSummary(path.Length == 0 ? null : string.Format(Strings.Imp_NoFile, LanguageManager.Data(Path.GetFileName(path))));
            return;
        }
        var cancel = _work = new CancellationTokenSource();
        _summary.Text = Strings.Imp_Reading;
        _notes.Children.Clear();
        _update.IsEnabled = false;
        var read = new Progress<int>(n => { if (!cancel.IsCancellationRequested) _summary.Text = string.Format(CultureInfo.CurrentCulture, Strings.Imp_ReadingCount, n.ToString("N0", CultureInfo.CurrentCulture)); });
        try
        {
            var sheet = await _source.TableAsync(rereadTable, cancel.Token);
            var mapping = _source.Mapping.ToList();
            var separator = _source.Separator;
            if (sheet is not null && !_languageChosen) ChooseFileLanguage(mapping);
            var options = new ImportOptions(ImportMatch.NumberThenTerm, (_termLanguage.SelectedItem as ComboBoxItem)?.Tag as string);
            var (comparison, only) = await Task.Run(() =>
            {
                var c = sheet is not null
                    ? TermbaseImport.Compare(Tb, Spreadsheet.ToConcepts(sheet, mapping, Tb.Definition, separator, cancel.Token), path, options, read, cancel.Token, FileCoverage.Of(mapping))
                    : CompareEntries(path, options, read, cancel.Token);
                // The entries only in the termbase, as they are now, for the review and for deleting.
                var stored = c.OnlyInTermbase.Select(id => (id, Tb.GetStoredText(id))).Where(p => p.Item2 is not null).Select(p => (p.id, p.Item2!)).ToList();
                return (c, stored);
            }, cancel.Token);
            if (cancel.IsCancellationRequested) return;
            _comparison = comparison;
            FillReview(comparison, only);
            ShowSummary();
        }
        catch (OperationCanceledException) { }
        catch (TermbaseException ex)
        {
            Log.Warn($"Update from {Path.GetFileName(path)}: {ex.Message}");
            if (!cancel.IsCancellationRequested) ShowSummary(LibraryText.Describe(ex));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            Log.Warn($"Update from {Path.GetFileName(path)}: {ex.Message}");
            if (!cancel.IsCancellationRequested) ShowSummary(string.Format(Strings.Imp_FileUnreadable, LanguageManager.Data(Path.GetFileName(path)), ex.Message));
        }
    }

    /// <summary>The review list: a group each for changed, new, only in the termbase and ambiguous entries, with the first change shown.</summary>
    private void FillReview(ImportComparison c, List<(int Id, string Stored)> only)
    {
        _items.Clear();
        _list.Children.Clear();
        _detail.Children.Clear();
        void Group(string group, string title, IEnumerable<Item> items, bool canTick)
        {
            var list = items.ToList();
            if (list.Count == 0) return;
            var header = new DockPanel { Margin = new Thickness(0, _list.Children.Count == 0 ? 4 : 14, 0, 4) };
            if (canTick)
            {
                var none = UiKit.Button("GhostButton", Strings.Upf_None, (_, _) => Tick(group, false));
                var all = UiKit.Button("GhostButton", Strings.Upf_All, (_, _) => Tick(group, true));
                AutomationProperties.SetName(all, string.Format(Strings.Upf_AllOf, title));
                AutomationProperties.SetName(none, string.Format(Strings.Upf_NoneOf, title));
                foreach (var b in new[] { none, all })
                {
                    b.Padding = new Thickness(6, 0, 6, 0);
                    DockPanel.SetDock(b, Dock.Right);
                    header.Children.Add(b);
                }
            }
            header.Children.Add(new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, Strings.Upf_GroupCount, title, list.Count), Style = UiKit.Res<Style>("SectionLabel"), VerticalAlignment = VerticalAlignment.Center });
            _list.Children.Add(header);
            foreach (var item in list)
            {
                item.Box.IsEnabled = canTick;
                item.Box.Checked += (_, _) => ShowSummary();
                item.Box.Unchecked += (_, _) => ShowSummary();
                item.Box.GotKeyboardFocus += (_, _) => ShowDetail(item);
                item.Box.PreviewMouseLeftButtonDown += (_, _) => ShowDetail(item);
                _items.Add(item);
                _list.Children.Add(item.Box);
            }
        }
        Item Of(ImportChange change, string group, bool ticked)
        {
            var label = group == New
                ? string.Format(CultureInfo.CurrentCulture, Strings.Upf_NewLabel, LanguageManager.Data(EntryName(change.Incoming)))
                : string.Format(CultureInfo.CurrentCulture, Strings.Upf_EntryLabel, LanguageManager.Data(EntryName(change.TargetStored is { } s ? Entry.FromStored(s) : change.Incoming)), change.TargetId > 0 ? change.TargetId : change.FileNumber);
            var box = new CheckBox { Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis }, IsChecked = ticked, Margin = new Thickness(0, 2, 0, 2) };
            AutomationProperties.SetName(box, label);
            return new Item { Group = group, Change = change, Box = box };
        }
        Group(Changed, Strings.Upf_GroupChanged, c.Changes.Where(x => x.Kind == ImportChangeKind.Changed).Select(x => Of(x, Changed, true)), true);
        Group(New, Strings.Upf_GroupNew, c.Changes.Where(x => x.Kind == ImportChangeKind.New).Select(x => Of(x, New, true)), true);
        Group(Only, Strings.Upf_GroupOnly, only.Select(p =>
        {
            var label = string.Format(CultureInfo.CurrentCulture, Strings.Upf_EntryLabel, LanguageManager.Data(EntryName(Entry.FromStored(p.Stored))), p.Id);
            var box = new CheckBox { Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis }, IsChecked = false, Margin = new Thickness(0, 2, 0, 2) };
            AutomationProperties.SetName(box, string.Format(CultureInfo.CurrentCulture, Strings.Upf_DeleteLabel, label));
            return new Item { Group = Only, OnlyId = p.Id, OnlyStored = p.Stored, Box = box };
        }), true);
        Group(Ambiguous, Strings.Upf_GroupAmbiguous, c.Changes.Where(x => x.Kind == ImportChangeKind.Ambiguous).Select(x => Of(x, Ambiguous, false)), false);
        _review.Visibility = _items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_items.FirstOrDefault() is { } first) ShowDetail(first);
    }

    /// <summary>An entry's name in the list: its first term, or its number.</summary>
    private static string EntryName(Entry entry) =>
        entry.Languages.SelectMany(l => l.Terms).Select(t => t.Text).FirstOrDefault(t => t.Length > 0) ?? entry.Id.ToString(CultureInfo.CurrentCulture);

    private void Tick(string group, bool on)
    {
        foreach (var item in _items.Where(i => i.Group == group)) item.Box.IsChecked = on;
        ShowSummary();
    }

    /// <summary>What a change would do, one line per difference: changed, new and deleted entries alike.</summary>
    private void ShowDetail(Item item)
    {
        _detail.Children.Clear();
        _detail.Children.Add(new TextBlock { Text = ((item.Box.Content as TextBlock)?.Text) ?? "", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) });
        var empty = Entry.New();
        List<EntryDifference> differences;
        switch (item.Group)
        {
            case Changed:
                differences = EntryDiff.Between(Entry.FromStored(item.Change!.TargetStored!), item.Change.Incoming);
                break;
            case New:
                differences = EntryDiff.Between(empty, item.Change!.Incoming);
                break;
            case Only:
                Note(_detail, Strings.Upf_OnlyNote);
                differences = EntryDiff.Between(Entry.FromStored(item.OnlyStored!), empty);
                break;
            default:
                Note(_detail, string.Format(CultureInfo.CurrentCulture, Strings.Upf_AmbiguousNote,
                    string.Join(CultureInfo.CurrentCulture.TextInfo.ListSeparator + " ", item.Change!.Candidates.Select(i => i.ToString(CultureInfo.CurrentCulture)))));
                return;
        }
        foreach (var d in differences)
        {
            var place = d.Term is { } term ? $"{d.Language} › {term}" : d.Language ?? "";
            var where = d.Field is { } field ? (place.Length > 0 ? $"{place} › {field}" : field) : place;
            var (text, key) = d.Kind switch
            {
                EntryDifferenceKind.FieldChanged => (string.Format(CultureInfo.CurrentCulture, Strings.Upf_DiffChanged, LanguageManager.Data(where), LanguageManager.Data(d.Before), LanguageManager.Data(d.After)), "Ink"),
                EntryDifferenceKind.FieldAdded => (string.Format(CultureInfo.CurrentCulture, Strings.Upf_DiffFieldAdded, LanguageManager.Data(where), LanguageManager.Data(d.After)), "Brand"),
                EntryDifferenceKind.FieldRemoved => (string.Format(CultureInfo.CurrentCulture, Strings.Upf_DiffFieldRemoved, LanguageManager.Data(where), LanguageManager.Data(d.Before)), "Danger"),
                EntryDifferenceKind.TermAdded => (string.Format(CultureInfo.CurrentCulture, Strings.Upf_DiffTermAdded, LanguageManager.Data(d.Language), LanguageManager.Data(d.After)), "Brand"),
                _ => (string.Format(CultureInfo.CurrentCulture, Strings.Upf_DiffTermRemoved, LanguageManager.Data(d.Language), LanguageManager.Data(d.Before)), "Danger"),
            };
            _detail.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) }.Themed(TextBlock.ForegroundProperty, key));
        }
    }

    private static void Note(Panel panel, string text) =>
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) }.Themed(TextBlock.ForegroundProperty, "Muted"));

    /// <summary>The comparison's counts, what the file has no place for, and Update with how many are ticked.</summary>
    private void ShowSummary(string? problem = null)
    {
        _notes.Children.Clear();
        if (_comparison is not { } c)
        {
            _review.Visibility = Visibility.Collapsed;
            _summary.Text = problem ?? Strings.Imp_ChooseFile;
            _summary.SetResourceReference(TextBlock.ForegroundProperty, problem is null ? "Ink" : "Danger");
            _update.IsEnabled = false;
            return;
        }
        _summary.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        string N(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
        _summary.Text = c.Read == 0 ? Strings.Imp_NoEntries
            : string.Format(CultureInfo.CurrentCulture, Strings.Upf_Summary, N(c.Read), N(c.Count(ImportChangeKind.Changed)), N(c.Count(ImportChangeKind.New)),
                N(c.OnlyInTermbase.Count), N(c.Count(ImportChangeKind.Unchanged)));
        if (c.Count(ImportChangeKind.Ambiguous) is > 0 and var ambiguous) Note(_notes, string.Format(CultureInfo.CurrentCulture, Strings.Imp_Ambiguous, N(ambiguous)));
        if (c.Empty > 0) Note(_notes, string.Format(CultureInfo.CurrentCulture, Strings.Imp_Empty, N(c.Empty)));
        if (c.LeftOutLanguages.Count > 0) Note(_notes, string.Format(CultureInfo.CurrentCulture, Strings.Imp_LeftOutLanguages, Items(c.LeftOutLanguages)));
        if (c.LeftOutFields.Count > 0) Note(_notes, string.Format(CultureInfo.CurrentCulture, Strings.Imp_LeftOutFields, Items(c.LeftOutFields)));
        var ticked = _items.Count(i => i.Accepted);
        _update.Content = UiKit.IconText("Update", ticked == 0 ? Strings.Upf_Update : string.Format(CultureInfo.CurrentCulture, Strings.Upf_UpdateCount, N(ticked)));
        AutomationProperties.SetName(_update, ticked == 0 ? Strings.Upf_Update : string.Format(CultureInfo.CurrentCulture, Strings.Upf_UpdateCount, N(ticked)));
        _update.IsEnabled = ticked > 0 && !_running && !Tb.ReadOnly;
    }

    private static string Items(IReadOnlyDictionary<string, int> counts) =>
        string.Join(CultureInfo.CurrentCulture.TextInfo.ListSeparator + " ",
            counts.Select(kv => string.Format(CultureInfo.CurrentCulture, Strings.Imp_LeftOutItem, LanguageManager.Data(kv.Key), kv.Value)));

    /// <summary>Writes what is ticked, in one go, and offers Undo in the status bar.</summary>
    internal async Task Update()
    {
        if (_comparison is not { } comparison || _running) return;
        var accepted = _items.Where(i => i.Accepted && i.Change is not null).Select(i => i.Change!).ToList();
        var deletions = _items.Where(i => i.Accepted && i.Group == Only).ToDictionary(i => i.OnlyId, i => i.OnlyStored!);
        if (deletions.Count > 0 && MessageDialog.Show(this, string.Format(CultureInfo.CurrentCulture, Strings.Upf_DeleteAsk, deletions.Count), Strings.App_Name,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        var cancel = _work = new CancellationTokenSource();
        Running(true);
        var progress = new Progress<double>(p => _progress.Value = p);
        try
        {
            var result = await Task.Run(() => Tb.ApplyUpdate(comparison, accepted, deletions, _settings.UserName, progress, cancel.Token));
            Log.Info($"Updated {Path.GetFileName(_open.Path)} from {Path.GetFileName(comparison.File)}: {result.Added} added, {result.Updated} updated, {result.Deleted} deleted.");
            _offerUndo(result.Undo, string.Format(CultureInfo.CurrentCulture, Strings.Upf_Done, LanguageManager.Data(_open.Summary.Name), result.Updated, result.Added, result.Deleted));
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
            Log.Warn($"Update of {Path.GetFileName(_open.Path)}: {ex.Message}");
            Running(false);
            MessageDialog.Show(this, LibraryText.Describe(ex), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            ShowSummary();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Update of {Path.GetFileName(_open.Path)}: {ex.Message}");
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
        foreach (var c in new UIElement[] { _source.Box, _source.ColumnsSection, _termLanguage, _review }) c.IsEnabled = !running;
        _update.IsEnabled = false;
        if (running) _summary.Text = Strings.Upf_Updating;
    }
}
