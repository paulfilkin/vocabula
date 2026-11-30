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
/// Export an open termbase (#81, #82, TDD 4, 9.15 and 9.16): the format (MultiTerm XML, Excel, CSV or tab-separated
/// text), the file, every entry or a filter's, and the definition (.xdt) beside it.  For MultiTerm XML, multimedia files
/// go in a folder beside the file, as Trados Studio writes them; a spreadsheet takes its languages, the separator in its
/// cells, a row per entry or per synonym, the history columns and, in Excel, grouped field columns.
/// </summary>
public sealed class ExportWindow : Window
{
    private readonly OpenTermbase _open;
    private readonly Action<string> _status;
    private readonly string? _source, _target;
    private TtbTermbase Tb => _open.Termbase;

    private readonly TextBox _file = new() { MinWidth = 300, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _format = new() { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 260 };
    // A spreadsheet's choices (#82); the languages also for UTX and TMX (#17).
    private readonly StackPanel _sheetOptions = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _languageOptions = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _languageNote = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
    private readonly WrapPanel _languages = new();
    private readonly TextBox _separator = new() { Width = 48, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly CheckBox _rowPerSynonym = new() { Content = Strings.Exp_RowPerSynonym, Margin = new Thickness(0, 8, 0, 0) };
    private readonly CheckBox _history = new() { Content = Strings.Exp_HistoryColumns, Margin = new Thickness(0, 4, 0, 0) };
    private readonly CheckBox _group = new() { Content = Strings.Exp_Group, IsChecked = true, Margin = new Thickness(0, 4, 0, 0) };
    private readonly AppSettings? _settings;
    private readonly ComboBox _entries = new() { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 260 };
    private readonly CheckBox _definition = new() { Content = Strings.Exp_Definition, IsChecked = true, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Hidden };
    private readonly Button _export, _close;
    private CancellationTokenSource? _work;
    private bool _running;

    /// <param name="source">The source language a filter's Source stands for (the Terms panel's), and <paramref name="target"/> its Target.</param>
    public ExportWindow(OpenTermbase open, Action<string> status, string? source = null, string? target = null, AppSettings? settings = null)
    {
        _open = open;
        _settings = settings;
        _status = status;
        _source = source;
        _target = target;
        Title = string.Format(Strings.Exp_Title, LanguageManager.Data(open.Summary.Name));
        Width = 600;
        SizeToContent = SizeToContent.Height;
        MinWidth = 480;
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
        // Beside the termbase (or the file it was opened from), named after it.
        var folder = open.IsCloud ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : Path.GetDirectoryName(open.Path) ?? "";
        _file.Text = Path.Combine(folder, SafeName(open.Summary.Name) + ".xml");
        var choose = UiKit.Button("SecondaryButton", Strings.Imp_Choose, (_, _) => Choose(), icon: "Open");
        var fileRow = new DockPanel();
        DockPanel.SetDock(choose, Dock.Right);
        fileRow.Children.Add(choose);
        fileRow.Children.Add(_file);

        foreach (var choice in Choices)
            _format.Items.Add(new ComboBoxItem { Content = choice.Label(), Tag = choice });
        _format.SelectedIndex = 0;
        AutomationProperties.SetName(_format, Strings.Exp_Format);
        _format.SelectionChanged += (_, _) => FormatChanged();

        // The languages, the Terms panel's source and target first.
        var order = Tb.Definition.Languages.Select(l => l.Name).ToList();
        foreach (var first in new[] { target, source }.OfType<string>())
            if (order.FindIndex(n => string.Equals(n, first, StringComparison.OrdinalIgnoreCase)) is var at and > 0) { var name = order[at]; order.RemoveAt(at); order.Insert(0, name); }
        foreach (var name in order)
            _languages.Children.Add(new CheckBox { Content = LanguageManager.Data(name), Tag = name, IsChecked = true, Margin = new Thickness(0, 2, 16, 2) });
        _separator.Text = settings?.SheetSeparator ?? Spreadsheet.DefaultSeparator;
        _separator.LeftToRight();
        AutomationProperties.SetName(_separator, Strings.Imp_Separator);
        var separatorRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        separatorRow.Children.Add(new TextBlock { Text = Strings.Imp_Separator, VerticalAlignment = VerticalAlignment.Center });
        separatorRow.Children.Add(_separator);
        _languageOptions.Children.Add(Label(Strings.Exp_Languages));
        _languageOptions.Children.Add(_languages);
        _languageNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _languageOptions.Children.Add(_languageNote);
        _sheetOptions.Children.Add(separatorRow);
        _sheetOptions.Children.Add(_rowPerSynonym);
        _sheetOptions.Children.Add(_history);
        _sheetOptions.Children.Add(_group);

        _entries.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Exp_All, Tb.EntryCount.ToString("N0", CultureInfo.CurrentCulture)), Tag = null });
        foreach (var f in Tb.Filters().Where(f => f.CanRun))
            _entries.Items.Add(new ComboBoxItem { Content = string.Format(CultureInfo.CurrentCulture, Strings.Exp_Filter, LanguageManager.Data(f.Name)), Tag = f });
        _entries.SelectedIndex = 0;
        AutomationProperties.SetName(_entries, Strings.Exp_Entries);
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_progress, Strings.Exp_Heading);
        _summary.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _summary.Text = Strings.Exp_Media;

        _export = UiKit.Button("PrimaryButton", Strings.Exp_Export, async (_, _) => await Export());
        _export.IsDefault = true;
        _export.MinWidth = 90;
        _close = UiKit.Button("SecondaryButton", Strings.Batch_Close, (_, _) => { if (_running) _work?.Cancel(); else Close(); });
        _close.IsCancel = true;
        _close.MinWidth = 90;
        _close.Margin = new Thickness(8, 0, 0, 0);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { _export, _close } };

        var heading = UiKit.Text(Strings.Exp_Heading, "H3");
        heading.Margin = new Thickness(0, 0, 0, 10);
        var form = new StackPanel { Children = { heading, Label(Strings.Exp_Format), _format, Label(Strings.Imp_File), fileRow, Label(Strings.Exp_Entries), _entries, _languageOptions, _sheetOptions, _definition, _summary, _progress, footer } };
        var frame = new Border { Padding = new Thickness(20, 16, 20, 16), Child = form };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Content = frame;
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.ImportExport);
        Closing += (_, e) => { if (_running) { _work?.Cancel(); e.Cancel = true; } };
        Loaded += (_, _) => _file.Focus();
    }

    /// <summary>A format the window offers: the exchange format, a TBX dialect, its name in the list and its extension.</summary>
    private sealed record Choice(string Name, ExchangeFormat Format, TbxDialect? Dialect, Func<string> Label, string Extension);

    // The formats, MultiTerm XML first, then the spreadsheets, then the glossary formats (#17).
    private static readonly Choice[] Choices =
    [
        new("xml", ExchangeFormat.MultiTermXml, null, () => Strings.Exp_FormatXml, ".xml"),
        new("excel", ExchangeFormat.Excel, null, () => Strings.Exp_FormatExcel, ".xlsx"),
        new("csv", ExchangeFormat.Csv, null, () => Strings.Exp_FormatCsv, ".csv"),
        new("txt", ExchangeFormat.Txt, null, () => Strings.Exp_FormatTxt, ".txt"),
        new("tbx3basic", ExchangeFormat.Tbx, TbxDialect.V3Basic, () => Strings.Exp_FormatTbx3Basic, ".tbx"),
        new("tbx3min", ExchangeFormat.Tbx, TbxDialect.V3Min, () => Strings.Exp_FormatTbx3Min, ".tbx"),
        new("tbx3core", ExchangeFormat.Tbx, TbxDialect.V3Core, () => Strings.Exp_FormatTbx3Core, ".tbx"),
        new("tbx2basic", ExchangeFormat.Tbx, TbxDialect.V2Basic, () => Strings.Exp_FormatTbx2Basic, ".tbx"),
        new("tbx2", ExchangeFormat.Tbx, TbxDialect.V2Default, () => Strings.Exp_FormatTbx2, ".tbx"),
        new("tbx2002", ExchangeFormat.Tbx, TbxDialect.Tbx2002, () => Strings.Exp_FormatTbx2002, ".tbx"),
        new("utx", ExchangeFormat.Utx, null, () => Strings.Exp_FormatUtx, ".utx"),
        new("tmx", ExchangeFormat.Tmx, null, () => Strings.Exp_FormatTmx, ".tmx"),
    ];

    /// <summary>Chooses a format by name (xml, excel, csv, txt, tbx3basic, tbx2002, utx, tmx…), for check pictures.</summary>
    internal void ChooseFormat(string name) =>
        _format.SelectedItem = _format.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (i.Tag as Choice)?.Name == name) ?? _format.Items[0];

    private Choice Chosen => (_format.SelectedItem as ComboBoxItem)?.Tag as Choice ?? Choices[0];
    private ExchangeFormat Format => Chosen.Format;

    /// <summary>
    /// The file takes the format's extension; a spreadsheet's choices show (grouping for Excel only), the languages
    /// for a spreadsheet, UTX (two) and TMX, and the definition for MultiTerm XML and spreadsheets.
    /// </summary>
    private void FormatChanged()
    {
        var format = Format;
        var current = _file.Text.Trim();
        if (current.Length > 0) _file.Text = Path.ChangeExtension(current, Chosen.Extension);
        var sheet = ExchangeFormats.IsTable(format);
        _sheetOptions.Visibility = sheet ? Visibility.Visible : Visibility.Collapsed;
        _languageOptions.Visibility = sheet || format is ExchangeFormat.Utx or ExchangeFormat.Tmx ? Visibility.Visible : Visibility.Collapsed;
        _languageNote.Text = format == ExchangeFormat.Utx ? Strings.Exp_UtxLanguages : format == ExchangeFormat.Tmx ? Strings.Exp_TmxLanguages : "";
        _languageNote.Visibility = _languageNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // UTX holds two languages: the first two, the Terms panel's source and target, unless two are ticked already.
        var boxes = _languages.Children.OfType<CheckBox>().ToList();
        if (format == ExchangeFormat.Utx && boxes.Count(c => c.IsChecked == true) != 2)
            for (var i = 0; i < boxes.Count; i++) boxes[i].IsChecked = i < 2;
        _group.Visibility = format == ExchangeFormat.Excel ? Visibility.Visible : Visibility.Collapsed;
        _definition.Visibility = sheet || format == ExchangeFormat.MultiTermXml ? Visibility.Visible : Visibility.Collapsed;
        if (!_running) _summary.Text = format == ExchangeFormat.MultiTermXml ? Strings.Exp_Media : Strings.Exp_MediaSheet;
    }

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };

    private static string SafeName(string name)
    {
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        return safe.Length == 0 ? "termbase" : safe;
    }

    private void Choose()
    {
        var extension = Chosen.Extension;
        var label = (_format.SelectedItem as ComboBoxItem)?.Content as string ?? extension;
        var dialog = new SaveFileDialog { Title = Strings.Exp_ChooseTitle, Filter = $"{label}|*{extension}", DefaultExt = extension, AddExtension = true, OverwritePrompt = true };
        var current = _file.Text.Trim();
        if (Path.GetDirectoryName(current) is { Length: > 0 } folder && Directory.Exists(folder)) dialog.InitialDirectory = folder;
        dialog.FileName = Path.GetFileName(current);
        if (dialog.ShowDialog(this) == true) _file.Text = dialog.FileName;
    }

    /// <summary>Writes the file (and the definition beside it), and says in the status bar what was written.</summary>
    internal async Task Export()
    {
        if (_running) return;
        var path = _file.Text.Trim();
        if (path.Length == 0) { _file.Focus(); return; }
        var format = Format;
        var dialect = Chosen.Dialect;
        if (Path.GetExtension(path).Length == 0) path += Chosen.Extension;
        try
        {
            path = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Fail(path, ex.Message);
            return;
        }
        var xdt = _definition.IsChecked == true && _definition.Visibility == Visibility.Visible ? Path.ChangeExtension(path, ".xdt") : null;
        var existing = new[] { path, xdt }.OfType<string>().Where(File.Exists).Select(p => LanguageManager.Data(Path.GetFileName(p))).ToList();
        if (existing.Count > 0 && MessageDialog.Show(this, string.Format(Strings.Exp_Replace, string.Join(", ", existing)), Strings.App_Name,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        var filter = (_entries.SelectedItem as ComboBoxItem)?.Tag as TermbaseFilter;
        var sheetOptions = new SheetWriteOptions
        {
            Separator = _separator.Text,
            RowPerSynonym = _rowPerSynonym.IsChecked == true,
            History = _history.IsChecked == true,
            GroupFields = format == ExchangeFormat.Excel && _group.IsChecked == true,
        };
        sheetOptions.Languages.AddRange(_languages.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag));
        if ((ExchangeFormats.IsTable(format) || format == ExchangeFormat.Tmx) && sheetOptions.Languages.Count == 0)
        {
            MessageDialog.Show(this, Strings.Exp_NoLanguages, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        if (format == ExchangeFormat.Utx && sheetOptions.Languages.Count != 2)
        {
            MessageDialog.Show(this, Strings.Exp_UtxLanguages, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        if (_settings is not null && ExchangeFormats.IsTable(format) && _separator.Text != _settings.SheetSeparator)
        {
            _settings.SheetSeparator = _separator.Text;
            _settings.Save();
        }
        var cancel = _work = new CancellationTokenSource();
        Running(true);
        var progress = new Progress<double>(p => _progress.Value = p);
        try
        {
            var (entries, files) = await Task.Run(() =>
            {
                IReadOnlyList<int>? ids = filter is null ? null : Tb.FilterEntries(filter.Conditions, _source, _target, cancel.Token).Order().ToList();
                var written = format switch
                {
                    ExchangeFormat.Tbx => (Tbx.Write(Tb, path, dialect ?? TbxDialect.V3Basic, ids, progress, cancel.Token), 0),
                    ExchangeFormat.Utx => (Utx.Write(Tb, path, sheetOptions.Languages[0], sheetOptions.Languages[1], ids, progress, cancel.Token), 0),
                    ExchangeFormat.Tmx => (TmxGlossary.Write(Tb, path, sheetOptions.Languages, ids, progress, cancel.Token), 0),
                    _ when ExchangeFormats.IsTable(format) => (Spreadsheet.Write(Tb, path, sheetOptions, ids, progress, cancel.Token), 0),
                    _ => MultiTermXml.Write(Tb, path, ids, progress, cancel.Token),
                };
                if (xdt is not null) Xdt.Write(Tb.Definition, xdt);
                return written;
            }, cancel.Token);
            Log.Info($"Exported {entries} entries and {files} files from {Path.GetFileName(_open.Path)} to {Path.GetFileName(path)}.");
            var text = string.Format(CultureInfo.CurrentCulture, Strings.Exp_Done, entries.ToString("N0", CultureInfo.CurrentCulture), LanguageManager.Data(_open.Summary.Name), LanguageManager.Data(Path.GetFileName(path)));
            if (files > 0) text += " " + string.Format(CultureInfo.CurrentCulture, Strings.Exp_DoneFiles, files.ToString("N0", CultureInfo.CurrentCulture), LanguageManager.Data(Path.GetFileName(MultiTermXml.MediaFolder(path))));
            _status(text);
            Running(false);
            Close();
        }
        catch (OperationCanceledException)
        {
            Running(false);
            _summary.Text = Strings.Exp_Stopped;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Export of {Path.GetFileName(_open.Path)} to {path}: {ex.Message}");
            Running(false);
            Fail(path, ex.Message);
        }
    }

    private void Fail(string path, string reason) =>
        MessageDialog.Show(this, string.Format(Strings.Exp_Failed, LanguageManager.Data(Path.GetFileName(path)), reason), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);

    private void Running(bool running)
    {
        _running = running;
        _progress.Value = 0;
        _progress.Visibility = running ? Visibility.Visible : Visibility.Hidden;
        _close.Content = running ? Strings.Imp_Stop : Strings.Batch_Close;
        foreach (var c in new UIElement[] { _format, _file, _entries, _languageOptions, _sheetOptions, _definition, _export }) c.IsEnabled = !running;
        _summary.Text = running ? Strings.Exp_Exporting : Format == ExchangeFormat.MultiTermXml ? Strings.Exp_Media : Strings.Exp_MediaSheet;
    }
}
