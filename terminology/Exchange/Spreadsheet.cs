using System.Globalization;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using S = DocumentFormat.OpenXml.Spreadsheet;

namespace Vocabula.Terminology.Exchange;

/// <summary>What a spreadsheet column holds (#82).</summary>
public enum ColumnKind
{
    /// <summary>Left out.</summary>
    Ignore,
    /// <summary>The entry's number, for matching.</summary>
    EntryNumber,
    /// <summary>Terms in a language.</summary>
    Term,
    EntryField,
    LanguageField,
    TermField,
    /// <summary>A field inside the field of the column before it.</summary>
    SubField,
    CreatedBy,
    CreatedOn,
    ChangedBy,
    ChangedOn,
}

/// <summary>
/// One column's meaning: its kind, the language (an index name, for terms and language and term fields) and the field
/// (a field name, for fields).
/// </summary>
public sealed record SheetColumn(ColumnKind Kind, string? Language = null, string? Field = null);

/// <summary>How a spreadsheet is written: which languages in which order, the separator, synonyms, history and grouping.</summary>
public sealed class SheetWriteOptions
{
    /// <summary>The languages (index names) to write, in this order; every language when empty.</summary>
    public List<string> Languages { get; } = [];

    /// <summary>Between synonyms in one cell, and between the values of a field that occurs more than once.</summary>
    public string Separator { get; set; } = Spreadsheet.DefaultSeparator;

    /// <summary>Each synonym on a row of its own, with the entry's number, instead of all in one cell.</summary>
    public bool RowPerSynonym { get; set; }

    /// <summary>The entry's history in four columns (made by, made on, changed by, changed on).</summary>
    public bool History { get; set; }

    /// <summary>Excel only: the field columns grouped, so they can be folded away.</summary>
    public bool GroupFields { get; set; }

    /// <summary>
    /// Glossary Converter's tags in the headings (<c>Note&gt;&gt;T&lt;&lt;</c>), which say exactly what each column holds;
    /// without them a heading is the language's or field's name alone, and reading guesses (#81).
    /// </summary>
    public bool Tags { get; set; } = true;

    /// <summary>The field columns' order, as <see cref="Spreadsheet.FieldOrder"/> gives it; null for the entries' own (#83: the field list's).</summary>
    public Dictionary<string, int>? Order { get; set; }
}

/// <summary>
/// Spreadsheets as termbase entries (#82, TDD 9.16): which column holds what (<see cref="Guess"/>, or the person's
/// mapping), rows into MultiTerm XML entries (<see cref="ToConcepts"/>) for <see cref="TermbaseImport.Compare"/>, and
/// entries into Excel, CSV or tab-separated text (<see cref="Write"/>).  Columns are tagged as Glossary Converter tags
/// them (<c>&gt;&gt;E&lt;&lt;</c> entry field, <c>&gt;&gt;I&lt;&lt;</c> terms, <c>&gt;&gt;L&lt;&lt;</c> language field,
/// <c>&gt;&gt;T&lt;&lt;</c> term field, <c>&gt;&gt;S&lt;&lt;</c> sub-field, <c>&gt;&gt;X…&lt;&lt;</c> left out), with an
/// <c>entry number</c> column and the history columns <c>_H_CN</c>, <c>_H_CD</c>, <c>_H_MN</c> and <c>_H_MD</c>.
/// Research: Docs/Research/GlossaryConverter_Mechanics.md.
/// </summary>
public static class Spreadsheet
{
    public const string DefaultSeparator = "|";
    public const string EntryNumberHeader = "entry number";
    private static readonly (string Header, ColumnKind Kind)[] HistoryHeaders =
        [("_H_CN", ColumnKind.CreatedBy), ("_H_CD", ColumnKind.CreatedOn), ("_H_MN", ColumnKind.ChangedBy), ("_H_MD", ColumnKind.ChangedOn)];

    // ---- reading: what each column holds ----

    /// <summary>A header's name and tag letter (E, I, L, T, S or X), the tag before or after the name; no tag gives null.</summary>
    public static (string Name, char? Tag) ParseHeader(string header)
    {
        var text = header.Trim();
        var start = text.IndexOf(">>", StringComparison.Ordinal);
        var end = start < 0 ? -1 : text.IndexOf("<<", start + 2, StringComparison.Ordinal);
        if (start < 0 || end < 0 || end == start + 2) return (text, null);
        var tag = char.ToUpperInvariant(text[start + 2]);
        if (tag is not ('E' or 'I' or 'L' or 'T' or 'S' or 'X')) return (text, null);
        return ((text[..start] + text[(end + 2)..]).Trim(), tag);
    }

