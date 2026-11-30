using System.Globalization;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Exchange;

/// <summary>What a row of the field list is (#83): a language, or a field at the entry, index (language) or term level, or inside the field before it.</summary>
public enum FieldKind
{
    Language,
    EntryField,
    IndexField,
    TermField,
    SubField,
}

/// <summary>
/// A row of the field list (#83): a name exactly as it is in the files (a column heading, a language's name, a field's
/// name), what it is, its content type and picklist values, for a language the language it stands for (a code, neutral
/// such as <c>en</c> or regional such as <c>en-GB</c>), and whether it is ignored.
/// </summary>
public sealed class FieldListRow
{
    public string Name { get; set; } = "";
    public FieldKind Kind { get; set; } = FieldKind.TermField;
    public FieldType Content { get; set; } = FieldType.Text;
    public List<string> Picklist { get; set; } = [];
    public string Language { get; set; } = "";
    public bool Ignore { get; set; }

    public FieldListRow Copy() => new() { Name = Name, Kind = Kind, Content = Content, Picklist = [.. Picklist], Language = Language, Ignore = Ignore };
}

/// <summary>A language found in the files to convert (#83): its name, code, and how many entries have it.</summary>
public sealed record FoundLanguage(string Name, string Locale, int Entries);

/// <summary>
/// A field found in the files to convert (#83): its name and kind, how many entries use it, a few of its values, the type
/// it looks like (or has, in a termbase) and its values when it looks like a picklist.
/// </summary>
public sealed record FoundField(string Name, FieldKind Kind, int Entries, IReadOnlyList<string> Examples, FieldType Type, IReadOnlyList<string> Values);

/// <summary>
/// What the files to convert hold (#83), languages and fields in the order first met; <see cref="Partial"/> when a large
/// termbase was read only in part.
/// </summary>
public sealed record ConvertSurvey(IReadOnlyList<FoundLanguage> Languages, IReadOnlyList<FoundField> Fields, bool Partial = false);

/// <summary>
/// The field list (#83, TDD 9.19), as Glossary Converter keeps one: what each language and field of a glossary is, by
/// the name it has in the files, so the same list reads a file and writes one, and a round trip needs nothing reversed.
/// Kept with a preset.  Reading, a name in the list takes its kind, language and content, and ignored ones are left
/// out; writing a spreadsheet, columns follow the list's order.  Names are never changed.
/// </summary>
public sealed class FieldList
{
    public List<FieldListRow> Rows { get; set; } = [];

    public bool IsEmpty => Rows.Count == 0;

    public FieldList Copy() => new() { Rows = Rows.Select(r => r.Copy()).ToList() };

