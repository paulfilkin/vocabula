using System.Globalization;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Exchange;

/// <summary>Where a TBX data category is written: the element that carries it.</summary>
public enum TbxElement
{
    Descrip,
    Admin,
    TermNote,
    Note,
}

/// <summary>The levels of an entry a TBX data category may sit at.</summary>
[Flags]
public enum TbxLevels
{
    Concept = 1,
    Language = 2,
    Term = 4,
    Any = Concept | Language | Term,
}

/// <summary>
/// A TBX data category (#17): its name, the element that carries it, the levels it may sit at, its picklist (empty for
/// free text), the name a termbase field made for it gets, and the field names that stand for it.
/// </summary>
public sealed record DataCategory(string Name, TbxElement Element, TbxLevels Levels, IReadOnlyList<string> Picklist, string FieldName, IReadOnlyList<string> Aliases);

/// <summary>
/// The TBX data categories vocabula maps termbase fields to (#17, ISO 30042 and the TBX-Basic and TBX-Min dialects):
/// a field is taken as a category by its name (Definition, Part of speech, Status, Gender…), and a value as one of the
/// category's picklist values by its meaning (Noun, Approved, Masculine…).  Fields that are none of these are written
/// as a dialect allows (<see cref="Tbx"/>).  Also the languages of glossary files: a code as the termbase's language.
/// </summary>
public static class DataCategories
{
    public static readonly DataCategory Definition = new("definition", TbxElement.Descrip, TbxLevels.Concept | TbxLevels.Language, [], "Definition", ["definition", "def", "definitions"]);
    public static readonly DataCategory Context = new("context", TbxElement.Descrip, TbxLevels.Term, [], "Context", ["context", "example", "sample", "contextsentence"]);
    public static readonly DataCategory SubjectField = new("subjectField", TbxElement.Descrip, TbxLevels.Concept, [], "Subject field", ["subjectfield", "subject", "domain", "subjectarea", "field"]);
    public static readonly DataCategory PartOfSpeech = new("partOfSpeech", TbxElement.TermNote, TbxLevels.Term, ["noun", "verb", "adjective", "adverb", "properNoun", "other"], "Part of speech", ["partofspeech", "pos", "wordclass", "grammaticalcategory"]);
    public static readonly DataCategory AdministrativeStatus = new("administrativeStatus", TbxElement.TermNote, TbxLevels.Term, ["preferredTerm-admn-sts", "admittedTerm-admn-sts", "deprecatedTerm-admn-sts", "supersededTerm-admn-sts"], "Status", ["administrativestatus", "status", "termstatus", "usagestatus", "usage"]);
    public static readonly DataCategory GrammaticalGender = new("grammaticalGender", TbxElement.TermNote, TbxLevels.Term, ["masculine", "feminine", "neuter", "other"], "Gender", ["grammaticalgender", "gender", "genus"]);
    public static readonly DataCategory TermType = new("termType", TbxElement.TermNote, TbxLevels.Term, ["fullForm", "acronym", "abbreviation", "shortForm", "variant", "phrase"], "Term type", ["termtype"]);
    public static readonly DataCategory GeographicalUsage = new("geographicalUsage", TbxElement.TermNote, TbxLevels.Term, [], "Geographical usage", ["geographicalusage", "region", "regionalusage", "geography"]);
    public static readonly DataCategory Source = new("source", TbxElement.Admin, TbxLevels.Any, [], "Source", ["source", "termsource", "reference"]);
    public static readonly DataCategory CustomerSubset = new("customerSubset", TbxElement.Admin, TbxLevels.Term, [], "Customer", ["customersubset", "customer", "client"]);
    public static readonly DataCategory ProjectSubset = new("projectSubset", TbxElement.Admin, TbxLevels.Term, [], "Project", ["projectsubset", "project"]);
    public static readonly DataCategory Note = new("note", TbxElement.Note, TbxLevels.Any, [], "Note", ["note", "notes", "comment", "comments", "remark", "remarks"]);

    public static IReadOnlyList<DataCategory> All { get; } =
        [Definition, Context, SubjectField, PartOfSpeech, AdministrativeStatus, GrammaticalGender, TermType, GeographicalUsage, Source, CustomerSubset, ProjectSubset, Note];

    /// <summary>The TBX-Basic categories.</summary>
    public static IReadOnlySet<DataCategory> Basic { get; } = new HashSet<DataCategory>
        { Definition, Context, SubjectField, PartOfSpeech, AdministrativeStatus, GrammaticalGender, TermType, GeographicalUsage, Source, CustomerSubset, ProjectSubset, Note };

    /// <summary>The TBX-Min categories.</summary>
    public static IReadOnlySet<DataCategory> Min { get; } = new HashSet<DataCategory> { SubjectField, PartOfSpeech, AdministrativeStatus, CustomerSubset };