    /// <summary>
    /// What each column holds, from its header: tags first; then <c>entry number</c> and the history columns; then a
    /// language (the termbase's by name or code, or any language Windows knows by code or name); then a field, placed
    /// where the definition places it, or, for a field the termbase doesn't have, at the entry before the first language
    /// and at the term after it, as Glossary Converter reads untagged columns.
    /// </summary>
    public static List<SheetColumn> Guess(IReadOnlyList<string> headers, TermbaseDefinition definition)
    {
        var columns = new List<SheetColumn>();
        string? language = null;
        foreach (var header in headers)
        {
            var (name, tag) = ParseHeader(header);
            SheetColumn column;
            switch (tag)
            {
                case 'X':
                    column = new(ColumnKind.Ignore);
                    break;
                case 'I':
                    language = LanguageOf(name, definition) ?? name;
                    column = new(ColumnKind.Term, language);
                    break;
                case 'E':
                    column = new(ColumnKind.EntryField, null, name);
                    break;
                case 'L':
                    column = language is null ? new(ColumnKind.EntryField, null, name) : new(ColumnKind.LanguageField, language, name);
                    break;
                case 'T':
                    column = language is null ? new(ColumnKind.EntryField, null, name) : new(ColumnKind.TermField, language, name);
                    break;
                case 'S':
                    column = new(ColumnKind.SubField, null, name);
                    break;
                default:
                    if (name.Length == 0) column = new(ColumnKind.Ignore);
                    else if (string.Equals(name, EntryNumberHeader, StringComparison.OrdinalIgnoreCase)) column = new(ColumnKind.EntryNumber);
                    else if (HistoryHeaders.FirstOrDefault(h => string.Equals(h.Header, name, StringComparison.OrdinalIgnoreCase)) is { Header: not null } history) column = new(history.Kind);
                    else if (LanguageOf(name, definition) is { } found)
                    {
                        language = found;
                        column = new(ColumnKind.Term, found);
                    }
                    else column = FieldColumn(name, language, definition);
                    break;
            }
            columns.Add(column);
        }
        return columns;
    }

    private static SheetColumn FieldColumn(string name, string? language, TermbaseDefinition definition)
    {
        var field = definition.Fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
        var fieldName = field?.Name ?? name;
        bool At(StructureNode? level) => level is not null && EntryValidator.FieldsAt(level).Any(n => n.Name == fieldName);
        if (language is null) return new(ColumnKind.EntryField, null, fieldName);
        if (field is not null && !At(definition.TermLevel))
        {
            if (At(definition.IndexLevel)) return new(ColumnKind.LanguageField, language, fieldName);
            if (At(definition.Structure)) return new(ColumnKind.EntryField, null, fieldName);
        }
        return new(ColumnKind.TermField, language, fieldName);
    }

    /// <summary>
    /// The termbase language a header names (by name, MultiTerm code or Windows' name for it), or, for a language the
    /// termbase doesn't have, its English name; null when the header isn't a language.
    /// </summary>
    public static string? LanguageOf(string header, TermbaseDefinition definition)
    {
        var text = header.Trim();
        if (text.Length == 0) return null;
        if (definition.Languages.FirstOrDefault(l => string.Equals(l.Name, text, StringComparison.OrdinalIgnoreCase)
                || string.Equals(l.Locale, text, StringComparison.OrdinalIgnoreCase)) is { } named)
            return named.Name;
        var culture = CultureOf(text);
        if (culture is null) return null;
        var same = definition.Languages.FirstOrDefault(l => MultiTermLocales.ToCulture(l.Locale)?.Name is { } n && string.Equals(n, culture.Name, StringComparison.OrdinalIgnoreCase));
        if (same is not null) return same.Name;
        // "en" for a termbase with one English: that one.
        var neutral = definition.Languages.Where(l => MultiTermLocales.ToCulture(l.Locale)?.TwoLetterISOLanguageName == culture.TwoLetterISOLanguageName).ToList();
        if (culture.IsNeutralCulture && neutral.Count == 1) return neutral[0].Name;
        return culture.EnglishName;
    }