    /// <summary>A language row by name, ignoring case.</summary>
    public FieldListRow? LanguageRow(string name) =>
        Rows.FirstOrDefault(r => r.Kind == FieldKind.Language && string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>A field row by name (the first, whatever its level).</summary>
    public FieldListRow? FieldRow(string name) =>
        Rows.FirstOrDefault(r => r.Kind != FieldKind.Language && string.Equals(r.Name, name, StringComparison.Ordinal));

    /// <summary>
    /// Adds what a survey found that the list doesn't have yet: languages with their codes, fields with the kind, content
    /// and picklist values they look like.  Rows already in the list keep their settings.  Returns how many were added.
    /// </summary>
    public int AddFound(ConvertSurvey survey)
    {
        var added = 0;
        foreach (var l in survey.Languages.Where(l => LanguageRow(l.Name) is null))
        {
            Rows.Add(new FieldListRow { Name = l.Name, Kind = FieldKind.Language, Language = l.Locale });
            added++;
        }
        foreach (var f in survey.Fields.Where(f => FieldRow(f.Name) is null))
        {
            Rows.Add(new FieldListRow { Name = f.Name, Kind = f.Kind, Content = f.Type, Picklist = f.Type == FieldType.Picklist ? [.. f.Values] : [] });
            added++;
        }
        return added;
    }

    /// <summary>
    /// The list as a termbase definition, for reading spreadsheets and other files by it: its languages (by name, with
    /// their codes) and fields (content and picklist values) at their levels, sub-fields inside the field before them.
    /// Ignored rows are left out.
    /// </summary>
    public TermbaseDefinition Definition()
    {
        var definition = new TermbaseDefinition { Name = "Field list" };
        StructureNode? last = null;
        foreach (var row in Rows.Where(r => !r.Ignore))
        {
            if (row.Kind == FieldKind.Language)
            {
                if (definition.Index(row.Name) is null) definition.Languages.Add(new IndexDefinition(row.Name, row.Language.Length > 0 ? row.Language : row.Name));
                continue;
            }
            if (definition.Field(row.Name) is null)
            {
                var field = new FieldDefinition { Name = row.Name, Type = row.Content };
                if (row.Content == FieldType.Picklist) field.Picklist.AddRange(row.Picklist);
                definition.Fields.Add(field);
            }
            var node = new StructureNode { Name = row.Name, Level = StructureLevel.Field, Multiple = true };
            var parent = row.Kind switch
            {
                FieldKind.EntryField => definition.Structure,
                FieldKind.IndexField => definition.IndexLevel!,
                FieldKind.TermField => definition.TermLevel!,
                _ => last,
            };
            if (parent is null) continue;
            if (row.Kind == FieldKind.EntryField) parent.Children.Insert(parent.Children.IndexOf(definition.IndexLevel!), node);
            else if (row.Kind == FieldKind.IndexField) parent.Children.Insert(parent.Children.IndexOf(definition.TermLevel!), node);
            else parent.Children.Add(node);
            if (row.Kind != FieldKind.SubField) last = node;
        }
        return definition;
    }

    /// <summary>
    /// Applies the list to an entry read from a file: ignored languages and fields left out, a language given its code,
    /// a field at another level than the list's moved there (up once, a value already there not repeated; down to each
    /// language or term).  Names don't change.  Returns whether the entry changed.
    /// </summary>
    public bool Apply(Entry entry)
    {
        if (IsEmpty) return false;
        var changed = false;
        foreach (var language in entry.Languages.ToList())
        {
            if (LanguageRow(language.IndexName) is not { } row) continue;
            if (row.Ignore) { language.Remove(); changed = true; continue; }
            if (row.Language.Length > 0 && !string.Equals(language.Locale, row.Language, StringComparison.OrdinalIgnoreCase)
                && language.Xml.Element("language") is { } element)
            {
                element.SetAttributeValue("lang", row.Language);
                changed = true;
            }
        }
        var moves = new List<(XElement Group, FieldKind To, XElement From)>();
        void Visit(XElement level, FieldKind at)
        {
            foreach (var group in level.Elements("descripGrp").ToList())
            {
                var type = (string?)group.Element("descrip")?.Attribute("type") ?? "";
                if (FieldRow(type) is not { } row) continue;
                if (row.Ignore) { group.Remove(); changed = true; continue; }
                if (row.Kind is FieldKind.EntryField or FieldKind.IndexField or FieldKind.TermField && row.Kind != at) moves.Add((group, row.Kind, level));
            }
        }
        Visit(entry.Xml, FieldKind.EntryField);
        foreach (var language in entry.Languages)
        {
            Visit(language.Xml, FieldKind.IndexField);
            foreach (var term in language.Terms) Visit(term.Xml, FieldKind.TermField);
        }
        foreach (var (group, to, from) in moves) Move(entry, group, to, from);
        return changed || moves.Count > 0;
    }

    /// <summary>A field moved to another level: up once (a value already there isn't repeated), down to each language or term.</summary>
    private static void Move(Entry entry, XElement group, FieldKind to, XElement from)
    {
        group.Remove();
        var targets = to switch
        {
            FieldKind.EntryField => [entry.Xml],
            FieldKind.IndexField => from.Name.LocalName == "termGrp" ? [from.Parent!] : entry.Xml.Elements("languageGrp").ToList(),
            _ => from.Name.LocalName == "languageGrp" ? from.Elements("termGrp").ToList() : entry.Xml.Elements("languageGrp").SelectMany(l => l.Elements("termGrp")).ToList(),
        };
        var value = group.Element("descrip")!.ToString(SaveOptions.DisableFormatting);
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (target.Elements("descripGrp").Any(g => g.Element("descrip")?.ToString(SaveOptions.DisableFormatting) == value)) continue;
            // The first target takes the field itself, so a picture attached to it stays with it.
            var copy = i == 0 ? group : new XElement(group);
            var before = target.Name.LocalName switch
            {
                "conceptGrp" => target.Element("languageGrp"),
                "languageGrp" => target.Element("termGrp"),
                _ => null,
            };
            if (target.Elements("descripGrp").LastOrDefault() is { } last) last.AddAfterSelf(copy);
            else if (before is not null) before.AddBeforeSelf(copy);
            else target.Add(copy);
        }
    }

