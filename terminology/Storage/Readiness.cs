using System.Globalization;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search.Stemming;

namespace Vocabula.Terminology.Storage;

/// <summary>
/// What the readiness check finds (#62): what translation services applying a termbase with an AI model read besides
/// the term pairs.  The interface words each one from its code (Rdy_&lt;code&gt; in the application's resources) and
/// values.
/// </summary>
public enum ReadinessKind
{
    /// <summary>The termbase has no status field.</summary>
    NoStatusField,
    /// <summary>A term has no status.</summary>
    NoStatus,
    /// <summary>A term's status isn't one of the status field's picklist values.  {0} the value.</summary>
    StatusNotInPicklist,
    /// <summary>A term's status (a text field) isn't one that says preferred, admitted, deprecated or superseded.  {0} the value.</summary>
    StatusNotRecognised,
    /// <summary>The termbase has no definition field.</summary>
    NoDefinitionField,
    /// <summary>A preferred term's entry has no definition.</summary>
    ApprovedNoDefinition,
    /// <summary>A term is in more than one entry and nothing (definition, subject) tells those entries apart.</summary>
    SameTermNothingApart,
    /// <summary>A language of an entry has several terms and their status doesn't say which to use.  {0} the terms.</summary>
    VariantsNotMarked,
    /// <summary>A term looks like an inflected form of another term in its language.  {0} the other term.</summary>
    InflectedForm,
    /// <summary>A language's code has no country or region.  {0} the code.</summary>
    LanguageNoRegion,
}

/// <summary>
/// One finding: its kind, the language and term where it applies (null for the termbase as a whole), the entries it
/// is about (empty for the termbase as a whole) and the values its message needs.
/// </summary>
public sealed record ReadinessFinding(ReadinessKind Kind, string? Language, string? Term, IReadOnlyList<int> Entries, params string[] Values)
{
    /// <summary>
    /// Whether a later check still finds this (#91): a finding of the same kind and language, about at least one of the
    /// same entries (or, for the termbase as a whole, about none), and for the same term, except for variants, which
    /// are about a language of an entry whatever its first term now is.
    /// </summary>
    public bool StillIn(IEnumerable<ReadinessFinding> later) => later.Any(f =>
        f.Kind == Kind
        && string.Equals(f.Language, Language, StringComparison.OrdinalIgnoreCase)
        && (Kind == ReadinessKind.VariantsNotMarked || string.Equals(f.Term, Term, StringComparison.OrdinalIgnoreCase))
        && (Entries.Count == 0 ? f.Entries.Count == 0 : f.Entries.Intersect(Entries).Any()));
}

/// <summary>
/// The readiness check's result: the fields it took as status, definition and subject (null for none), the findings
/// in the order of <see cref="ReadinessKind"/>, and how many entries it read.
/// </summary>
public sealed record ReadinessReport(string? StatusField, string? DefinitionField, string? SubjectField, IReadOnlyList<ReadinessFinding> Findings, int Entries);

public sealed partial class TtbTermbase
{
    /// <summary>Endings an inflected form adds to its base form, on the last word (printer, printers).</summary>
    private const int InflectionLength = 2;

    /// <summary>
    /// Checks a termbase is ready for AI translation (#62): terms without a status or with one the termbase doesn't
    /// have, preferred terms without a definition, terms in more than one entry with nothing to tell the entries apart,
    /// variants whose status doesn't say which to use, terms that look like inflected forms (by the language's stemmer),
    /// and languages without a country or region.  Fields are taken as status, definition and subject by their names
    /// (<see cref="DataCategories"/>).  With <paramref name="among"/>, only those entries are checked (a filter's).
    /// </summary>
    public ReadinessReport CheckReadiness(IReadOnlySet<int>? among = null, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var definition = Definition;
        string? FieldOf(DataCategory category) => definition.Fields.FirstOrDefault(f => DataCategories.OfField(f.Name) == category)?.Name;
        var statusField = FieldOf(DataCategories.AdministrativeStatus);
        var definitionField = FieldOf(DataCategories.Definition);
        var subjectField = FieldOf(DataCategories.SubjectField);
        var picklist = statusField is not null && definition.Field(statusField) is { Type: FieldType.Picklist, Picklist.Count: > 0 } f
            ? f.Picklist.ToHashSet(StringComparer.Ordinal) : null;

        var findings = new List<ReadinessFinding>();
        foreach (var index in _indexes)
        {
            var culture = MultiTermLocales.ToCulture(index.Locale);
            if (culture is null || culture.IsNeutralCulture) findings.Add(new(ReadinessKind.LanguageNoRegion, index.Name, null, [], index.Locale));
        }
        if (statusField is null) findings.Add(new(ReadinessKind.NoStatusField, null, null, []));
        if (definitionField is null) findings.Add(new(ReadinessKind.NoDefinitionField, null, null, []));

        // Each entry once, a page at a time.
        int total;
        lock (_gate) total = (int)Scalar<long>(_connection, "SELECT COUNT(*) FROM mtConcepts");
        var read = 0;
        var after = 0;
        // What tells each entry apart in each language (its definitions and subjects), for terms in several entries.
        var apart = new Dictionary<(int Entry, string Language), string>();
        // Each language's terms, for inflected forms: the term, its entry.
        var terms = new Dictionary<string, List<(string Text, int Entry)>>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            List<(int Id, string Text)> page;
            lock (_gate)
                page = Query(_connection, "SELECT ConceptId, Text FROM mtConcepts WHERE ConceptId > $a ORDER BY ConceptId LIMIT 500",
                    r => (r.GetInt32(0), r.GetString(1)), ("$a", after)).ToList();
            if (page.Count == 0) break;
            after = page[^1].Id;
            foreach (var (id, text) in page)
            {
                read++;
                if (among is not null && !among.Contains(id)) continue;
                var entry = Entry.FromStored(text);
                CheckEntry(entry, id);
            }
            progress?.Report(0.8 * read / Math.Max(1, total));
        }

