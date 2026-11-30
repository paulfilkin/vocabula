using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Terminology.Exchange;

/// <summary>The TBX dialects vocabula writes (#17).</summary>
public enum TbxDialect
{
    /// <summary>LISA's TBX of 2002: <c>martif</c>, terms in <c>ntig</c>/<c>termGrp</c>.</summary>
    Tbx2002,
    /// <summary>TBX v2 (ISO 30042:2008), the default template: <c>martif</c>, terms in <c>tig</c>.</summary>
    V2Default,
    /// <summary>TBX v2, TBX-Basic.</summary>
    V2Basic,
    /// <summary>TBX v3 (ISO 30042:2019), TBX-Core: terms only, everything else as notes.</summary>
    V3Core,
    /// <summary>TBX v3, TBX-Min.</summary>
    V3Min,
    /// <summary>TBX v3, TBX-Basic.</summary>
    V3Basic,
}

/// <summary>
/// TBX, the ISO exchange format for terminology (#17, TDD 9.17): read whatever its version or dialect (TBX 2002, TBX v2,
/// TBX v3 in DCA or DCT style) into entries as MultiTerm XML holds them, and written in the dialect chosen.  A field
/// that stands for a data category (<see cref="DataCategories"/>) goes in its element and at its level; one a dialect
/// doesn't have goes in <c>descrip</c> with the field's name (TBX 2002 and the v2 default template) or in
/// <c>&lt;note&gt;name::value&lt;/note&gt;</c> (the others), which reading turns back into the field.  History goes in
/// <c>transacGrp</c> where the dialect has it (not TBX-Core or TBX-Min).
/// </summary>
public static class Tbx
{
    public const string V3Namespace = "urn:iso:std:iso:30042:ed-2";
    private static readonly Regex NamedNote = new(@"^\s*([^:\r\n]+?)\s*::\s?(.*)$", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex Number = new(@"^[A-Za-z_-]*(\d+)$", RegexOptions.CultureInvariant);

    private static bool IsV3(TbxDialect d) => d is TbxDialect.V3Core or TbxDialect.V3Min or TbxDialect.V3Basic;

    /// <summary>Whether the dialect keeps history.</summary>
    public static bool HasHistory(TbxDialect d) => d is not (TbxDialect.V3Core or TbxDialect.V3Min);

    /// <summary>The data categories a dialect has, or null for any (TBX 2002 and the v2 default template).</summary>
    public static IReadOnlySet<DataCategory>? CategoriesOf(TbxDialect d) => d switch
    {
        TbxDialect.V3Core => new HashSet<DataCategory>(),
        TbxDialect.V3Min => DataCategories.Min,
        TbxDialect.V2Basic or TbxDialect.V3Basic => DataCategories.Basic,
        _ => null,
    };

    // ---- reading ----

    /// <summary>
    /// The entries of a TBX file, one at a time, without DTDs or external resources: its languages as the termbase's
    /// (by code), its data categories as the termbase's fields (<see cref="DataCategories.FieldFor"/>), named notes as
    /// their fields, and its history.  An entry whose id ends in a number takes it, for matching by entry number.  Not a
    /// TBX file is <see cref="TermbaseError.ImportWrongFormat"/>; not XML is <see cref="TermbaseError.ImportUnreadable"/>.
    /// </summary>
    public static IEnumerable<XElement> ReadConcepts(string path, TermbaseDefinition definition)
    {
        var name = Path.GetFileName(path);
        using var reader = Open(path, name);
        while (Next(reader, name) is { } concept)
            yield return ToEntry(concept, definition).Xml;
    }

    private static XmlReader Open(string path, string name)
    {
        XmlReader? reader = null;
        try
        {
            reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            reader.MoveToContent();
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName is not ("martif" or "tbx"))
                throw new TermbaseException(TermbaseError.ImportWrongFormat, [name, "TBX"]);
            return reader;
        }
        catch (XmlException ex)
        {
            reader?.Dispose();
            throw new TermbaseException(TermbaseError.ImportUnreadable, [name, ex.Message], ex);
        }
        catch
        {
            reader?.Dispose();
            throw;
        }
    }