    /// <summary>The language a header names by code (en-GB, EN_GB, de) or name (German, Deutsch, English (United Kingdom)), or null.</summary>
    private static CultureInfo? CultureOf(string text)
    {
        var code = text.Replace('_', '-');
        if (code.Length is >= 2 and <= 16 && code.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            if (MultiTermLocales.ToCulture(code) is { } mt) return mt;
            try
            {
                var c = CultureInfo.GetCultureInfo(code);
                if (c.ThreeLetterWindowsLanguageName != "ZZZ" && c.EnglishName.Length > 0 && !c.EnglishName.StartsWith("Unknown", StringComparison.Ordinal)) return c;
            }
            catch (CultureNotFoundException) { }
        }
        return CultureInfo.GetCultures(CultureTypes.AllCultures).FirstOrDefault(c => c.Name.Length > 0
            && (string.Equals(c.EnglishName, text, StringComparison.OrdinalIgnoreCase) || string.Equals(c.NativeName, text, StringComparison.OrdinalIgnoreCase)));
    }

    // ---- reading: rows into entries ----

    /// <summary>
    /// Each row as an entry, its columns as the mapping says: terms split on the separator, a term field's values given
    /// to the terms in turn when there are as many (otherwise to the first term), a field that may occur more than once
    /// split too, typed values written as the termbase writes them (dates, yes/no), the history columns as the entry's
    /// history.  Rows with the same entry number are merged into one entry, so a file with a row per synonym reads back
    /// whole.
    /// </summary>
    public static IEnumerable<XElement> ToConcepts(SheetTable table, IReadOnlyList<SheetColumn> columns, TermbaseDefinition definition,
        string separator = DefaultSeparator, CancellationToken cancel = default)
    {
        var byNumber = new Dictionary<int, Entry>();
        var order = new List<Entry>();
        foreach (var row in table.Rows)
        {
            cancel.ThrowIfCancellationRequested();
            var entry = ToEntry(row, columns, definition, separator);
            if (entry.Id > 0 && byNumber.TryGetValue(entry.Id, out var first))
            {
                var merged = DuplicateMerge.Build([first, entry], definition).Merged;
                var at = order.IndexOf(first);
                order[at] = merged;
                byNumber[entry.Id] = merged;
                continue;
            }
            if (entry.Id > 0) byNumber[entry.Id] = entry;
            order.Add(entry);
        }
        return order.Select(e => e.Xml);
    }