    private static string Key(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    /// <summary>The category a field stands for, by its name; null for one that is none.</summary>
    public static DataCategory? OfField(string field)
    {
        var key = Key(field);
        return All.FirstOrDefault(c => c.Aliases.Contains(key));
    }

    /// <summary>The category of a TBX type attribute (or a DCT element's name), as written or in any case.</summary>
    public static DataCategory? OfType(string type) => All.FirstOrDefault(c => string.Equals(c.Name, type, StringComparison.OrdinalIgnoreCase));

    /// <summary>The termbase field a category goes into: the definition's field that stands for it, or the category's own field name.</summary>
    public static string FieldFor(DataCategory category, TermbaseDefinition definition) =>
        definition.Fields.FirstOrDefault(f => OfField(f.Name) == category)?.Name ?? category.FieldName;

    // What a picklist value means, by the words termbases use for it.
    private static readonly Dictionary<string, string> Meanings = new(StringComparer.Ordinal)
    {
        ["noun"] = "noun", ["n"] = "noun", ["substantive"] = "noun", ["substantiv"] = "noun",
        ["verb"] = "verb", ["v"] = "verb",
        ["adjective"] = "adjective", ["adj"] = "adjective",
        ["adverb"] = "adverb", ["adv"] = "adverb",
        ["propernoun"] = "properNoun", ["name"] = "properNoun",
        ["preferred"] = "preferredTerm-admn-sts", ["approved"] = "preferredTerm-admn-sts", ["preferredterm"] = "preferredTerm-admn-sts", ["preferredtermadmnsts"] = "preferredTerm-admn-sts",
        ["admitted"] = "admittedTerm-admn-sts", ["permitted"] = "admittedTerm-admn-sts", ["allowed"] = "admittedTerm-admn-sts", ["admittedterm"] = "admittedTerm-admn-sts", ["admittedtermadmnsts"] = "admittedTerm-admn-sts",
        ["deprecated"] = "deprecatedTerm-admn-sts", ["forbidden"] = "deprecatedTerm-admn-sts", ["rejected"] = "deprecatedTerm-admn-sts", ["notallowed"] = "deprecatedTerm-admn-sts", ["deprecatedterm"] = "deprecatedTerm-admn-sts", ["deprecatedtermadmnsts"] = "deprecatedTerm-admn-sts",
        ["superseded"] = "supersededTerm-admn-sts", ["obsolete"] = "supersededTerm-admn-sts", ["supersededterm"] = "supersededTerm-admn-sts", ["supersededtermadmnsts"] = "supersededTerm-admn-sts",
        ["masculine"] = "masculine", ["m"] = "masculine", ["masc"] = "masculine",
        ["feminine"] = "feminine", ["f"] = "feminine", ["fem"] = "feminine",
        ["neuter"] = "neuter", ["neutral"] = "neuter", ["neut"] = "neuter",
        ["fullform"] = "fullForm", ["acronym"] = "acronym", ["abbreviation"] = "abbreviation", ["abbr"] = "abbreviation",
        ["shortform"] = "shortForm", ["variant"] = "variant", ["phrase"] = "phrase",
        ["other"] = "other",
    };

    /// <summary>A field's value as one of the category's picklist values, by its meaning; null when it is none of them (or the category has no picklist).</summary>
    public static string? ToPicklist(DataCategory category, string value)
    {
        if (category.Picklist.Count == 0) return null;
        var exact = category.Picklist.FirstOrDefault(p => string.Equals(p, value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        return Meanings.TryGetValue(Key(value), out var meant) && category.Picklist.Contains(meant) ? meant : null;
    }

    /// <summary>
    /// A TBX picklist value as the termbase field holds it: the field's own picklist value with the same meaning (so
    /// preferredTerm-admn-sts comes back as Approved where that is the field's word), or the value as it is.
    /// </summary>
    public static string FromPicklist(DataCategory category, string value, TermbaseDefinition definition, string field)
    {
        if (category.Picklist.Count == 0 || definition.Field(field) is not { Type: FieldType.Picklist } f || f.Picklist.Count == 0) return value;
        var same = f.Picklist.FirstOrDefault(p => string.Equals(p, value, StringComparison.OrdinalIgnoreCase))
            ?? f.Picklist.FirstOrDefault(p => ToPicklist(category, p) is { } meant && string.Equals(meant, value, StringComparison.OrdinalIgnoreCase));
        return same ?? value;
    }

    // ---- languages ----

    /// <summary>A language code as glossary files write it (en-GB), from a termbase index's locale.</summary>
    public static string CodeOf(string locale) => MultiTermLocales.ToCulture(locale)?.Name is { Length: > 0 } name ? name : locale;

    /// <summary>The entry's language for a code in a file: the termbase's language of that code or language, or one named by the code.</summary>
    public static LanguageGroup LanguageFor(Entry entry, string code, TermbaseDefinition definition)
    {
        var name = Spreadsheet.LanguageOf(code, definition) ?? code;
        if (entry.Language(name) is { } existing) return existing;
        var locale = definition.Index(name)?.Locale
            ?? (MultiTermLocales.ToCulture(code) is { } culture ? MultiTermLocales.ToCode(culture) : code.ToUpperInvariant());
        return entry.AddLanguage(name, locale);
    }

    /// <summary>A history date as glossary files write it.</summary>
    public static string Date(DateTime date) => date.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    public static DateTime? ParseDate(string? text) =>
        text is not null && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? d : null;
}