        void CheckEntry(Entry entry, int id)
        {
            static IEnumerable<string> Values(IEnumerable<Field> fields, string? name) =>
                name is null ? [] : fields.Where(f => f.Type == name).Select(f => f.Value.Trim()).Where(v => v.Length > 0);
            var entryDefinitions = Values(entry.Fields, definitionField).ToList();
            var entrySubjects = Values(entry.Fields, subjectField).ToList();
            foreach (var lg in entry.Languages)
            {
                var language = lg.IndexName;
                var languageDefinitions = Values(lg.Fields, definitionField).ToList();
                var meanings = new List<string?>();
                var termDefinitions = new List<string>();
                foreach (var tg in lg.Terms)
                {
                    var term = tg.Text.Trim();
                    if (term.Length == 0) continue;
                    if (!terms.TryGetValue(language, out var list)) terms[language] = list = [];
                    list.Add((term, id));
                    termDefinitions.AddRange(Values(tg.Fields, definitionField));
                    if (statusField is null) continue;
                    var status = Values(tg.Fields, statusField).FirstOrDefault();
                    string? meaning = null;
                    if (status is null) findings.Add(new(ReadinessKind.NoStatus, language, term, [id]));
                    else if (picklist is not null && !picklist.Contains(status)) findings.Add(new(ReadinessKind.StatusNotInPicklist, language, term, [id], status));
                    else if ((meaning = DataCategories.ToPicklist(DataCategories.AdministrativeStatus, status)) is null && picklist is null)
                        findings.Add(new(ReadinessKind.StatusNotRecognised, language, term, [id], status));
                    meanings.Add(meaning);
                    if (definitionField is not null && meaning == "preferredTerm-admn-sts"
                        && entryDefinitions.Count + languageDefinitions.Count + Values(tg.Fields, definitionField).Count() == 0)
                        findings.Add(new(ReadinessKind.ApprovedNoDefinition, language, term, [id]));
                }
                // Several terms whose status doesn't tell them apart: all the same (all approved, or none marked).
                if (statusField is not null && meanings.Count > 1 && meanings.Distinct().Count() == 1)
                    findings.Add(new(ReadinessKind.VariantsNotMarked, language, lg.Terms.First().Text.Trim(), [id],
                        string.Join(", ", lg.Terms.Select(t => t.Text.Trim()).Where(t => t.Length > 0))));
                apart[(id, language)] = string.Join("\u001f", entryDefinitions.Concat(languageDefinitions).Concat(termDefinitions).Concat(entrySubjects)
                    .Select(v => v.ToLowerInvariant()).Order(StringComparer.Ordinal));
            }
        }

        // Terms in several entries with nothing to tell them apart: two or more of the entries alike.
        cancel.ThrowIfCancellationRequested();
        foreach (var group in FindDuplicates(null, DuplicateMatch.IgnoringCase, cancel: cancel, among: among))
        {
            var alike = group.Entries
                .GroupBy(e => apart.GetValueOrDefault((e, group.Language), ""), StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .SelectMany(g => g)
                .Order()
                .ToList();
            if (alike.Count > 1) findings.Add(new(ReadinessKind.SameTermNothingApart, group.Language, group.Term, alike));
        }
        progress?.Report(0.9);

        // Inflected forms: a term whose last word is another term's plus a short ending with the same stem.
        foreach (var (language, list) in terms)
        {
            cancel.ThrowIfCancellationRequested();
            var index = _indexes.FirstOrDefault(i => string.Equals(i.Name, language, StringComparison.OrdinalIgnoreCase));
            var culture = index is null ? null : MultiTermLocales.ToCulture(index.Locale);
            if (culture is null || Stemmers.For(culture) is not { } stemmer) continue;
            var lower = culture.TextInfo;
            var byText = list.GroupBy(t => lower.ToLower(t.Text), StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (Text: g.First().Text, Entries: g.Select(t => t.Entry).Distinct().Order().ToList()), StringComparer.Ordinal);
            foreach (var (text, (shown, entries)) in byText)
            {
                var cut = text.LastIndexOf(' ') + 1;
                var word = text[cut..];
                for (var n = 1; n <= InflectionLength && n < word.Length - 1; n++)
                {
                    var baseText = text[..^n];
                    if (!byText.TryGetValue(baseText, out var found)) continue;
                    var baseWord = baseText[cut..];
                    if (!char.IsLetter(baseWord[^1]) || stemmer.Stem(word) != stemmer.Stem(baseWord)) continue;
                    findings.Add(new(ReadinessKind.InflectedForm, language, shown, entries.Concat(found.Entries).Distinct().ToList(), found.Text));
                    break;
                }
            }
        }
        progress?.Report(1);

        var ordered = findings
            .OrderBy(f => f.Kind)
            .ThenBy(f => f.Language ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Term ?? "", StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new ReadinessReport(statusField, definitionField, subjectField, ordered, among?.Count ?? total);
    }
}
