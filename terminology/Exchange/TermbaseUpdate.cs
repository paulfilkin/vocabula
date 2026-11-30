using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Exchange;

/// <summary>
/// What a file holds of each entry (#15): for a spreadsheet, the places its columns fill (terms in a language, and a
/// field at entry, language or term level); for MultiTerm XML, everything.  Updating a termbase from the file replaces
/// only these places in each entry it matches and keeps the rest (<see cref="Cover"/>), so a spreadsheet with a few
/// columns, exported and edited, changes only those columns' parts.
/// </summary>
public sealed class FileCoverage
{
    private readonly HashSet<string> _termLanguages = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _entryFields = new(StringComparer.Ordinal);
    private readonly HashSet<(string Language, string Field)> _languageFields = new(PairComparer);
    private readonly HashSet<(string Language, string Field)> _termFields = new(PairComparer);

    private static readonly IEqualityComparer<(string, string)> PairComparer = EqualityComparer<(string, string)>.Create(
        (a, b) => string.Equals(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Item2, b.Item2, StringComparison.Ordinal),
        p => HashCode.Combine(p.Item1.ToUpperInvariant(), p.Item2));

    private FileCoverage(bool all) => All = all;

    /// <summary>The file holds whole entries (MultiTerm XML): an entry it matches takes the file's.</summary>
    public bool All { get; }

    /// <summary>Whole entries.</summary>
    public static FileCoverage Everything { get; } = new(true);

    /// <summary>
    /// The places a file's entries fill (#17): the languages they have terms in and the fields they have at each level.
    /// For a file that holds part of each entry in a fixed shape, as a UTX file holds two languages.
    /// </summary>
    public static FileCoverage Found(IEnumerable<Entry> entries)
    {
        var coverage = new FileCoverage(false);
        foreach (var entry in entries)
        {
            foreach (var field in entry.Fields) coverage._entryFields.Add(field.Type);
            foreach (var language in entry.Languages)
            {
                if (language.Terms.Any()) coverage._termLanguages.Add(language.IndexName);
                foreach (var field in language.Fields) coverage._languageFields.Add((language.IndexName, field.Type));
                foreach (var field in language.Terms.SelectMany(t => t.Fields)) coverage._termFields.Add((language.IndexName, field.Type));
            }
        }
        return coverage;
    }

    /// <summary>The places a spreadsheet's columns fill; a sub-field goes with the field before it.</summary>
    public static FileCoverage Of(IReadOnlyList<SheetColumn> columns)
    {
        var coverage = new FileCoverage(false);
        foreach (var c in columns)
        {
            switch (c.Kind)
            {
                case ColumnKind.Term when c.Language is { } l: coverage._termLanguages.Add(l); break;
                case ColumnKind.EntryField when c.Field is { } f: coverage._entryFields.Add(f); break;
                case ColumnKind.LanguageField when c is { Language: { } l, Field: { } f }: coverage._languageFields.Add((l, f)); break;
                case ColumnKind.TermField when c is { Language: { } l, Field: { } f }: coverage._termFields.Add((l, f)); break;
            }
        }
        return coverage;
    }

    public bool CoversTerms(string language) => All || _termLanguages.Contains(language);
    public bool CoversEntryField(string field) => All || _entryFields.Contains(field);
    public bool CoversLanguageField(string language, string field) => All || _languageFields.Contains((language, field));
    public bool CoversTermField(string language, string field) => All || _termFields.Contains((language, field));