    private static Entry ToEntry(string[] row, IReadOnlyList<SheetColumn> columns, TermbaseDefinition definition, string separator)
    {
        var entry = Entry.New();
        string? createdBy = null, createdOn = null, changedBy = null, changedOn = null;
        XElement? lastField = null;
        LanguageGroup? language = null;
        var terms = new List<TermGroup>();
        for (var i = 0; i < columns.Count && i < row.Length; i++)
        {
            var column = columns[i];
            var value = row[i].Trim();
            if (column.Kind is not ColumnKind.SubField) lastField = null;
            if (value.Length == 0 && column.Kind != ColumnKind.Term) continue;
            switch (column.Kind)
            {
                case ColumnKind.EntryNumber:
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0) entry.Id = n;
                    break;
                case ColumnKind.CreatedBy: createdBy = value; break;
                case ColumnKind.CreatedOn: createdOn = value; break;
                case ColumnKind.ChangedBy: changedBy = value; break;
                case ColumnKind.ChangedOn: changedOn = value; break;
                case ColumnKind.Term:
                    language = Language(entry, column.Language!, definition);
                    terms = Split(value, separator).Select(t => language.AddTerm(t)).ToList();
                    break;
                case ColumnKind.EntryField:
                    lastField = AddValues(entry.Xml, column.Field!, value, definition, separator, (type, v) => entry.AddField(type, v));
                    break;
                case ColumnKind.LanguageField when column.Language is { } l:
                {
                    var lg = language is not null && string.Equals(language.IndexName, l, StringComparison.OrdinalIgnoreCase) ? language : Language(entry, l, definition);
                    lastField = AddValues(lg.Xml, column.Field!, value, definition, separator, (type, v) => lg.AddField(type, v));
                    break;
                }
                case ColumnKind.TermField when column.Language is { } l:
                {
                    var target = language is not null && string.Equals(language.IndexName, l, StringComparison.OrdinalIgnoreCase)
                        ? terms
                        : entry.Language(l)?.Terms.ToList() ?? [];
                    if (target.Count == 0) break;
                    // One value per synonym, in turn, empty ones included, when there are as many.
                    var values = separator.Length == 0 ? [value] : value.Split(separator);
                    if (target.Count > 1 && values.Length == target.Count)
                    {
                        for (var t = 0; t < target.Count; t++)
                            if (Typed(column.Field!, values[t], definition) is { } v) lastField = target[t].AddField(column.Field!, v).Xml;
                    }
                    else lastField = AddValues(target[0].Xml, column.Field!, value, definition, separator, (type, v) => target[0].AddField(type, v));
                    break;
                }
                case ColumnKind.SubField when lastField is not null:
                    if (Typed(column.Field!, value, definition) is { } sub) new Field(lastField).AddSubField(column.Field!, sub);
                    break;
            }
        }
        if (createdBy is not null || createdOn is not null)
            entry.AddTransaction("origination", createdBy ?? "", HistoryDate(createdOn));
        if (changedBy is not null || changedOn is not null)
            entry.AddTransaction("modification", changedBy ?? createdBy ?? "", HistoryDate(changedOn ?? createdOn));
        return entry;
    }

    private static DateTime HistoryDate(string? text) => text is not null && FieldValues.TryParseDate(text, out var d) ? d : DateTime.Now;

    private static LanguageGroup Language(Entry entry, string name, TermbaseDefinition definition)
    {
        if (entry.Language(name) is { } existing) return existing;
        var locale = definition.Index(name)?.Locale
            ?? (CultureOf(name) is { } c ? MultiTermLocales.ToCode(c) : "");
        return entry.AddLanguage(name, locale);
    }

    /// <summary>A field's values: split on the separator when the field may occur more than once, each written as its type wants.</summary>
    private static XElement? AddValues(XElement level, string field, string value, TermbaseDefinition definition, string separator, Func<string, string, Field> add)
    {
        var multiple = definition.Structure.Descendants().Where(n => n.Level == StructureLevel.Field && n.Name == field).All(n => n.Multiple);
        XElement? last = null;
        foreach (var v in multiple ? Split(value, separator) : [value])
            if (Typed(field, v, definition) is { } typed) last = add(field, typed).Xml;
        return last;
    }

    /// <summary>A value as the termbase writes its field's type: dates as MultiTerm does, yes as √ (no as nothing).</summary>
    private static string? Typed(string field, string value, TermbaseDefinition definition)
    {
        var text = value.Trim();
        if (text.Length == 0) return null;
        return definition.Field(field)?.Type switch
        {
            FieldType.Date => FieldValues.TryParseDate(text, out var d) ? d.ToString(FieldValues.DateFormat, CultureInfo.InvariantCulture) : text,
            FieldType.Boolean => text.ToLowerInvariant() is "√" or "true" or "yes" or "y" or "1" or "x" or "ja" or "oui" or "sí" or "si" or "vero" or "wahr" ? FieldValues.BooleanTrue : null,
            _ => text,
        };
    }

    private static IEnumerable<string> Split(string value, string separator) =>
        (separator.Length == 0 ? [value] : value.Split(separator)).Select(s => s.Trim()).Where(s => s.Length > 0);

    // ---- writing ----

    /// <summary>
    /// The columns a termbase writes as: entry number, history, entry fields, then for each language its terms, its fields
    /// and its terms' fields.  At each level the fields go in the order the entries hold them (<paramref name="order"/>,
    /// from <see cref="FieldOrder"/>), so a round trip keeps it; fields the entries don't hold follow, as the definition
    /// places them (#81).
    /// </summary>
    public static List<(string Header, SheetColumn Column)> Layout(TermbaseDefinition definition, SheetWriteOptions options,
        IReadOnlyDictionary<string, int>? order = null)
    {
        IEnumerable<StructureNode> Ordered(IEnumerable<StructureNode> nodes, string level) =>
            order is null ? nodes : nodes.OrderBy(n => order.TryGetValue(level + "	" + n.Name, out var rank) ? rank : int.MaxValue);
        string Tagged(string name, char tag) => options.Tags ? $"{name}>>{tag}<<" : name;
        var columns = new List<(string, SheetColumn)> { (EntryNumberHeader, new SheetColumn(ColumnKind.EntryNumber)) };
        if (options.History)
            columns.AddRange(HistoryHeaders.Select(h => (h.Header, new SheetColumn(h.Kind))));
        void Fields(StructureNode? level, ColumnKind kind, char tag, string? language)
        {
            if (level is null) return;
            foreach (var node in Ordered(EntryValidator.FieldsAt(level), kind.ToString()))
            {
                columns.Add((Tagged(node.Name, tag), new SheetColumn(kind, language, node.Name)));
                foreach (var sub in EntryValidator.FieldsAt(node))
                    columns.Add((Tagged(sub.Name, 'S'), new SheetColumn(ColumnKind.SubField, language, sub.Name)));
            }
        }
        Fields(definition.Structure, ColumnKind.EntryField, 'E', null);
        var languages = options.Languages.Count > 0
            ? options.Languages.Select(n => definition.Index(n)).OfType<IndexDefinition>().ToList()
            : definition.Languages.ToList();
        foreach (var language in languages)
        {
            // The terms first: a language's fields and its terms' fields belong to the terms column before them.
            columns.Add((Tagged(language.Name, 'I'), new SheetColumn(ColumnKind.Term, language.Name)));
            Fields(definition.IndexLevel, ColumnKind.LanguageField, 'L', language.Name);
            Fields(definition.TermLevel, ColumnKind.TermField, 'T', language.Name);
        }
        return columns;
    }

    /// <summary>
    /// The order entries hold their fields in, at the entry, language and term levels (keyed by the column kind and the
    /// field's name), each field ranked where it is first met (#81).
    /// </summary>
    public static Dictionary<string, int> FieldOrder(IEnumerable<Entry> entries)
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        void Meet(ColumnKind kind, IEnumerable<Field> fields)
        {
            foreach (var field in fields) order.TryAdd(kind + "	" + field.Type, order.Count);
        }
        foreach (var entry in entries)
        {
            Meet(ColumnKind.EntryField, entry.Fields);
            foreach (var language in entry.Languages)
            {
                Meet(ColumnKind.LanguageField, language.Fields);
                foreach (var term in language.Terms) Meet(ColumnKind.TermField, term.Fields);
            }
        }
        return order;
    }

    /// <summary>
    /// Writes entries as a spreadsheet: Excel for <c>.xlsx</c>, comma-separated for <c>.csv</c>, tab-separated otherwise
    /// (UTF-8 with a byte order mark; line breaks in values become spaces).  Each entry is a row, or a row per synonym;
    /// multimedia fields give their file names.  Written beside its place and moved there.  Returns the entries written.
    /// </summary>
    public static int Write(TtbTermbase termbase, string path, SheetWriteOptions options, IReadOnlyList<int>? ids = null,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var list = ids ?? termbase.EntryIds();
        var layout = Layout(termbase.Definition, options, options.Order ?? FieldOrder(list.Take(1000).Select(termbase.GetEntry).OfType<Entry>()));
        var full = Path.GetFullPath(path);
        var temp = full + ".part";
        var written = 0;
        IEnumerable<string[]> Rows()
        {
            foreach (var id in list)
            {
                cancel.ThrowIfCancellationRequested();
                if (termbase.GetEntry(id) is not { } entry) continue;
                foreach (var row in RowsOf(entry, layout, options)) yield return row;
                written++;
                progress?.Report((double)written / Math.Max(1, list.Count));
            }
        }
        try
        {
            var headers = layout.Select(c => c.Header).ToList();
            if (ExchangeFormats.Of(full) == ExchangeFormat.Excel) WriteExcel(temp, headers, layout.Select(c => c.Column).ToList(), Rows(), options.GroupFields);
            else WriteDelimited(temp, headers, Rows(), ExchangeFormats.Of(full) == ExchangeFormat.Csv ? ',' : '\t');
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        return written;
    }

    /// <summary>An entry's row (or a row for each synonym), in the layout's columns.</summary>
    internal static IEnumerable<string[]> RowsOf(Entry entry, IReadOnlyList<(string Header, SheetColumn Column)> layout, SheetWriteOptions options)
    {
        var separator = options.Separator;
        var origination = entry.Transactions.FirstOrDefault(t => t.Type == "origination");
        var modification = entry.Transactions.LastOrDefault(t => t.Type == "modification");
        var rowCount = options.RowPerSynonym ? Math.Max(1, entry.Languages.Select(l => l.Terms.Count()).DefaultIfEmpty(0).Max()) : 1;
        for (var r = 0; r < rowCount; r++)
        {
            var row = new string[layout.Count];
            Field[] parents = [];
            for (var i = 0; i < layout.Count; i++)
            {
                var column = layout[i].Column;
                var first = r == 0;
                string Join(IEnumerable<Field> fields) => string.Join(separator, fields.Select(f => Clean(f.Value)));
                row[i] = column.Kind switch
                {
                    ColumnKind.EntryNumber => entry.Id.ToString(CultureInfo.InvariantCulture),
                    ColumnKind.CreatedBy when first => origination?.User ?? "",
                    ColumnKind.CreatedOn when first => HistoryText(origination),
                    ColumnKind.ChangedBy when first => modification?.User ?? "",
                    ColumnKind.ChangedOn when first => HistoryText(modification),
                    ColumnKind.EntryField when first => Join(parents = entry.Fields.Where(f => f.Type == column.Field).ToArray()),
                    ColumnKind.LanguageField when first => Join(parents = entry.Language(column.Language!)?.Fields.Where(f => f.Type == column.Field).ToArray() ?? []),
                    ColumnKind.Term => TermsText(entry, column.Language!, r, options),
                    ColumnKind.TermField => TermFieldText(entry, column, r, options, out parents),
                    ColumnKind.SubField => Join(parents.Take(1).SelectMany(p => p.SubFields).Where(f => f.Type == column.Field)),
                    _ => "",
                };
                if (column.Kind is ColumnKind.EntryField or ColumnKind.LanguageField && !first) parents = [];
            }
            yield return row;
        }
    }

    private static string HistoryText(Transaction? t) =>
        t?.Date is { } d ? d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "";

    private static string TermsText(Entry entry, string language, int row, SheetWriteOptions options)
    {
        var terms = entry.Language(language)?.Terms.Select(t => Clean(t.Text)).ToList() ?? [];
        if (!options.RowPerSynonym) return string.Join(options.Separator, terms);
        return row < terms.Count ? terms[row] : "";
    }

    /// <summary>
    /// A term field: on a row per synonym, that synonym's values; otherwise, with one term, all its values, and with
    /// several, each term's first value in turn, so the values line up with the terms.
    /// </summary>
    private static string TermFieldText(Entry entry, SheetColumn column, int row, SheetWriteOptions options, out Field[] parents)
    {
        var terms = entry.Language(column.Language!)?.Terms.ToList() ?? [];
        string Values(TermGroup t, out Field[] fields)
        {
            fields = t.Fields.Where(f => f.Type == column.Field).ToArray();
            return string.Join(options.Separator, fields.Select(f => Clean(f.Value)));
        }
        if (options.RowPerSynonym)
        {
            if (row < terms.Count) return Values(terms[row], out parents);
            parents = [];
            return "";
        }
        if (terms.Count == 1) return Values(terms[0], out parents);
        var firsts = terms.Select(t => t.Fields.FirstOrDefault(f => f.Type == column.Field)).ToList();
        parents = firsts.OfType<Field>().Take(1).ToArray();
        return firsts.All(f => f is null) ? "" : string.Join(options.Separator, firsts.Select(f => f is null ? "" : Clean(f.Value)));
    }

    /// <summary>A value on one line, as a cell holds it.</summary>
    private static string Clean(string value) => value.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');

    internal static void WriteDelimited(string path, IReadOnlyList<string> headers, IEnumerable<string[]> rows, char separator)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        string Cell(string v) => v.IndexOfAny([separator, '"']) >= 0 || v != v.Trim() ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        writer.Write(string.Join(separator, headers.Select(Cell)));
        writer.Write("\r\n");
        foreach (var row in rows)
        {
            writer.Write(string.Join(separator, row.Select(Cell)));
            writer.Write("\r\n");
        }
    }

    /// <param name="columns">The columns' kinds, for widths and grouping; null for a plain table (#20).</param>
    internal static void WriteExcel(string path, IReadOnlyList<string> headers, IReadOnlyList<SheetColumn>? columns, IEnumerable<string[]> rows, bool group, string sheet = "Termbase")
    {
        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var workbook = doc.AddWorkbookPart();
        workbook.Workbook = new S.Workbook();
        var styles = workbook.AddNewPart<WorkbookStylesPart>();
        styles.Stylesheet = Stylesheet();
        var sheetPart = workbook.AddNewPart<WorksheetPart>();
        // Widths from the header and the first rows, so writing stays one pass.
        var buffered = new List<string[]>();
        var enumerator = rows.GetEnumerator();
        while (buffered.Count < 200 && enumerator.MoveNext()) buffered.Add(enumerator.Current);
        IEnumerable<string[]> Rest()
        {
            foreach (var r in buffered) yield return r;
            while (enumerator.MoveNext()) yield return enumerator.Current;
        }

        using (var writer = OpenXmlWriter.Create(sheetPart))
        {
            writer.WriteStartElement(new S.Worksheet());
            // The header row stays in view.
            writer.WriteElement(new S.SheetViews(new S.SheetView(new S.Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = S.PaneValues.BottomLeft, State = S.PaneStateValues.Frozen })
            { WorkbookViewId = 0 }));
            if (group) writer.WriteElement(new S.SheetFormatProperties { DefaultRowHeight = 15, OutlineLevelColumn = 1 });
            writer.WriteStartElement(new S.Columns());
            for (var i = 0; i < headers.Count; i++)
            {
                var longest = buffered.Select(r => r[i].Length).Append(headers[i].Length).Max();
                var term = columns?[i].Kind == ColumnKind.Term;
                var width = Math.Clamp(longest + 2, term ? 18 : 10, 60);
                var col = new S.Column { Min = (uint)(i + 1), Max = (uint)(i + 1), Width = width, CustomWidth = true };
                if (group && columns?[i].Kind is ColumnKind.EntryField or ColumnKind.LanguageField or ColumnKind.TermField or ColumnKind.SubField)
                    col.OutlineLevel = 1;
                writer.WriteElement(col);
            }
            writer.WriteEndElement();
            writer.WriteStartElement(new S.SheetData());
            WriteRow(writer, 1, headers, header: true);
            uint number = 2;
            foreach (var row in Rest()) WriteRow(writer, number++, row, header: false);
            writer.WriteEndElement();
            writer.WriteEndElement();
        }
        workbook.Workbook.AppendChild(new S.Sheets(new S.Sheet { Id = workbook.GetIdOfPart(sheetPart), SheetId = 1, Name = sheet }));
        workbook.Workbook.Save();
    }

    private static void WriteRow(OpenXmlWriter writer, uint number, IReadOnlyList<string> cells, bool header)
    {
        writer.WriteStartElement(new S.Row { RowIndex = number });
        for (var i = 0; i < cells.Count; i++)
        {
            if (cells[i].Length == 0) continue;
            var cell = new S.Cell { CellReference = ColumnName(i) + number.ToString(CultureInfo.InvariantCulture), DataType = S.CellValues.InlineString };
            if (header) cell.StyleIndex = 1;
            cell.AppendChild(new S.InlineString(new S.Text(cells[i]) { Space = SpaceProcessingModeValues.Preserve }));
            writer.WriteElement(cell);
        }
        writer.WriteEndElement();
    }

    /// <summary>A column's letters from its index (0 is A, 26 is AA).</summary>
    public static string ColumnName(int index)
    {
        var name = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26) name = (char)('A' + (n - 1) % 26) + name;
        return name;
    }

    /// <summary>Two cell styles: plain, and the header (bold on a light fill, with a line below).</summary>
    private static S.Stylesheet Stylesheet() => new(
        new S.Fonts(new S.Font(), new S.Font(new S.Bold())) { Count = 2 },
        new S.Fills(
            new S.Fill(new S.PatternFill { PatternType = S.PatternValues.None }),
            new S.Fill(new S.PatternFill { PatternType = S.PatternValues.Gray125 }),
            new S.Fill(new S.PatternFill(new S.ForegroundColor { Rgb = "FFE3EFEC" }) { PatternType = S.PatternValues.Solid })) { Count = 3 },
        new S.Borders(new S.Border(), new S.Border(new S.LeftBorder(), new S.RightBorder(), new S.TopBorder(), new S.BottomBorder { Style = S.BorderStyleValues.Thin, Color = new S.Color { Rgb = "FF7A9A93" } }, new S.DiagonalBorder())) { Count = 2 },
        new S.CellFormats(
            new S.CellFormat(),
            new S.CellFormat { FontId = 1, FillId = 2, BorderId = 1, ApplyFont = true, ApplyFill = true, ApplyBorder = true }) { Count = 2 });
}
