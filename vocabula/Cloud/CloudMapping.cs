using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;

namespace Vocabula.Cloud;

/// <summary>
/// Between a cloud termbase and a .ttb (TDD 13.2): definitions, entries and values.  A cloud termbase has languages and
/// flat fields of five types at entry, language and term level; a .ttb also has whole-number fields, multimedia fields,
/// fields inside fields and links.  Agreed for #17: sub-fields are flattened to their field's level on upload;
/// multimedia fields and links are left out on upload; a double field downloads as Number when all its values are
/// whole and as Text otherwise; a term's own status downloads into a "Trados Cloud status" field, which uploads back.
/// No interface text: what an upload or download changes is counted for the interface to word.
/// </summary>
public static class CloudMapping
{
    /// <summary>The term-level field a term's cloud status (<c>systemStatus</c>) goes into in a .ttb.</summary>
    public const string StatusField = "Trados Cloud status";

    /// <summary>How the cloud's MultiTerm XML writes a term's own status.</summary>
    public const string SystemStatus = "SYSTEM TermStatus";

    /// <summary>The cloud's level for a MultiTerm XML element: conceptGrp, languageGrp or termGrp.</summary>
    public static string LevelOf(XElement group) => group.Name.LocalName switch
    {
        "languageGrp" => "language",
        "termGrp" => "term",
        _ => "entry",
    };

    // ---- Values ----

