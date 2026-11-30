using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Vocabula.Terminology.Storage;
using S = DocumentFormat.OpenXml.Spreadsheet;

namespace Vocabula.Terminology.Exchange;

/// <summary>The file formats the exchange engine reads and writes (#81, #82).</summary>
public enum ExchangeFormat
{
    MultiTermXml,
    Excel,
    Csv,
    Txt,
    OpenDocument,
    /// <summary>TBX, any version (#17).</summary>
    Tbx,
    /// <summary>UTX 1.11 (#17).</summary>
    Utx,
    /// <summary>TMX as a glossary (#17).</summary>
    Tmx,
}

public static class ExchangeFormats
{
    /// <summary>
    /// The format a file's extension names, or null for one the engine doesn't know.  A <c>.txt</c> file whose first
    /// line starts <c>#UTX</c> is UTX (#17).
    /// </summary>
    public static ExchangeFormat? Of(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".xml" or ".mtf" => ExchangeFormat.MultiTermXml,
        ".xlsx" or ".xlsm" => ExchangeFormat.Excel,
        ".csv" => ExchangeFormat.Csv,
        ".txt" when File.Exists(path) && Utx.Is(path) => ExchangeFormat.Utx,
        ".txt" or ".tsv" or ".tab" => ExchangeFormat.Txt,
        ".ods" => ExchangeFormat.OpenDocument,
        ".tbx" => ExchangeFormat.Tbx,
        ".utx" => ExchangeFormat.Utx,
        ".tmx" => ExchangeFormat.Tmx,
        _ => null,
    };

    /// <summary>A spreadsheet: read as a table and mapped by columns (#82).</summary>
    public static bool IsTable(ExchangeFormat format) => format is ExchangeFormat.Excel or ExchangeFormat.Csv or ExchangeFormat.Txt or ExchangeFormat.OpenDocument;

    /// <summary>
    /// The entries of a file that holds entries rather than a table: MultiTerm XML, TBX, UTX or TMX (#17), by its
    /// format; MultiTerm XML for a name the engine doesn't know.
    /// </summary>
    public static IEnumerable<System.Xml.Linq.XElement> ReadEntries(string path, Definition.TermbaseDefinition definition) => Of(path) switch
    {
        ExchangeFormat.Tbx => Tbx.ReadConcepts(path, definition),
        ExchangeFormat.Utx => Utx.ReadConcepts(path, definition),
        ExchangeFormat.Tmx => TmxGlossary.ReadConcepts(path, definition),
        _ => MultiTermXml.ReadConcepts(path),
    };
}

/// <summary>
/// A spreadsheet's first sheet as text (#82, TDD 9.16): the header row and the rows below it, each cell as the termbase
/// would hold it (dates as <c>yyyy-MM-dd HH:mm:ss</c>, numbers in invariant form, yes/no as <c>true</c> or <c>false</c>).
/// Empty rows are dropped; rows are as wide as the header.
/// </summary>
public sealed class SheetTable
{
    public List<string> Headers { get; } = [];
    public List<string[]> Rows { get; } = [];

    /// <summary>
    /// Reads a spreadsheet by its extension: Excel (<c>.xlsx</c>, <c>.xlsm</c>), OpenDocument (<c>.ods</c>), or delimited
    /// text (<c>.csv</c>, <c>.txt</c>, <c>.tsv</c>), whose separator is the one most of the first 20 lines hold.  A file that
    /// can't be read is <see cref="TermbaseError.ImportUnreadable"/>.
    /// </summary>
    public static SheetTable Read(string path, CancellationToken cancel = default)
    {
        var name = Path.GetFileName(path);
        try
        {
            var rows = ExchangeFormats.Of(path) switch
            {
                ExchangeFormat.Excel => Excel(path, cancel),
                ExchangeFormat.OpenDocument => OpenDocument(path, cancel),
                _ => Delimited(ReadText(path), cancel),
            };
            return From(rows);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OpenXmlPackageException or FileFormatException)
        {
            throw new TermbaseException(TermbaseError.ImportUnreadable, [name, ex.Message], ex);
        }
    }

    /// <summary>A table from rows: the first holds the headers; empty rows are dropped, the others cut or padded to the headers.</summary>
    public static SheetTable From(IEnumerable<IReadOnlyList<string>> rows)
    {
        var table = new SheetTable();
        foreach (var row in rows)
        {
            if (row.All(c => c.Trim().Length == 0)) continue;
            if (table.Headers.Count == 0)
            {
                var last = row.Count - 1;
                while (last >= 0 && row[last].Trim().Length == 0) last--;
                table.Headers.AddRange(row.Take(last + 1).Select(h => h.Trim()));
                continue;
            }
            var cells = new string[table.Headers.Count];
            for (var i = 0; i < cells.Length; i++) cells[i] = i < row.Count ? row[i] : "";
            table.Rows.Add(cells);
        }
        return table;
    }

