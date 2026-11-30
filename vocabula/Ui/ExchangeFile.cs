using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using Vocabula.Resources;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// The file an import or an update reads (#81, #82, #15): the file box with Choose…, and for a spreadsheet each column's
/// header, an example and where it goes, with the separator inside cells.  The mapping is kept for files with the same
/// headers.  <see cref="Changed"/> asks the window to compare again (reading the spreadsheet again or not).  Moved out of
/// the Import window so the Update from file window has the same choices.
/// </summary>
public sealed class ExchangeFile
{
    private readonly TtbTermbase _tb;
    private readonly AppSettings _settings;
    private readonly Window _owner;
    private readonly Grid _columns = new();
    private readonly TextBox _separator = new() { Width = 48, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private SheetTable? _table;
    private string? _tablePath;
    private List<SheetColumn> _mapping = [];

    public ExchangeFile(TtbTermbase tb, AppSettings settings, Window owner)
    {
        _tb = tb;
        _settings = settings;
        _owner = owner;
        AutomationProperties.SetName(Box, Strings.Imp_File);
        Box.LeftToRight();
        var choose = UiKit.Button("SecondaryButton", Strings.Imp_Choose, (_, _) => Choose(), icon: "Open");
        var fileRow = new DockPanel();
        DockPanel.SetDock(choose, Dock.Right);
        fileRow.Children.Add(choose);
        fileRow.Children.Add(Box);
        FileRow = fileRow;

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
        ColumnsSection.Children.Add(Label(Strings.Imp_Columns));
        ColumnsSection.Children.Add(columnsNote);
        ColumnsSection.Children.Add(columnsBox);
        ColumnsSection.Children.Add(separatorRow);
        _separator.LostFocus += async (_, _) =>
        {
            if (_separator.Text == _settings.SheetSeparator) return;
            _settings.SheetSeparator = _separator.Text;
            _settings.Save();
            if (Changed is { } changed) await changed(true);
        };
        Box.LostFocus += async (_, _) => { if (Box.Text.Trim() != Compared && Changed is { } changed) await changed(true); };
    }

    /// <summary>The file's path as typed or chosen.</summary>
    public TextBox Box { get; } = new() { MinWidth = 300, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };

    /// <summary>The file box with Choose….</summary>
    public FrameworkElement FileRow { get; }

    /// <summary>A spreadsheet's columns; collapsed for other files.</summary>
    public StackPanel ColumnsSection { get; } = new() { Visibility = Visibility.Collapsed };

    public string Path => Box.Text.Trim();

    /// <summary>The path the window compared last, so leaving the box unchanged doesn't compare again.</summary>
    public string? Compared { get; set; }

    /// <summary>Compare again: true reads a spreadsheet again, false keeps the rows read (a column's place changed).</summary>
    public Func<bool, Task>? Changed { get; set; }

    /// <summary>The columns as now mapped (a spreadsheet), and the separator inside cells.</summary>
    public IReadOnlyList<SheetColumn> Mapping => _mapping;

    public string Separator => _settings.SheetSeparator;

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };

    /// <summary>
    /// For the file in the box: its rows when it is a spreadsheet (read again when asked, or when another file), with the
    /// columns shown; null for MultiTerm XML.
    /// </summary>
    public async Task<SheetTable?> TableAsync(bool reread, CancellationToken cancel)
    {
        var path = Path;
        var table = ExchangeFormats.Of(path) is { } format && ExchangeFormats.IsTable(format);
        if (!table)
        {
            _table = null;
            _tablePath = null;
            ShowColumns();
            return null;
        }
        if (reread || _table is null || _tablePath != path)
        {
            _table = await Task.Run(() => SheetTable.Read(path, cancel), cancel);
            _tablePath = path;
            _mapping = MappingFor(_table);
            ShowColumns();
        }
        return _table;
    }

    private void Choose()
    {
        var dialog = new OpenFileDialog { Title = Strings.Imp_ChooseTitle, Filter = Strings.Imp_FileFilter, CheckFileExists = true };
        if (Path is { Length: > 0 } current && System.IO.Path.GetDirectoryName(current) is { Length: > 0 } folder && Directory.Exists(folder))
            dialog.InitialDirectory = folder;
        if (dialog.ShowDialog(_owner) != true) return;
        Box.Text = dialog.FileName;
        _ = Changed?.Invoke(true);
    }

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
        return Spreadsheet.Guess(table.Headers, _tb.Definition);
    }

    /// <summary>Where a column can go in this termbase: left out, the entry number, history, terms in each language, and each field where the definition places it.</summary>
    private List<(SheetColumn Column, string Label)> Targets()
    {
        var def = _tb.Definition;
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
        if (_table is not { } table) { ColumnsSection.Visibility = Visibility.Collapsed; return; }
        ColumnsSection.Visibility = Visibility.Visible;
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
                if (Changed is { } changed) await changed(false);
            };
            Cell(box, i + 1, 2);
        }
    }
}