    /// <summary>A cloud value as a .ttb holds it: dates as yyyy-MM-dd-HH:mm:ss, true as √; null drops it (false).</summary>
    public static string? ToTtbValue(FieldType type, string value) => type switch
    {
        FieldType.Boolean => string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase) ? FieldValues.BooleanTrue : null,
        FieldType.Date when FieldValues.TryParseDate(value, out var date) => FieldValues.FormatDate(date, date),
        _ => value,
    };

    /// <summary>A .ttb value as the cloud takes it: dates only as yyyy-MM-dd HH:mm:ss, booleans true or false.</summary>
    public static string ToCloudValue(FieldType type, string value) => type switch
    {
        FieldType.Boolean => FieldValues.IsTrue(value) ? "true" : "false",
        FieldType.Date when FieldValues.TryParseDate(value, out var date) => date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        _ => value,
    };

    /// <summary>The cloud's language code for a .ttb language (en-GB, fr), or null when Windows doesn't know it.</summary>
    public static string? CloudCode(IndexDefinition language) => MultiTermLocales.ToCulture(language.Locale)?.Name;

    /// <summary>A .ttb language for a cloud one: named with its English name, coded as MultiTerm codes it.</summary>
    public static IndexDefinition TtbLanguage(CloudLanguage language)
    {
        var culture = MultiTermLocales.ToCulture(language.Code);
        var name = language.EnglishName.Length > 0 ? language.EnglishName : culture?.EnglishName ?? language.Code;
        return new IndexDefinition(name, culture is null ? language.Code.ToUpperInvariant() : MultiTermLocales.ToCode(culture));
    }

    /// <summary>The conceptGrp elements of a MultiTerm XML file, one at a time (<see cref="MultiTermXml.ReadConcepts"/>).</summary>
    public static IEnumerable<XElement> ReadConcepts(string path) => MultiTermXml.ReadConcepts(path);

    // ---- Download: a cloud termbase into a .ttb ----

    /// <summary>
    /// The .ttb definition for a cloud termbase and its exported entries (read once here, for the double fields).  Fields
    /// with one name at several levels become one field when they have one type; a field whose name another type at
    /// another level has too is named "Name (level)".
    /// </summary>
    public static CloudDownload ForDownload(CloudTermbase termbase, IEnumerable<XElement> concepts)
    {
        // Which double fields hold a value that isn't whole, by level and name.
        var doubles = termbase.Fields.Where(f => f.DataType == "double").Select(f => (f.Level, f.Name)).ToHashSet();
        var fractional = new HashSet<(string, string)>();
        if (doubles.Count > 0)
            foreach (var concept in concepts)
                foreach (var d in concept.DescendantsAndSelf("descripGrp").Select(g => g.Element("descrip")).OfType<XElement>())
                {
                    var key = (LevelOf(d.Parent!.Parent!), (string?)d.Attribute("type") ?? "");
                    if (doubles.Contains(key) && !IsWhole(d.Value)) fractional.Add(key);
                }

        var definition = new TermbaseDefinition { Name = termbase.Name, Description = termbase.Description, Copyright = termbase.Copyright };
        foreach (var language in termbase.Languages)
        {
            var ttb = TtbLanguage(language);
            if (definition.Index(ttb.Name) is null) definition.Languages.Add(ttb);
        }

        var download = new CloudDownload(definition);
        var types = termbase.Fields.Select(f => (Field: f, Type: f.DataType switch
        {
            "picklist" => FieldType.Picklist,
            "date" => FieldType.Date,
            "boolean" => FieldType.Boolean,
            "double" => fractional.Contains((f.Level, f.Name)) ? FieldType.Text : FieldType.Number,
            _ => FieldType.Text,
        })).ToList();
        foreach (var (field, type) in types)
        {
            if (type == FieldType.Text && field.DataType == "double") download.NumbersAsText.Add($"{field.Name} ({field.Level})");
            var name = field.Name;
            // One name, another type at another level: this one is named with its level.
            if (types.Any(t => t.Field.Name == field.Name && t.Type != type && Rank(t.Field.Level) < Rank(field.Level)))
            {
                name = $"{field.Name} ({field.Level})";
                download.Renamed[(field.Level, field.Name)] = name;
            }
            var fd = definition.Field(name);
            if (fd is null)
            {
                fd = new FieldDefinition { Name = name, Type = type };
                definition.Fields.Add(fd);
            }
            foreach (var value in field.Picklist.Where(v => !fd.Picklist.Contains(v)))
                fd.Picklist.Add(value);
            download.Types[(field.Level, field.Name)] = type;
            LevelNode(definition, field.Level)?.Children.Insert(FieldCount(LevelNode(definition, field.Level)!),
                new StructureNode { Name = name, Level = StructureLevel.Field, Mandatory = field.IsMandatory, Multiple = field.AllowMultiple });
        }

        // The term's own status, kept so that it can go back.
        if (definition.Field(StatusField) is null)
        {
            definition.Fields.Add(new FieldDefinition { Name = StatusField, Type = FieldType.Text });
            definition.TermLevel!.Children.Add(new StructureNode { Name = StatusField, Level = StructureLevel.Field, Multiple = false });
        }
        download.Types[("term", SystemStatus)] = FieldType.Text;
        download.Renamed[("term", SystemStatus)] = StatusField;
        return download;
    }

    private static int Rank(string level) => level switch { "entry" => 0, "language" => 1, _ => 2 };

    private static bool IsWhole(string value) =>
        double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && Math.Abs(d - Math.Round(d)) < 1e-9 && Math.Abs(d) < 1e15;

    private static StructureNode? LevelNode(TermbaseDefinition definition, string level) => level switch
    {
        "entry" => definition.Structure,
        "language" => definition.IndexLevel,
        _ => definition.TermLevel,
    };

    /// <summary>Where fields go at a level: after its fields, before the next level down.</summary>
    private static int FieldCount(StructureNode node) => node.Children.TakeWhile(c => c.Level == StructureLevel.Field).Count();

    // ---- Upload: a .ttb into a cloud termbase ----

    /// <summary>
    /// The cloud structure for a .ttb definition, and what can't go: languages Windows doesn't know, multimedia fields,
    /// and the sub-fields that become fields at their field's level.
    /// </summary>
    public static CloudUpload ForUpload(TermbaseDefinition definition)
    {
        var upload = new CloudUpload();
        foreach (var language in definition.Languages)
        {
            if (CloudCode(language) is { } code && upload.Languages.All(l => !string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)))
            {
                upload.Languages.Add(new CloudLanguage(code, language.Name));
                upload.LanguageCodes[language.Name] = code;
            }
            else if (CloudCode(language) is null)
                upload.UnknownLanguages.Add(language);
        }

        foreach (var (node, level) in new[] { (definition.Structure, "entry"), (definition.IndexLevel, "language"), (definition.TermLevel, "term") })
        {
            if (node is null) continue;
            foreach (var field in node.Children.Where(c => c.Level == StructureLevel.Field))
                AddField(upload, definition, field, level, depth: 0);
        }
        return upload;
    }

    private static void AddField(CloudUpload upload, TermbaseDefinition definition, StructureNode node, string level, int depth)
    {
        var fd = definition.Field(node.Name);
        var type = fd?.Type ?? FieldType.Text;
        upload.Types[(level, node.Name)] = type;
        if (depth > 0 && !upload.Flattened.Contains((level, node.Name))) upload.Flattened.Add((level, node.Name));
        if (type == FieldType.Multimedia)
        {
            if (!upload.LeftOut.Contains(node.Name)) upload.LeftOut.Add(node.Name);
        }
        else if (level == "term" && node.Name == StatusField)
        {
            upload.HasStatus = true;
        }
        else if (upload.Fields.FirstOrDefault(f => f.Level == level && f.Name == node.Name) is { } known)
        {
            // Placed twice at one level (as a field and as a sub-field): one cloud field, which may repeat.
            upload.Fields[upload.Fields.IndexOf(known)] = known with { AllowMultiple = true, IsMandatory = false };
        }
        else
        {
            upload.Fields.Add(new CloudField("", node.Name, level, type switch
            {
                FieldType.Picklist => "picklist",
                FieldType.Date => "date",
                FieldType.Number => "double",
                FieldType.Boolean => "boolean",
                _ => "text",
            }, fd?.Picklist.ToList() ?? [], depth > 0 || node.Multiple, depth == 0 && node.Mandatory));
        }
        foreach (var sub in node.Children.Where(c => c.Level == StructureLevel.Field))
            AddField(upload, definition, sub, level, depth + 1);
    }

    /// <summary>
    /// An entry as the cloud's import takes it: its number as the concept (which becomes the cloud entry's
    /// humanReadableId), languages coded the cloud's way, sub-fields moved up to their field's level, multimedia
    /// fields and links taken out, values converted, the term status written as the cloud writes it.  Only the
    /// elements the cloud's own export has are kept.  What changed is counted into <paramref name="counts"/>.
    /// </summary>
    public static XElement ForImport(Entry entry, CloudUpload upload, UploadCounts counts)
    {
        var concept = new XElement("conceptGrp", new XElement("concept", entry.Id.ToString(CultureInfo.InvariantCulture)));
        var flattened = false;
        var mark = counts.LeftOutValues + counts.LinksLeftOut;
        CopyLevel(entry.Xml, concept, "entry", upload, counts, ref flattened);
        foreach (var lg in entry.Xml.Elements("languageGrp"))
        {
            var name = (string?)lg.Element("language")?.Attribute("type") ?? "";
            if (!upload.LanguageCodes.TryGetValue(name, out var code))
            {
                counts.LanguagesLeftOut++;
                continue;
            }
            var language = new XElement("languageGrp", new XElement("language", new XAttribute("type", name), new XAttribute("lang", code.ToUpperInvariant())));
            CopyLevel(lg, language, "language", upload, counts, ref flattened);
            foreach (var tg in lg.Elements("termGrp"))
            {
                var term = new XElement("termGrp", new XElement("term", tg.Element("term")?.Value ?? ""));
                CopyLevel(tg, term, "term", upload, counts, ref flattened);
                language.Add(term);
            }
            concept.Add(language);
        }
        if (flattened) counts.EntriesFlattened++;
        if (counts.LeftOutValues + counts.LinksLeftOut > mark) counts.EntriesWithLeftOut++;
        counts.Entries++;
        return concept;
    }

    /// <summary>A level's history and fields into the copy, each field's sub-fields after it at the same level.</summary>
    private static void CopyLevel(XElement from, XElement to, string level, CloudUpload upload, UploadCounts counts, ref bool flattened)
    {
        foreach (var t in from.Elements("transacGrp")) to.Add(History(t));
        foreach (var group in from.Elements("descripGrp"))
            CopyField(group, to, level, upload, counts, depth: 0, ref flattened);
    }

    private static void CopyField(XElement group, XElement to, string level, CloudUpload upload, UploadCounts counts, int depth, ref bool flattened)
    {
        if (depth > 0) flattened = true;
        var descrip = group.Element("descrip");
        var type = (string?)descrip?.Attribute("type") ?? "";
        upload.Types.TryGetValue((level, type), out var fieldType);
        var keep = descrip is not null && group.Attribute("multimedia") is null && fieldType != FieldType.Multimedia;
        if (!keep)
        {
            counts.LeftOutValues++;
        }
        else
        {
            var copy = new XElement(descrip!);
            var links = copy.Descendants("xref").ToList();
            counts.LinksLeftOut += links.Count;
            links.Remove();
            var value = copy.Value.Trim();
            if (value.Length > 0 || fieldType == FieldType.Boolean)
            {
                var name = level == "term" && type == StatusField && upload.HasStatus ? SystemStatus : type;
                var field = new XElement("descripGrp", new XElement("descrip", new XAttribute("type", name), ToCloudValue(fieldType, value)));
                foreach (var t in group.Elements("transacGrp")) field.Add(History(t));
                to.Add(field);
            }
        }
        foreach (var sub in group.Elements("descripGrp"))
            CopyField(sub, to, level, upload, counts, depth + 1, ref flattened);
    }

    private static XElement History(XElement transacGrp) => new("transacGrp",
        new XElement("transac", new XAttribute("type", (string?)transacGrp.Element("transac")?.Attribute("type") ?? "modification"), transacGrp.Element("transac")?.Value ?? ""),
        new XElement("date", transacGrp.Element("date")?.Value ?? ""));

    // ---- Import: what a file would lose ----

    /// <summary>
    /// What importing a MultiTerm XML file into a cloud termbase would leave out without a word: languages the termbase
    /// doesn't have and fields it doesn't have at that level, each with how many entries hold them.
    /// </summary>
    public static ImportCheck CheckImport(CloudTermbase termbase, IEnumerable<XElement> concepts)
    {
        var check = new ImportCheck();
        var codes = termbase.Languages.Select(l => l.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fields = termbase.Fields.Select(f => (f.Level, f.Name)).ToHashSet();
        foreach (var concept in concepts)
        {
            check.Entries++;
            foreach (var lang in concept.Elements("languageGrp").Select(lg => (string?)lg.Element("language")?.Attribute("lang") ?? "").Distinct(StringComparer.OrdinalIgnoreCase))
                if (!codes.Contains(lang)) check.Languages[lang] = check.Languages.GetValueOrDefault(lang) + 1;
            foreach (var key in concept.DescendantsAndSelf("descripGrp")
                         .Select(g => (Level: LevelOf(g.Parent!), Name: (string?)g.Element("descrip")?.Attribute("type") ?? ""))
                         .Where(k => k.Name != SystemStatus && !fields.Contains(k)).Distinct())
                check.Fields[key] = check.Fields.GetValueOrDefault(key) + 1;
        }
        return check;
    }
}