    /// <summary>
    /// The termbase's entry with what the file covers taken from the file's: entry fields the file has a column for,
    /// each covered language's terms (a term the termbase had keeps its fields the file doesn't cover, and its history),
    /// language fields, and term fields.  A language left with no term goes.  Number and history are the termbase's.
    /// </summary>
    public Entry Cover(Entry existing, Entry incoming, TermbaseDefinition definition)
    {
        if (All)
        {
            var whole = incoming.Clone();
            whole.Id = existing.Id;
            return whole;
        }
        var result = existing.Clone();

        // Entry fields: the covered ones replaced by the file's.
        ReplaceFields(result.Xml, incoming.Xml, CoversEntryField, () => result.Xml.Element("languageGrp"));

        var languages = result.Languages.Select(l => l.IndexName)
            .Concat(incoming.Languages.Select(l => l.IndexName))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var name in languages)
        {
            var from = incoming.Language(name);
            var to = result.Language(name);
            if (to is null)
            {
                if (from is null || !CoversTerms(name)) continue;
                to = result.AddLanguage(from.IndexName, from.Locale);
            }

            // Language fields.
            var toXml = to.Xml;
            ReplaceFields(toXml, from?.Xml, type => CoversLanguageField(name, type), () => toXml.Element("termGrp"));

            if (CoversTerms(name))
            {
                // The file's terms, in its order; one the termbase had keeps what the file doesn't cover.
                var old = to.Terms.ToList();
                foreach (var term in old) term.Remove();
                foreach (var term in from?.Terms ?? [])
                {
                    var added = new TermGroup(new XElement(term.Xml));
                    added.Xml.Descendants("transacGrp").Remove();
                    if (old.FirstOrDefault(o => o.Text == term.Text) is { } before)
                    {
                        foreach (var t in before.Transactions) Insert(added.Xml, new XElement(t.Xml), before: added.Xml.Element("descripGrp"));
                        foreach (var field in added.Fields.Where(f => !CoversTermField(name, f.Type)).ToList()) field.Remove();
                        foreach (var field in before.Fields.Where(f => !CoversTermField(name, f.Type))) added.Xml.Add(new XElement(field.Xml));
                    }
                    to.Xml.Add(added.Xml);
                }
            }
            else if (from is not null)
            {
                // Terms not covered: only the covered term fields of the terms both have.
                foreach (var term in to.Terms)
                {
                    if (from.Terms.FirstOrDefault(t => t.Text == term.Text) is not { } source) continue;
                    foreach (var field in term.Fields.Where(f => CoversTermField(name, f.Type)).ToList()) field.Remove();
                    foreach (var field in source.Fields.Where(f => CoversTermField(name, f.Type))) term.Xml.Add(new XElement(field.Xml));
                }
            }
            if (!to.Terms.Any()) to.Remove();
        }
        return result;
    }

    /// <summary>
    /// The fields of a covered type in <paramref name="target"/> replaced by those of the same type in
    /// <paramref name="source"/> (none when the source is null): left as they are when the values are the same, otherwise
    /// put where the first old one was, or before <paramref name="anchor"/> when there was none, so the entry keeps its
    /// order and an unchanged entry compares as unchanged.
    /// </summary>
    private static void ReplaceFields(XElement target, XElement? source, Func<string, bool> covered, Func<XElement?> anchor)
    {
        static string Type(XElement group) => (string?)group.Element("descrip")?.Attribute("type") ?? "";
        static string Text(XElement group) => TermbaseImport.Content(new XElement("conceptGrp", new XElement(group)));
        var types = target.Elements("descripGrp").Select(Type)
            .Concat(source?.Elements("descripGrp").Select(Type) ?? [])
            .Where(covered).Distinct(StringComparer.Ordinal).ToList();
        foreach (var type in types)
        {
            var old = target.Elements("descripGrp").Where(g => Type(g) == type).ToList();
            var fresh = source?.Elements("descripGrp").Where(g => Type(g) == type).ToList() ?? [];
            if (old.Select(Text).SequenceEqual(fresh.Select(Text))) continue;
            var at = old.FirstOrDefault();
            foreach (var group in fresh)
            {
                var copy = new XElement(group);
                if (at is not null) at.AddBeforeSelf(copy);
                else Insert(target, copy, anchor());
            }
            foreach (var group in old) group.Remove();
        }
    }

    private static void Insert(XElement parent, XElement child, XElement? before)
    {
        if (before is not null) before.AddBeforeSelf(child);
        else parent.Add(child);
    }
}

/// <summary>What kind of difference an entry has (#15).</summary>
public enum EntryDifferenceKind
{
    TermAdded,
    TermRemoved,
    FieldAdded,
    FieldRemoved,
    FieldChanged,
}

