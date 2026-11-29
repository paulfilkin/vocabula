using System.Globalization;
using System.Xml.Linq;

namespace Vocabula.Terminology.Model;

/// <summary>A term as the term table stores it: the index it belongs to and its text.</summary>
public readonly record struct TermRow(string IndexName, string Locale, string Text);

/// <summary>
/// A row of the field index (<c>mtFieldsValues</c>), which termbase filters and full-text search read.  Level is 0 for
/// the entry, 1 for a language and 2 for a term.  CompleteValue is null where .sdltb files leave it empty (multimedia
/// fields; MultiTerm's older files leave it empty for history too, newer ones have it).
/// </summary>
public readonly record struct FieldValueRow(string Index, int Level, string Path, string Value, string? CompleteValue);

/// <summary>
/// Derives the term rows and field index rows an entry needs, by the rules termbases follow (TTB_Format_Findings.md 2.5).
/// The rows are always rebuilt whole from the entry XML; nothing is diffed.
/// </summary>
public static class EntryRows
{
    public const string EntryLevelIndex = "_Entry_Level_";
    private const int ShortValueLength = 50;
    private const string XrefMarker = "_#_hasXref_#_|";

    /// <summary>One row per term of every language group, with tabs and line breaks replaced by spaces.</summary>
    public static IEnumerable<TermRow> Terms(Entry entry)
    {
        foreach (var lg in entry.Languages)
            foreach (var tg in lg.Terms)
                yield return new TermRow(lg.IndexName, lg.Locale, CleanTerm(tg.Text));
    }

    /// <summary>A term as it goes into the term table: tabs, carriage returns and line feeds become spaces, and spaces at
    /// either end are removed.</summary>
    public static string CleanTerm(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

    /// <summary>A term as .sdltb term tables and field index keep it: as <see cref="CleanTerm"/>, but only plain spaces
    /// are removed from the ends (a no-break space stays).</summary>
    public static string SdltbTerm(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim(' ');

    /// <summary>The field index rows for an entry, as .ttb files have them.</summary>
    public static List<FieldValueRow> FieldValues(Entry entry) => Build(entry, sdltb: false);

    /// <summary>
    /// The field index rows for an entry, as .sdltb files have them: terms and field values trimmed of spaces, no
    /// first-term row, no complete value for multimedia fields and cross-reference targets, and the values of
    /// <paramref name="numberFields"/> written as MultiTerm sorts them (<see cref="SdltbNumber"/>).
    /// </summary>
    public static List<FieldValueRow> SdltbFieldValues(Entry entry, IReadOnlySet<string>? numberFields = null) => Build(entry, sdltb: true, numberFields);

    /// <summary>
    /// A number as .sdltb field indexes hold it, so that numbers sort as text (#12, read from a termbase MultiTerm 19
    /// made): five decimals, the whole padded with zeros to 25 characters, a minus sign taking the first
    /// ("-000000000000000003.75000").  Null for text that isn't a number, which is then kept as it is.
    /// </summary>
    public static string? SdltbNumber(string value)
    {
        if (!decimal.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return null;
        var digits = Math.Abs(Math.Round(number, 5)).ToString("F5", CultureInfo.InvariantCulture);
        return number < 0 ? "-" + digits.PadLeft(24, '0') : digits.PadLeft(25, '0');
    }

    private static List<FieldValueRow> Build(Entry entry, bool sdltb, IReadOnlySet<string>? numberFields = null)
    {
        var rows = new List<FieldValueRow>();

        foreach (var system in entry.Xml.Elements("system").Where(s => (string?)s.Attribute("type") == "entryClass"))
            Add(rows, EntryLevelIndex, 0, "system[@type='entryClass']", system.Value);
        Level(rows, entry.Xml, EntryLevelIndex, 0, sdltb, numberFields);

        foreach (var lg in entry.Languages)
        {
            var index = lg.IndexName;
            var first = true;
            foreach (var tg in lg.Terms)
            {
                // .sdltb files keep terms here as their term tables do; .ttb files as the entry has them.
                var text = sdltb ? SdltbTerm(tg.Text) : tg.Text;
                Add(rows, index, 1, "tG/t", text);
                if (first && text.Length > 0 && !sdltb)
                {
                    Add(rows, index, 1, "tG/t[1]", text);
                    first = false;
                }
            }
            Level(rows, lg.Xml, index, 1, sdltb, numberFields);
            foreach (var tg in lg.Terms)
                Level(rows, tg.Xml, index, 2, sdltb, numberFields);
        }
        return rows;
    }

    /// <summary>History and fields that are direct children of one level (entry, language or term).</summary>
    private static void Level(List<FieldValueRow> rows, XElement parent, string index, int level, bool sdltb, IReadOnlySet<string>? numberFields)
    {
        foreach (var t in Transaction.In(parent))
        {
            var type = t.Type;
            Add(rows, index, level, $"trG[tr/@type='{type}']/tr", t.User);
            Add(rows, index, level, $"trG[tr/@type='{type}']/dt", t.DateText);
        }
        foreach (var f in Field.In(parent))
        {
            var path = $"dG[d/@type='{f.Type}']/d";
            var value = sdltb ? f.Value.Trim(' ') : f.Value;
            if (sdltb && numberFields?.Contains(f.Type) == true && SdltbNumber(value) is { } sortable)
            {
                // The value sorted as text; the complete value as written.
                if (value.Length > 0) rows.Add(new FieldValueRow(index, level, path, sortable, value));
            }
            else Add(rows, index, level, path, value, complete: !sdltb || f.MultimediaId is null);
            // A cross-reference adds a row holding its target, e.g. "_#_hasXref_#_|English:photo printer".
            foreach (var xref in f.Xrefs)
            {
                var link = xref.Attributes().FirstOrDefault(a => a.Name.LocalName is "Ulink" or "Clink" or "Tlink");
                if (link is not null) Add(rows, index, level, path, XrefMarker + link.Value, complete: !sdltb);
            }
        }
    }

    private static void Add(List<FieldValueRow> rows, string index, int level, string path, string value, bool complete = true)
    {
        if (string.IsNullOrEmpty(value)) return;
        var shortValue = value.Length > ShortValueLength ? value[..ShortValueLength] : value;
        rows.Add(new FieldValueRow(index, level, path, shortValue, complete ? value : null));
    }
}