/// <summary>The definition a download makes and how its values are converted, by cloud level and field name.</summary>
public sealed class CloudDownload(TermbaseDefinition definition)
{
    public TermbaseDefinition Definition { get; } = definition;

    /// <summary>Each cloud field's type in the .ttb, by level and name.</summary>
    public Dictionary<(string Level, string Name), FieldType> Types { get; } = [];

    /// <summary>Fields named otherwise in the .ttb, by cloud level and name.</summary>
    public Dictionary<(string Level, string Name), string> Renamed { get; } = [];

    /// <summary>Double fields that became Text, as "Name (level)", because a value wasn't whole.</summary>
    public List<string> NumbersAsText { get; } = [];

    /// <summary>
    /// An exported entry as the .ttb holds it: the alternative id and user ids out, languages named and coded as in the
    /// definition, fields renamed and their values converted; a false boolean is no value.  The number is the .ttb's to give.
    /// </summary>
    public Entry ToEntry(XElement concept)
    {
        var xml = new XElement(concept);
        xml.Element("concept")?.Attributes("alternativeId").Remove();
        if (xml.Element("concept") is { } c) c.Value = "0";
        foreach (var t in xml.Descendants("transac")) t.Attributes("target").Remove();
        foreach (var lang in xml.Elements("languageGrp").Select(lg => lg.Element("language")).OfType<XElement>())
        {
            var code = (string?)lang.Attribute("lang") ?? "";
            var culture = MultiTermLocales.ToCulture(code);
            var known = Definition.Languages.FirstOrDefault(l => string.Equals(l.Locale, code, StringComparison.OrdinalIgnoreCase))
                ?? (culture is null ? null : Definition.Languages.FirstOrDefault(l => MultiTermLocales.ToCulture(l.Locale)?.Name == culture.Name));
            if (known is null) continue;
            lang.SetAttributeValue("type", known.Name);
            lang.SetAttributeValue("lang", known.Locale);
        }
        foreach (var group in xml.Descendants("descripGrp").ToList())
        {
            if (group.Element("descrip") is not { } descrip) continue;
            var key = (CloudMapping.LevelOf(group.Parent!), (string?)descrip.Attribute("type") ?? "");
            if (Renamed.TryGetValue(key, out var name)) descrip.SetAttributeValue("type", name);
            if (!Types.TryGetValue(key, out var type)) continue;
            var value = CloudMapping.ToTtbValue(type, descrip.Value);
            if (value is null) group.Remove();
            else descrip.Value = value;
        }
        return new Entry(xml);
    }
}