    /// <summary>
    /// The list's content types and picklist values on a definition made from entries; a picklist without values in the
    /// list takes those the entries hold.  Fields the list doesn't name keep their type in <paramref name="original"/>
    /// (the termbase they came from), when there is one.
    /// </summary>
    public void ApplyTypes(TermbaseDefinition definition, IReadOnlyList<Entry> entries, TermbaseDefinition? original = null)
    {
        foreach (var field in definition.Fields)
        {
            if (field.Type == FieldType.Multimedia) continue;
            if (FieldRow(field.Name) is { } row)
            {
                field.Type = row.Content;
                field.Picklist.Clear();
                if (row.Content == FieldType.Picklist) field.Picklist.AddRange(row.Picklist);
            }
            else if (original?.Field(field.Name) is { } source)
            {
                field.Type = source.Type;
                field.Picklist.Clear();
                field.Picklist.AddRange(source.Picklist);
            }
            if (field.Type != FieldType.Picklist) continue;
            foreach (var value in Values(entries, field.Name))
                if (!field.Picklist.Contains(value, StringComparer.Ordinal)) field.Picklist.Add(value);
        }
    }

    /// <summary>The fields the list says hold pictures (Media), not ignored.</summary>
    public IReadOnlySet<string> MediaFields =>
        Rows.Where(r => !r.Ignore && r.Kind != FieldKind.Language && r.Content == FieldType.Multimedia).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>The order of a spreadsheet's field columns: each field ranked by its row, keyed as <see cref="Spreadsheet.FieldOrder"/> keys them.</summary>
    public Dictionary<string, int> ColumnOrder()
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < Rows.Count; i++)
        {
            var kind = Rows[i].Kind switch
            {
                FieldKind.EntryField => ColumnKind.EntryField,
                FieldKind.IndexField => ColumnKind.LanguageField,
                FieldKind.TermField => ColumnKind.TermField,
                _ => (ColumnKind?)null,
            };
            if (kind is { } k) order.TryAdd(k + "\t" + Rows[i].Name, i);
        }
        return order;
    }

    /// <summary>The languages in the list's order, not ignored: a spreadsheet's language columns.</summary>
    public IReadOnlyList<string> LanguageOrder => Rows.Where(r => r.Kind == FieldKind.Language && !r.Ignore).Select(r => r.Name).ToList();

    private static IEnumerable<string> Values(IEnumerable<Entry> entries, string field) =>
        entries.SelectMany(e => e.Xml.Descendants("descrip"))
            .Where(d => (string?)d.Attribute("type") == field)
            .Select(d => d.Value.Trim())
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.Ordinal);

    // ---- surveying ----

    /// <summary>
    /// What entries hold, to fill the list: languages and fields in the order first met, with their kinds, how many entries
    /// use them, up to three values, and the type they look like; a termbase's own types win (<paramref name="definition"/>),
    /// and fields named in <paramref name="pictures"/> are Media.
    /// </summary>
    public static ConvertSurvey Survey(IEnumerable<Entry> entries, TermbaseDefinition? definition = null, IReadOnlySet<string>? pictures = null)
    {
        var languages = new List<(string Name, string Locale, HashSet<int> Entries)>();
        var fields = new List<(string Name, FieldKind Kind, HashSet<int> Entries, List<string> Values, int[] Uses)>();
        var n = 0;
        foreach (var entry in entries)
        {
            n++;
            void Note(IEnumerable<Field> list, FieldKind kind, bool sub = false)
            {
                foreach (var f in list)
                {
                    var k = sub ? FieldKind.SubField : kind;
                    var at = fields.FindIndex(x => x.Name == f.Type);
                    if (at < 0) { fields.Add((f.Type, k, [], [], [0])); at = fields.Count - 1; }
                    fields[at].Entries.Add(n);
                    var value = f.Value.Trim();
                    if (value.Length > 0)
                    {
                        fields[at].Uses[0]++;
                        if (fields[at].Values.Count < 200 && !fields[at].Values.Contains(value)) fields[at].Values.Add(value);
                    }
                    Note(f.SubFields, kind, sub: true);
                }
            }
            Note(entry.Fields, FieldKind.EntryField);
            foreach (var language in entry.Languages)
            {
                var at = languages.FindIndex(l => string.Equals(l.Name, language.IndexName, StringComparison.OrdinalIgnoreCase));
                if (at < 0) { languages.Add((language.IndexName, language.Locale, [])); at = languages.Count - 1; }
                languages[at].Entries.Add(n);
                Note(language.Fields, FieldKind.IndexField);
                foreach (var term in language.Terms) Note(term.Fields, FieldKind.TermField);
            }
        }
        return new ConvertSurvey(
            languages.Select(l => new FoundLanguage(l.Name, l.Locale, l.Entries.Count)).ToList(),
            fields.Select(f =>
            {
                var own = definition?.Field(f.Name);
                var type = own?.Type is { } t and not FieldType.Undefined ? t
                    : pictures?.Contains(f.Name) == true ? FieldType.Multimedia
                    : Guess(f.Values, f.Uses[0]);
                IReadOnlyList<string> values = type != FieldType.Picklist ? [] : own?.Picklist is { Count: > 0 } p ? p.ToList() : f.Values.ToList();
                return new FoundField(f.Name, f.Kind, f.Entries.Count, f.Values.Take(3).ToList(), type, values);
            }).ToList());
    }

    /// <summary>
    /// The type values look like: yes/no, number, date, a picklist (at most twelve short values, each used twice or more on
    /// average over <paramref name="uses"/>), or text.
    /// </summary>
    internal static FieldType Guess(IReadOnlyList<string> values, int uses)
    {
        if (values.Count == 0) return FieldType.Text;
        if (values.All(v => v is "√" or "Yes" or "No" or "yes" or "no" or "True" or "False" or "true" or "false")) return FieldType.Boolean;
        if (values.All(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _))) return FieldType.Number;
        if (values.All(v => FieldValues.TryParseDate(v, out _))) return FieldType.Date;
        if (values.Count <= 12 && uses >= values.Count * 2 && values.All(v => v.Length <= 40)) return FieldType.Picklist;
        return FieldType.Text;
    }

    /// <summary>Several surveys as one: languages and fields merged by name, their counts added.</summary>
    public static ConvertSurvey Combine(IEnumerable<ConvertSurvey> surveys)
    {
        var languages = new List<FoundLanguage>();
        var fields = new List<FoundField>();
        var list = surveys.ToList();
        foreach (var s in list)
        {
            foreach (var l in s.Languages)
            {
                var at = languages.FindIndex(x => string.Equals(x.Name, l.Name, StringComparison.OrdinalIgnoreCase));
                if (at < 0) languages.Add(l);
                else languages[at] = languages[at] with { Entries = languages[at].Entries + l.Entries };
            }
            foreach (var f in s.Fields)
            {
                var at = fields.FindIndex(x => x.Name == f.Name);
                if (at < 0) fields.Add(f);
                else fields[at] = fields[at] with
                {
                    Entries = fields[at].Entries + f.Entries,
                    Examples = fields[at].Examples.Concat(f.Examples).Distinct().Take(3).ToList(),
                    Values = fields[at].Values.Concat(f.Values).Distinct().ToList(),
                };
            }
        }
        return new ConvertSurvey(languages, fields, list.Any(s => s.Partial));
    }
}