/// <summary>
/// One difference between an entry as the termbase has it and as an update would make it: a term added or removed in a
/// language, or a field added, removed or changed at entry, language (<see cref="Language"/>) or term
/// (<see cref="Language"/> and <see cref="Term"/>) level, with its values before and after.  The application words it.
/// </summary>
public sealed record EntryDifference(EntryDifferenceKind Kind, string? Language, string? Term, string? Field, string? Before, string? After);

/// <summary>
/// The differences between two versions of an entry, in reading order (#15); a term added or removed brings its fields
/// (#20).  History is left out.
/// </summary>
public static class EntryDiff
{
    public static List<EntryDifference> Between(Entry before, Entry after)
    {
        var list = new List<EntryDifference>();
        Fields(before.Fields, after.Fields, null, null, list);
        var languages = before.Languages.Select(l => l.IndexName)
            .Concat(after.Languages.Select(l => l.IndexName))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var name in languages)
        {
            var from = before.Language(name);
            var to = after.Language(name);
            Fields(from?.Fields ?? [], to?.Fields ?? [], name, null, list);
            var oldTerms = from?.Terms.ToList() ?? [];
            var newTerms = to?.Terms.ToList() ?? [];
            foreach (var term in oldTerms.Where(t => newTerms.All(n => n.Text != t.Text)))
            {
                list.Add(new EntryDifference(EntryDifferenceKind.TermRemoved, name, term.Text, null, term.Text, null));
                Fields(term.Fields, [], name, term.Text, list);
            }
            foreach (var term in newTerms)
            {
                if (oldTerms.FirstOrDefault(o => o.Text == term.Text) is { } same) Fields(same.Fields, term.Fields, name, term.Text, list);
                else
                {
                    // A new term with its fields (#20).
                    list.Add(new EntryDifference(EntryDifferenceKind.TermAdded, name, term.Text, null, null, term.Text));
                    Fields([], term.Fields, name, term.Text, list);
                }
            }
        }
        return list;
    }

    /// <summary>Fields compared by name: values that pair up in order are changed when they differ; the rest added or removed.</summary>
    private static void Fields(IEnumerable<Field> before, IEnumerable<Field> after, string? language, string? term, List<EntryDifference> list)
    {
        var oldByType = before.GroupBy(f => f.Type).ToDictionary(g => g.Key, g => g.Select(Value).ToList(), StringComparer.Ordinal);
        var newByType = after.GroupBy(f => f.Type).ToDictionary(g => g.Key, g => g.Select(Value).ToList(), StringComparer.Ordinal);
        foreach (var type in oldByType.Keys.Concat(newByType.Keys).Distinct(StringComparer.Ordinal))
        {
            var o = oldByType.GetValueOrDefault(type) ?? [];
            var n = newByType.GetValueOrDefault(type) ?? [];
            // Values in both are no difference, whatever their order.
            var removed = o.Where(v => !n.Contains(v)).ToList();
            var added = n.Where(v => !o.Contains(v)).ToList();
            var paired = Math.Min(removed.Count, added.Count);
            for (var i = 0; i < paired; i++) list.Add(new EntryDifference(EntryDifferenceKind.FieldChanged, language, term, type, removed[i], added[i]));
            foreach (var v in removed.Skip(paired)) list.Add(new EntryDifference(EntryDifferenceKind.FieldRemoved, language, term, type, v, null));
            foreach (var v in added.Skip(paired)) list.Add(new EntryDifference(EntryDifferenceKind.FieldAdded, language, term, type, null, v));
        }
    }

    /// <summary>A field's value with its sub-fields, as one string to compare and show.</summary>
    private static string Value(Field field)
    {
        var subs = field.Xml.Elements("descripGrp").Select(s => new Field(s)).ToList();
        return subs.Count == 0 ? field.Value : field.Value + " (" + string.Join("; ", subs.Select(s => $"{s.Type}: {Value(s)}")) + ")";
    }
}
