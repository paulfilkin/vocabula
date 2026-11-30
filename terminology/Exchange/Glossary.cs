using System.Globalization;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Terminology.Exchange;

/// <summary>How a glossary document sets out the entries (#18).</summary>
public enum GlossaryArrangement
{
    /// <summary>Each entry as a block: the sort language's term, then the other languages with their fields.</summary>
    Dictionary,
    /// <summary>A row per entry: a column for each language and each field chosen.</summary>
    Table,
}

/// <summary>What a glossary document does with forbidden (deprecated or superseded) terms.</summary>
public enum GlossaryForbidden
{
    /// <summary>Shown like the others.</summary>
    Show,
    /// <summary>Shown struck through and marked.</summary>
    Mark,
    /// <summary>Left out.</summary>
    Leave,
}

/// <summary>Where a field sits in an entry, for choosing it in a glossary layout.</summary>
public enum GlossaryFieldLevel
{
    Entry,
    Language,
    Term,
}

/// <summary>A field shown in a glossary document: its name in the termbase, where it sits, and its label (empty for none).</summary>
public sealed class GlossaryField
{
    public string Name { get; set; } = "";
    public GlossaryFieldLevel Level { get; set; }
    public string Label { get; set; } = "";
}

/// <summary>
/// A glossary document's layout (#18): the cover page, the content, the arrangement and the formatting, kept by name in
/// the settings and used with any termbase (fields and languages it doesn't have are passed over).  The texts are the
/// person's own; the library adds no words of its own (<see cref="GlossaryWords"/>).
/// </summary>
public sealed class GlossaryLayout
{
    public string Name { get; set; } = "";

    // ---- the cover ----
    public bool Cover { get; set; } = true;
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Customer { get; set; } = "";
    public string PreparedBy { get; set; } = "";
    /// <summary>As typed; empty for the day the document is made.</summary>
    public string Date { get; set; } = "";
    public string Version { get; set; } = "";
    public string Introduction { get; set; } = "";
    /// <summary>A picture file for the cover (PNG, JPEG, GIF or BMP); empty for none.</summary>
    public string Logo { get; set; } = "";

    // ---- the content ----
    /// <summary>The languages to show, by index name, in order; empty for all, the sort language first.</summary>
    public List<string> Languages { get; set; } = [];
    /// <summary>The language the entries are sorted and lettered by; empty for the first shown.</summary>
    public string SortLanguage { get; set; } = "";
    public List<GlossaryField> Fields { get; set; } = [];
    public bool Pictures { get; set; } = true;
    public GlossaryForbidden Forbidden { get; set; } = GlossaryForbidden.Mark;

    // ---- the arrangement ----
    public GlossaryArrangement Arrangement { get; set; } = GlossaryArrangement.Dictionary;
    public bool LetterHeadings { get; set; } = true;
    public bool LetterNewPage { get; set; }
    public bool Contents { get; set; }

    // ---- the formatting ----
    /// <summary>"A4" or "Letter".</summary>
    public string PageSize { get; set; } = "A4";
    public bool Landscape { get; set; }
    public double MarginCm { get; set; } = 2.0;
    public string Font { get; set; } = "Calibri";
    public double FontSize { get; set; } = 10;
    public double TermSize { get; set; } = 12;
    /// <summary>The colour of headings and terms, as #RRGGBB.</summary>
    public string Colour { get; set; } = "#1F4E79";
    public bool Header { get; set; } = true;
    public bool PageNumbers { get; set; } = true;

    public GlossaryLayout Clone() => new()
    {
        Name = Name, Cover = Cover, Title = Title, Subtitle = Subtitle, Customer = Customer, PreparedBy = PreparedBy, Date = Date,
        Version = Version, Introduction = Introduction, Logo = Logo, Languages = [.. Languages], SortLanguage = SortLanguage,
        Fields = Fields.Select(f => new GlossaryField { Name = f.Name, Level = f.Level, Label = f.Label }).ToList(),
        Pictures = Pictures, Forbidden = Forbidden, Arrangement = Arrangement, LetterHeadings = LetterHeadings, LetterNewPage = LetterNewPage,
        Contents = Contents, PageSize = PageSize, Landscape = Landscape, MarginCm = MarginCm, Font = Font, FontSize = FontSize,
        TermSize = TermSize, Colour = Colour, Header = Header, PageNumbers = PageNumbers,
    };
}