    private static XElement? Next(XmlReader reader, string name)
    {
        try
        {
            while (!reader.EOF)
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName is "termEntry" or "conceptEntry")
                    return (XElement)XNode.ReadFrom(reader);
                reader.Read();
            }
            return null;
        }
        catch (XmlException ex)
        {
            throw new TermbaseException(TermbaseError.ImportUnreadable, [name, ex.Message], ex);
        }
    }

    private static Entry ToEntry(XElement concept, TermbaseDefinition definition)
    {
        var entry = Entry.New();
        if (Number.Match((string?)concept.Attribute("id") ?? "") is { Success: true } m && int.TryParse(m.Groups[1].Value, out var id) && id > 0) entry.Id = id;
        foreach (var child in concept.Elements())
        {
            if (child.Name.LocalName is "langSet" or "langSec")
            {
                var code = (string?)child.Attribute(XNamespace.Xml + "lang") ?? "";
                if (code.Length == 0) continue;
                var language = DataCategories.LanguageFor(entry, code, definition);
                foreach (var part in child.Elements())
                {
                    if (part.Name.LocalName is "tig" or "ntig" or "termSec") AddTerm(language, part, definition);
                    else AddData(part, definition, (t, v) => language.AddField(t, v), null);
                }
            }
            else AddData(child, definition, (t, v) => entry.AddField(t, v), (t, u, d) => entry.AddTransaction(t, u, d));
        }
        // Languages without a term say nothing.
        foreach (var language in entry.Languages.Where(l => !l.Terms.Any()).ToList()) language.Remove();
        return entry;
    }

    private static void AddTerm(LanguageGroup language, XElement holder, TermbaseDefinition definition)
    {
        // ntig holds its term and term notes in termGrp; tig and termSec hold them directly.
        var parts = holder.Name.LocalName == "ntig"
            ? holder.Elements().SelectMany(e => e.Name.LocalName == "termGrp" ? e.Elements() : [e]).ToList()
            : holder.Elements().ToList();
        var text = parts.FirstOrDefault(e => e.Name.LocalName == "term")?.Value.Trim() ?? "";
        if (text.Length == 0) return;
        var term = language.AddTerm(text);
        foreach (var part in parts.Where(e => e.Name.LocalName != "term"))
            AddData(part, definition, (t, v) => term.AddField(t, v), (t, u, d) => term.AddTransaction(t, u, d));
    }

    /// <summary>One TBX element at a level: a data category, a group of them, a note (named or not), or history.</summary>
    private static void AddData(XElement e, TermbaseDefinition definition, Func<string, string, Field> add, Func<string, string, DateTime, Transaction>? history)
    {
        var local = e.Name.LocalName;
        switch (local)
        {
            case "descripGrp" or "adminGrp" or "termNoteGrp":
                foreach (var inner in e.Elements()) AddData(inner, definition, add, history);
                return;
            case "transacGrp":
                if (history is null) return;
                var kind = e.Elements().FirstOrDefault(x => x.Name.LocalName == "transac")?.Value.Trim() ?? "";
                if (kind is not ("origination" or "modification")) return;
                var user = e.Elements().FirstOrDefault(x => x.Name.LocalName == "transacNote")?.Value.Trim() ?? "";
                var date = DataCategories.ParseDate(e.Elements().FirstOrDefault(x => x.Name.LocalName == "date")?.Value) ?? DateTime.Now;
                history(kind, user, date);
                return;
            case "note":
            {
                var text = e.Value.Trim();
                if (text.Length == 0) return;
                if (NamedNote.Match(text) is { Success: true } named && named.Groups[2].Value.Trim().Length > 0)
                    add(named.Groups[1].Value.Trim(), named.Groups[2].Value.Trim());
                else add(DataCategories.FieldFor(DataCategories.Note, definition), text);
                return;
            }
            case "descrip" or "admin" or "termNote":
            {
                var type = (string?)e.Attribute("type") ?? "";
                if (type.Length > 0) Add(type, e.Value);
                return;
            }
            case "term" or "xref" or "ref" or "transac" or "date" or "transacNote":
                return;
            default:
                // TBX v3 in DCT style: a data category as an element of its module's namespace.
                if (e.Name.NamespaceName is { Length: > 0 } ns && ns != V3Namespace) Add(local, e.Value);
                return;
        }

        void Add(string type, string raw)
        {
            var value = raw.Trim();
            if (value.Length == 0) return;
            if (DataCategories.OfType(type) is { } category)
            {
                var field = DataCategories.FieldFor(category, definition);
                add(field, DataCategories.FromPicklist(category, value, definition, field));
            }
            else add(type, value);
        }
    }

    // ---- writing ----

    /// <summary>
    /// Writes entries as TBX in a dialect, UTF-8, through <c>.part</c> so a stopped export leaves nothing.  Entries are
    /// <c>c</c> and their number; languages their codes (en-GB).  Returns the entries written.
    /// </summary>
    /// <param name="ids">The entries to write, in this order; every entry when null.</param>
    public static int Write(TtbTermbase termbase, string path, TbxDialect dialect, IReadOnlyList<int>? ids = null,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var list = ids ?? termbase.EntryIds();
        var full = Path.GetFullPath(path);
        var temp = full + ".part";
        var written = 0;
        var v3 = IsV3(dialect);
        XNamespace ns = v3 ? V3Namespace : XNamespace.None;
        var sourceLanguage = termbase.Indexes.FirstOrDefault() is { } first ? DataCategories.CodeOf(first.Locale) : "en";
        try
        {
            using (var writer = XmlWriter.Create(temp, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            {
                writer.WriteStartDocument();
                if (v3)
                {
                    writer.WriteStartElement("tbx", V3Namespace);
                    writer.WriteAttributeString("type", dialect switch { TbxDialect.V3Core => "TBX-Core", TbxDialect.V3Min => "TBX-Min", _ => "TBX-Basic" });
                    writer.WriteAttributeString("style", "dca");
                    writer.WriteAttributeString("xml", "lang", null, sourceLanguage);
                    Header("tbxHeader", null);
                }
                else
                {
                    writer.WriteStartElement("martif");
                    writer.WriteAttributeString("type", dialect == TbxDialect.V2Basic ? "TBX-Basic" : "TBX");
                    writer.WriteAttributeString("xml", "lang", null, sourceLanguage);
                    Header("martifHeader", dialect switch
                    {
                        TbxDialect.Tbx2002 => ("DCSName", "SYSTEM \"TBXDCSv05b.xml\""),
                        TbxDialect.V2Basic => ("XCSURI", "TBXBasicXCSV02.xcs"),
                        _ => ("XCSURI", "TBXXCSV02.xcs"),
                    });
                }
                writer.WriteStartElement("text", ns.NamespaceName);
                writer.WriteStartElement("body", ns.NamespaceName);
                foreach (var id in list)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (termbase.GetEntry(id) is not { } entry) continue;
                    ToTbx(entry, dialect, ns).WriteTo(writer);
                    written++;
                    progress?.Report((double)written / Math.Max(1, list.Count));
                }
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndDocument();

                void Header(string element, (string Type, string Value)? encoding)
                {
                    var header = new XElement(ns + element,
                        new XElement(ns + "fileDesc", new XElement(ns + "sourceDesc", new XElement(ns + "p", termbase.Name))));
                    if (encoding is { } e) header.Add(new XElement(ns + "encodingDesc", new XElement(ns + "p", new XAttribute("type", e.Type), e.Value)));
                    header.WriteTo(writer);
                }
            }
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        return written;
    }

    /// <summary>One entry as a TBX concept in a dialect.</summary>
    public static XElement ToTbx(Entry entry, TbxDialect dialect, XNamespace? ns = null)
    {
        ns ??= IsV3(dialect) ? V3Namespace : XNamespace.None;
        var v3 = IsV3(dialect);
        var concept = new XElement(ns + (v3 ? "conceptEntry" : "termEntry"), new XAttribute("id", "c" + entry.Id));
        concept.Add(Data(entry.Fields, TbxLevels.Concept, dialect, ns));
        if (HasHistory(dialect)) concept.Add(entry.Transactions.Select(t => History(t, ns)));
        foreach (var language in entry.Languages)
        {
            var langSet = new XElement(ns + (v3 ? "langSec" : "langSet"), new XAttribute(XNamespace.Xml + "lang", DataCategories.CodeOf(language.Locale)));
            langSet.Add(Data(language.Fields, TbxLevels.Language, dialect, ns));
            foreach (var term in language.Terms)
            {
                var data = Data(term.Fields, TbxLevels.Term, dialect, ns);
                var history = HasHistory(dialect) ? term.Transactions.Select(t => History(t, ns)).ToList() : [];
                var termElement = new XElement(ns + "term", term.Text);
                if (dialect == TbxDialect.Tbx2002)
                {
                    // TBX 2002: the term and its term notes in termGrp, the rest beside it in ntig.
                    var notes = data.Where(d => d.Name.LocalName == "termNote").ToList();
                    langSet.Add(new XElement(ns + "ntig", new XElement(ns + "termGrp", termElement, notes), data.Except(notes), history));
                }
                else langSet.Add(new XElement(ns + (v3 ? "termSec" : "tig"), termElement, data, history));
            }
            concept.Add(langSet);
        }
        return concept;
    }

    /// <summary>
    /// A level's fields as TBX elements, in the order termNote, descrip, admin, note: each data category the dialect
    /// has at this level in its element (a picklist value as the picklist's), any other field as the dialect allows.
    /// Sub-fields follow their field at the same level.
    /// </summary>
    private static List<XElement> Data(IEnumerable<Field> fields, TbxLevels level, TbxDialect dialect, XNamespace ns)
    {
        var allowed = CategoriesOf(dialect);
        var lenient = allowed is null;
        var result = new List<(int Order, XElement Element)>();
        void Add(Field field)
        {
            var value = field.Value.Trim();
            if (value.Length > 0)
            {
                var category = DataCategories.OfField(field.Type);
                var fits = category is not null && (lenient || (allowed!.Contains(category) && category.Levels.HasFlag(level)));
                var picked = category is null ? null : category.Picklist.Count == 0 ? value : DataCategories.ToPicklist(category, value);
                if (category is not null && fits && (picked is not null || lenient))
                {
                    var text = picked ?? value;
                    result.Add(category.Element switch
                    {
                        TbxElement.TermNote => (0, new XElement(ns + "termNote", new XAttribute("type", category.Name), text)),
                        TbxElement.Descrip => (1, new XElement(ns + "descrip", new XAttribute("type", category.Name), text)),
                        TbxElement.Admin => (2, new XElement(ns + "admin", new XAttribute("type", category.Name), text)),
                        _ => (3, new XElement(ns + "note", text)),
                    });
                }
                else if (lenient)
                    result.Add((1, new XElement(ns + "descrip", new XAttribute("type", field.Type), value)));
                else
                    result.Add((3, new XElement(ns + "note", $"{field.Type}::{value}")));
            }
            foreach (var sub in field.SubFields) Add(sub);
        }
        foreach (var field in fields) Add(field);
        return result.OrderBy(r => r.Order).Select(r => r.Element).ToList();
    }

    private static XElement History(Transaction t, XNamespace ns)
    {
        var group = new XElement(ns + "transacGrp",
            new XElement(ns + "transac", new XAttribute("type", "transactionType"), t.Type),
            new XElement(ns + "date", (t.Date ?? DateTime.Now).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
        if (t.User.Length > 0) group.Add(new XElement(ns + "transacNote", new XAttribute("type", "responsibility"), t.User));
        return group;
    }
}
