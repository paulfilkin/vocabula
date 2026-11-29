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
    // A spreadsheet's choices (#82).
    private readonly StackPanel _sheetOptions = new() { Visibility = Visibility.Collapsed };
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

        foreach (var (format, label) in new[] { (ExchangeFormat.MultiTermXml, Strings.Exp_FormatXml), (ExchangeFormat.Excel, Strings.Exp_FormatExcel), (ExchangeFormat.Csv, Strings.Exp_FormatCsv), (ExchangeFormat.Txt, Strings.Exp_FormatTxt) })
            _format.Items.Add(new ComboBoxItem { Content = label, Tag = format });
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
        _sheetOptions.Children.Add(Label(Strings.Exp_Languages));
        _sheetOptions.Children.Add(_languages);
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
        var form = new StackPanel { Children = { heading, Label(Strings.Exp_Format), _format, Label(Strings.Imp_File), fileRow, Label(Strings.Exp_Entries), _entries, _sheetOptions, _definition, _summary, _progress, footer } };
        var frame = new Border { Padding = new Thickness(20, 16, 20, 16), Child = form };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Content = frame;
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.ImportExport);
        Closing += (_, e) => { if (_running) { _work?.Cancel(); e.Cancel = true; } };
        Loaded += (_, _) => _file.Focus();
    }

    /// <summary>Chooses a format by name (xml, excel, csv, txt), for check pictures.</summary>
    internal void ChooseFormat(string name)
    {
        var format = name switch { "excel" => ExchangeFormat.Excel, "csv" => ExchangeFormat.Csv, "txt" => ExchangeFormat.Txt, _ => ExchangeFormat.MultiTermXml };
        _format.SelectedItem = _format.Items.Cast<ComboBoxItem>().First(i => Equals(i.Tag, format));
    }

    private ExchangeFormat Format => (_format.SelectedItem as ComboBoxItem)?.Tag is ExchangeFormat f ? f : ExchangeFormat.MultiTermXml;

    private static string Extension(ExchangeFormat format) => format switch
    {
        ExchangeFormat.Excel => ".xlsx",
        ExchangeFormat.Csv => ".csv",
        ExchangeFormat.Txt => ".txt",
        _ => ".xml",
    };

    /// <summary>The file takes the format's extension; a spreadsheet's choices show (grouping for Excel only).</summary>
    private void FormatChanged()
    {
        var format = Format;
        var current = _file.Text.Trim();
        if (current.Length > 0) _file.Text = Path.ChangeExtension(current, Extension(format));
        var sheet = ExchangeFormats.IsTable(format);
        _sheetOptions.Visibility = sheet ? Visibility.Visible : Visibility.Collapsed;
        _group.Visibility = format == ExchangeFormat.Excel ? Visibility.Visible : Visibility.Collapsed;
        if (!_running) _summary.Text = sheet ? Strings.Exp_MediaSheet : Strings.Exp_Media;
    }

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };

    private static string SafeName(string name)
    {
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        return safe.Length == 0 ? "termbase" : safe;
    }

    private void Choose()
    {
        var extension = Extension(Format);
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
        if (Path.GetExtension(path).Length == 0) path += Extension(format);
        try
        {
            path = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Fail(path, ex.Message);
            return;
        }
        var xdt = _definition.IsChecked == true ? Path.ChangeExtension(path, ".xdt") : null;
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
        if (ExchangeFormats.IsTable(format) && sheetOptions.Languages.Count == 0)
        {
            MessageDialog.Show(this, Strings.Exp_NoLanguages, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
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
                var written = ExchangeFormats.IsTable(format)
                    ? (Spreadsheet.Write(Tb, path, sheetOptions, ids, progress, cancel.Token), 0)
                    : MultiTermXml.Write(Tb, path, ids, progress, cancel.Token);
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
        foreach (var c in new UIElement[] { _format, _file, _entries, _sheetOptions, _definition, _export }) c.IsEnabled = !running;
        _summary.Text = running ? Strings.Exp_Exporting : ExchangeFormats.IsTable(Format) ? Strings.Exp_MediaSheet : Strings.Exp_Media;
    }
}