/// <summary>The cloud structure an upload makes, and what can't go.</summary>
public sealed class CloudUpload
{
    public List<CloudLanguage> Languages { get; } = [];

    /// <summary>Each .ttb language's cloud code, by language name.</summary>
    public Dictionary<string, string> LanguageCodes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Languages Windows doesn't know, so the cloud can't be told them: left out.</summary>
    public List<IndexDefinition> UnknownLanguages { get; } = [];

    public List<CloudField> Fields { get; } = [];

    /// <summary>Sub-fields that become fields at their field's level, by level and name.</summary>
    public List<(string Level, string Name)> Flattened { get; } = [];

    /// <summary>Multimedia fields, left out.</summary>
    public List<string> LeftOut { get; } = [];

    /// <summary>The term-level "Trados Cloud status" field goes back as the term's own status.</summary>
    public bool HasStatus { get; set; }

    /// <summary>Each .ttb field's type, by level and name.</summary>
    public Dictionary<(string Level, string Name), FieldType> Types { get; } = [];

    public CloudStructure Structure => new(Languages, Fields);
}

/// <summary>What writing entries for an upload changed, counted as it goes.</summary>
public sealed class UploadCounts
{
    public int Entries { get; set; }

    /// <summary>Entries with a sub-field moved up to its field's level.</summary>
    public int EntriesFlattened { get; set; }

    /// <summary>Entries that lost a multimedia value or a link.</summary>
    public int EntriesWithLeftOut { get; set; }

    public int LeftOutValues { get; set; }
    public int LinksLeftOut { get; set; }

    /// <summary>Language groups in a language the cloud can't be told.</summary>
    public int LanguagesLeftOut { get; set; }
}

/// <summary>What an import would leave out: languages and fields (by level and name), with how many entries hold each.</summary>
public sealed class ImportCheck
{
    public int Entries { get; set; }
    public Dictionary<string, int> Languages { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<(string Level, string Name), int> Fields { get; } = [];
    public bool Clean => Languages.Count == 0 && Fields.Count == 0;
}