/// <summary>A field's value in a glossary document: its column (the label, or the field's name without one), its label (empty for none) and the value.</summary>
public sealed record GlossaryValue(string Column, string Label, string Value);

/// <summary>
/// The words a glossary document needs besides the person's own, in the interface's language, given by the application:
/// the contents page's heading, the page number with {0} where the number goes, the cover's lines with {0}, and the
/// mark after a forbidden term.
/// </summary>
public sealed record GlossaryWords(string Contents, string Page, string PreparedFor, string PreparedBy, string Version, string ForbiddenMark);

/// <summary>A term in a glossary document: its text and whether it is forbidden.</summary>
public sealed record GlossaryTerm(string Text, bool Forbidden, IReadOnlyList<GlossaryValue> Fields, IReadOnlyList<int> Pictures);

/// <summary>A language of an entry in a glossary document: its index name, culture, terms and fields.</summary>
public sealed record GlossaryLanguage(string Name, CultureInfo? Culture, IReadOnlyList<GlossaryTerm> Terms, IReadOnlyList<GlossaryValue> Fields,
    IReadOnlyList<int> Pictures)
{
    public bool RightToLeft => Culture?.TextInfo.IsRightToLeft == true;
}

/// <summary>An entry in a glossary document: its number, the heading term, its letter, its fields and languages in the layout's order.</summary>
public sealed record GlossaryEntry(int Id, string Heading, string Letter, IReadOnlyList<GlossaryValue> Fields, IReadOnlyList<int> Pictures,
    IReadOnlyList<GlossaryLanguage> Languages);