    // ---- Excel ----

    private static List<IReadOnlyList<string>> Excel(string path, CancellationToken cancel)
    {
        using var doc = SpreadsheetDocument.Open(path, false);
        var workbook = doc.WorkbookPart ?? throw new InvalidDataException("The workbook has no sheets.");
        var shared = workbook.SharedStringTablePart?.SharedStringTable?.Elements<S.SharedStringItem>().Select(ItemText).ToList() ?? [];
        var dateStyles = DateStyles(workbook);
        var first = workbook.Workbook?.Sheets?.Elements<S.Sheet>().FirstOrDefault();
        if (first?.Id?.Value is not { } id || workbook.GetPartById(id) is not WorksheetPart part) return [];

        var rows = new List<IReadOnlyList<string>>();
        using var reader = OpenXmlReader.Create(part);
        while (reader.Read())
        {
            if (reader.ElementType != typeof(S.Row) || !reader.IsStartElement) continue;
            cancel.ThrowIfCancellationRequested();
            var row = (S.Row)reader.LoadCurrentElement()!;
            var cells = new List<string>();
            var next = 0;
            foreach (var cell in row.Elements<S.Cell>())
            {
                var column = cell.CellReference?.Value is { } reference ? ColumnIndex(reference) : next;
                while (cells.Count < column) cells.Add("");
                cells.Add(CellText(cell, shared, dateStyles));
                next = cells.Count;
            }
            // Rows the sheet leaves out are empty rows.
            var number = (int)(row.RowIndex?.Value ?? (uint)(rows.Count + 1));
            while (rows.Count < number - 1) rows.Add([]);
            rows.Add(cells);
        }
        return rows;
    }

    /// <summary>The cell formats that show a number as a date: Excel's built-in date formats and custom ones with day or year parts.</summary>
    private static HashSet<uint> DateStyles(WorkbookPart workbook)
    {
        var styles = workbook.WorkbookStylesPart?.Stylesheet;
        var custom = styles?.NumberingFormats?.Elements<S.NumberingFormat>()
            .Where(f => f.NumberFormatId?.Value is not null && IsDateFormat(f.FormatCode?.Value ?? ""))
            .Select(f => f.NumberFormatId!.Value).ToHashSet() ?? [];
        var result = new HashSet<uint>();
        uint index = 0;
        foreach (var format in styles?.CellFormats?.Elements<S.CellFormat>() ?? [])
        {
            var id = format.NumberFormatId?.Value ?? 0;
            if (id is >= 14 and <= 22 or >= 45 and <= 47 || custom.Contains(id)) result.Add(index);
            index++;
        }
        return result;
    }

    private static bool IsDateFormat(string code)
    {
        // Quoted text and colours aside, a format with a day or year part shows a date.
        var bare = new StringBuilder();
        var quoted = false;
        foreach (var c in code)
        {
            if (c == '"') quoted = !quoted;
            else if (!quoted) bare.Append(char.ToLowerInvariant(c));
        }
        var text = System.Text.RegularExpressions.Regex.Replace(bare.ToString(), @"\[[^\]]*\]", "");
        return text.Contains('d') || text.Contains('y');
    }