/// <summary>A glossary document's content: the languages shown, the sort language, the field columns (table) and the entries in order.</summary>
public sealed record GlossaryContent(IReadOnlyList<(string Name, CultureInfo? Culture)> Languages, string SortLanguage, IReadOnlyList<string> FieldColumns,
    IReadOnlyList<GlossaryEntry> Entries)
{
    /// <summary>
    /// The content for a layout: the termbase's entries (or those given), each with the languages and fields the layout
    /// shows, sorted by the sort language's first term (by its culture's rules; an entry without one by its first term
    /// shown), with the letter each starts with (# for one that doesn't start with a letter).  At most
    /// <paramref name="most"/> entries, for a preview.
    /// </summary>
    public static GlossaryContent Build(TtbTermbase termbase, GlossaryLayout layout, IReadOnlySet<int>? among = null, int? most = null, CancellationToken cancel = default)
    {
        var definition = termbase.Definition;
        var indexes = termbase.Indexes;
        var shown = layout.Languages.Count == 0
            ? indexes.Select(i => i.Name).ToList()
            : layout.Languages.Where(l => indexes.Any(i => string.Equals(i.Name, l, StringComparison.OrdinalIgnoreCase))).ToList();
        if (shown.Count == 0) shown = indexes.Select(i => i.Name).ToList();
        var sort = shown.FirstOrDefault(l => string.Equals(l, layout.SortLanguage, StringComparison.OrdinalIgnoreCase)) ?? shown.FirstOrDefault() ?? "";
        // The sort language first, the others in the layout's order.
        if (layout.Languages.Count == 0 && sort.Length > 0) shown = [sort, .. shown.Where(l => l != sort)];
        CultureInfo? CultureOf(string name) => indexes.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)) is { } i ? MultiTermLocales.ToCulture(i.Locale) : null;
        var languages = shown.Select(l => (l, CultureOf(l))).ToList();
        var sortCulture = CultureOf(sort) ?? CultureInfo.InvariantCulture;

        string? status = definition.Fields.FirstOrDefault(f => DataCategories.OfField(f.Name) == DataCategories.AdministrativeStatus)?.Name;
        var fields = layout.Fields.Where(f => definition.Field(f.Name) is not null).ToList();
        bool IsPicture(string name) => definition.Field(name)?.Type == FieldType.Multimedia;
        static string Column(GlossaryField f) => f.Label.Trim().Length > 0 ? f.Label.Trim() : f.Name;

        List<GlossaryValue> Values(IEnumerable<Field> source, GlossaryFieldLevel level) =>
            fields.Where(f => f.Level == level && !IsPicture(f.Name))
                .SelectMany(f => source.Where(x => x.Type == f.Name).Select(x => new GlossaryValue(Column(f), f.Label.Trim(), x.Value.Trim())))
                .Where(x => x.Value.Length > 0).ToList();
        List<int> Pictures(IEnumerable<Field> source, GlossaryFieldLevel level) =>
            !layout.Pictures ? [] : fields.Where(f => f.Level == level && IsPicture(f.Name))
                .SelectMany(f => source.Where(x => x.Type == f.Name).Select(x => x.MultimediaId)).OfType<int>().ToList();

        var entries = new List<GlossaryEntry>();
        var ids = among is null ? termbase.EntryIds() : termbase.EntryIds().Where(among.Contains).ToList();
        foreach (var id in ids)
        {
            cancel.ThrowIfCancellationRequested();
            if (termbase.GetEntry(id) is not { } entry) continue;
            var langs = new List<GlossaryLanguage>();
            foreach (var (name, culture) in languages)
            {
                if (entry.Language(name) is not { } lg) continue;
                var terms = new List<GlossaryTerm>();
                foreach (var tg in lg.Terms)
                {
                    var text = tg.Text.Trim();
                    if (text.Length == 0) continue;
                    var meaning = status is null ? null
                        : tg.Fields.FirstOrDefault(f => f.Type == status)?.Value is { Length: > 0 } v ? DataCategories.ToPicklist(DataCategories.AdministrativeStatus, v) : null;
                    var forbidden = meaning is "deprecatedTerm-admn-sts" or "supersededTerm-admn-sts";
                    if (forbidden && layout.Forbidden == GlossaryForbidden.Leave) continue;
                    terms.Add(new GlossaryTerm(text, forbidden && layout.Forbidden == GlossaryForbidden.Mark, Values(tg.Fields, GlossaryFieldLevel.Term), Pictures(tg.Fields, GlossaryFieldLevel.Term)));
                }
                if (terms.Count == 0) continue;
                langs.Add(new GlossaryLanguage(name, culture, terms, Values(lg.Fields, GlossaryFieldLevel.Language), Pictures(lg.Fields, GlossaryFieldLevel.Language)));
            }
            if (langs.Count == 0) continue;
            var heading = langs.FirstOrDefault(l => l.Name == sort)?.Terms[0].Text;
            heading ??= langs[0].Terms[0].Text;
            entries.Add(new GlossaryEntry(id, heading, Letter(heading, sortCulture),
                Values(entry.Fields, GlossaryFieldLevel.Entry), Pictures(entry.Fields, GlossaryFieldLevel.Entry), langs));
        }
        var compare = sortCulture.CompareInfo;
        var ordered = entries
            .OrderBy(e => e.Heading, Comparer<string>.Create((a, b) => compare.Compare(a, b, CompareOptions.IgnoreCase)))
            .ThenBy(e => e.Id);
        var list = most is { } m ? ordered.Take(m).ToList() : ordered.ToList();
        var columns = fields.Where(f => !IsPicture(f.Name)).Select(Column).Distinct().ToList();
        return new GlossaryContent(languages, sort, columns, list);
    }

    /// <summary>The letter a heading files under: its first letter in capitals without accents, or # for none.</summary>
    public static string Letter(string text, CultureInfo culture)
    {
        var first = text.TrimStart().FirstOrDefault(char.IsLetterOrDigit);
        if (first == default || !char.IsLetter(first)) return "#";
        var letter = first.ToString().Normalize(System.Text.NormalizationForm.FormD)[0].ToString();
        return culture.TextInfo.ToUpper(letter);
    }

    /// <summary>An entry's values for a table column: those of the fields with that label (or name) anywhere in the entry, joined.</summary>
    public static string Column(GlossaryEntry entry, string column)
    {
        var values = entry.Fields.Concat(entry.Languages.SelectMany(l => l.Fields.Concat(l.Terms.SelectMany(t => t.Fields))))
            .Where(f => f.Column == column).Select(f => f.Value).Distinct();
        return string.Join("; ", values);
    }
}