    private static string CellText(S.Cell cell, List<string> shared, HashSet<uint> dateStyles)
    {
        var type = cell.DataType?.Value;
        var value = cell.CellValue?.Text ?? "";
        if (type == S.CellValues.SharedString)
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < shared.Count ? shared[i] : "";
        if (type == S.CellValues.InlineString) return cell.InlineString is { } inline ? ItemText(inline) : "";
        if (type == S.CellValues.Boolean) return value == "1" ? "true" : "false";
        if (type == S.CellValues.Date) return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso) ? DateText(iso) : value;
        if (type == S.CellValues.String || type == S.CellValues.Error) return value;
        if (cell.StyleIndex?.Value is { } style && dateStyles.Contains(style)
            && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > -657435 and < 2958466)
            return DateText(DateTime.FromOADate(serial));
        return value;
    }

    private static string DateText(DateTime date) =>
        date.TimeOfDay == TimeSpan.Zero ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string ItemText(OpenXmlElement item)
    {
        var sb = new StringBuilder();
        foreach (var t in item.Descendants<S.Text>())
            if (t.Ancestors<S.PhoneticRun>().FirstOrDefault() is null) sb.Append(t.Text);
        return sb.ToString();
    }

    /// <summary>A cell reference's column, from 0 (A1 is 0, AA7 is 26).</summary>
    public static int ColumnIndex(string reference)
    {
        var n = 0;
        foreach (var c in reference)
        {
            if (c is < 'A' or > 'Z') break;
            n = n * 26 + (c - 'A' + 1);
        }
        return Math.Max(0, n - 1);
    }

    // ---- OpenDocument ----

    private static readonly string Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly string TableNs = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly string TextNs = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    /// <summary>The first table of an OpenDocument spreadsheet; repeated rows and cells are written out (up to a sheet's worth).</summary>
    private static List<IReadOnlyList<string>> OpenDocument(string path, CancellationToken cancel)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("content.xml") ?? throw new InvalidDataException("The file has no content.xml.");
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreWhitespace = false });
        var rows = new List<IReadOnlyList<string>>();
        var tables = 0;
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != TableNs) continue;
            if (reader.LocalName == "table" && ++tables > 1) break;
            if (reader.LocalName != "table-row" || tables != 1) continue;
            cancel.ThrowIfCancellationRequested();
            var repeat = Repeat(reader.GetAttribute("number-rows-repeated", TableNs));
            var row = ReadRow(reader);
            // A repeated empty row is how a sheet's unused rows are written; it adds nothing.
            if (row.All(c => c.Length == 0)) { if (repeat < 100) for (var i = 0; i < repeat; i++) rows.Add([]); continue; }
            for (var i = 0; i < Math.Min(repeat, 10_000); i++) rows.Add(row);
        }
        return rows;
    }

    private static int Repeat(string? text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 1;

    private static List<string> ReadRow(XmlReader reader)
    {
        var cells = new List<string>();
        if (reader.IsEmptyElement) return cells;
        var depth = reader.Depth;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != TableNs || reader.LocalName is not ("table-cell" or "covered-table-cell")) continue;
            var repeat = Repeat(reader.GetAttribute("number-columns-repeated", TableNs));
            var type = reader.GetAttribute("value-type", Office);
            var text = type switch
            {
                "date" => reader.GetAttribute("date-value", Office) is { } d && DateTime.TryParse(d, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? DateText(date) : null,
                "float" or "percentage" or "currency" => reader.GetAttribute("value", Office),
                "boolean" => reader.GetAttribute("boolean-value", Office) is "true" ? "true" : "false",
                _ => null,
            };
            var paragraphs = CellParagraphs(reader);
            text ??= paragraphs;
            // Trailing repeated empty cells fill a row to the sheet's width; they are left out.
            if (text.Length == 0 && repeat > 50) continue;
            for (var i = 0; i < repeat; i++) cells.Add(text);
        }
        return cells;
    }

    /// <summary>A cell's paragraphs, one per line, with its spaces, tabs and line breaks.</summary>
    private static string CellParagraphs(XmlReader reader)
    {
        if (reader.IsEmptyElement) return "";
        var sb = new StringBuilder();
        var depth = reader.Depth;
        var paragraphs = 0;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == TextNs)
            {
                switch (reader.LocalName)
                {
                    case "p" when paragraphs++ > 0: sb.Append('\n'); break;
                    case "s": sb.Append(' ', Repeat(reader.GetAttribute("c", TextNs))); break;
                    case "tab": sb.Append('\t'); break;
                    case "line-break": sb.Append('\n'); break;
                }
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace && reader.Depth > depth + 1)
            {
                sb.Append(reader.Value);
            }
        }
        return sb.ToString();
    }

    // ---- delimited text ----

    /// <summary>A text file's text: by its byte order mark, otherwise UTF-8, or Latin-1 when it isn't UTF-8.</summary>
    private static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 2 && (bytes[0] == 0xFF && bytes[1] == 0xFE || bytes[0] == 0xFE && bytes[1] == 0xFF) || bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    /// <summary>The separator most of the first 20 lines hold: tab, semicolon or comma (in that order when level).</summary>
    public static char Separator(string text)
    {
        var lines = text.Split('\n').Take(20).ToList();
        return new[] { '\t', ';', ',' }.OrderByDescending(c => lines.Count(l => l.Contains(c))).First();
    }

    /// <summary>Rows of delimited text: quoted values may hold separators, doubled quotes and line breaks.</summary>
    public static List<IReadOnlyList<string>> Delimited(string text, CancellationToken cancel = default)
    {
        var separator = Separator(text);
        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var startOfCell = true;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(c);
                continue;
            }
            if (c == '"' && startOfCell) { quoted = true; startOfCell = false; continue; }
            if (c == separator) { row.Add(cell.ToString()); cell.Clear(); startOfCell = true; continue; }
            if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString());
                cell.Clear();
                rows.Add(row);
                row = [];
                startOfCell = true;
                if (rows.Count % 1000 == 0) cancel.ThrowIfCancellationRequested();
                continue;
            }
            cell.Append(c);
            startOfCell = false;
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }
}
