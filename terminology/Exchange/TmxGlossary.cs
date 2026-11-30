using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Terminology.Exchange;

/// <summary>
/// TMX as a glossary (#17, TDD 9.17): a <c>tu</c> per entry, a <c>tuv</c> per language holding its first term in
/// <c>seg</c>, the entry's fields as the unit's <c>prop</c>s and the language's and term's as the variant's, and the
/// history as <c>creationdate</c>/<c>creationid</c> and <c>changedate</c>/<c>changeid</c>.  Reading takes any TMX this way,
/// a Trados <c>prop</c> type (<c>x-Name:SingleString</c>) as its name.
/// </summary>
public static class TmxGlossary
{
    private const string DateFormat = "yyyyMMdd'T'HHmmss'Z'";
    private static readonly Regex TradosProp = new(@"^x-(.+?)(:[A-Za-z]+)?$", RegexOptions.CultureInvariant);

    /// <summary>The entries of a TMX file.  Not TMX is <see cref="TermbaseError.ImportWrongFormat"/>; not XML <see cref="TermbaseError.ImportUnreadable"/>.</summary>
    public static IEnumerable<XElement> ReadConcepts(string path, TermbaseDefinition definition)
    {
        var name = Path.GetFileName(path);
        XmlReader reader;
        try
        {
            reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            reader.MoveToContent();
        }
        catch (XmlException ex)
        {
            throw new TermbaseException(TermbaseError.ImportUnreadable, [name, ex.Message], ex);
        }
        using (reader)
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "tmx")
                throw new TermbaseException(TermbaseError.ImportWrongFormat, [name, "TMX"]);
            while (true)
            {
                XElement? tu;
                try
                {
                    tu = null;
                    while (!reader.EOF)
                    {
                        if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "tu")
                        {
                            tu = (XElement)XNode.ReadFrom(reader);
                            break;
                        }
                        reader.Read();
                    }
                }
                catch (XmlException ex)
                {
                    throw new TermbaseException(TermbaseError.ImportUnreadable, [name, ex.Message], ex);
                }
                if (tu is null) yield break;
                if (ToEntry(tu, definition) is { } entry) yield return entry.Xml;
            }
        }
    }

    private static Entry? ToEntry(XElement tu, TermbaseDefinition definition)
    {
        var entry = Entry.New();
        if (int.TryParse((string?)tu.Attribute("tuid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0) entry.Id = id;
        foreach (var prop in tu.Elements("prop")) Prop(prop, (t, v) => entry.AddField(t, v), definition);
        foreach (var note in tu.Elements("note")) Note(note, (t, v) => entry.AddField(t, v), definition);
        foreach (var tuv in tu.Elements("tuv"))
        {
            var code = (string?)tuv.Attribute(XNamespace.Xml + "lang") ?? (string?)tuv.Attribute("lang") ?? "";
            var text = tuv.Element("seg")?.Value.Trim() ?? "";
            if (code.Length == 0 || text.Length == 0) continue;
            var language = DataCategories.LanguageFor(entry, code, definition);
            var term = language.Terms.FirstOrDefault(t => t.Text == text) ?? language.AddTerm(text);
            foreach (var prop in tuv.Elements("prop")) Prop(prop, (t, v) => term.AddField(t, v), definition);
            foreach (var note in tuv.Elements("note")) Note(note, (t, v) => term.AddField(t, v), definition);
        }
        if (!entry.Languages.Any()) return null;
        if (Date(tu, "creationdate") is { } created) entry.AddTransaction("origination", (string?)tu.Attribute("creationid") ?? "", created);
        if (Date(tu, "changedate") is { } changed) entry.AddTransaction("modification", (string?)tu.Attribute("changeid") ?? "", changed);
        return entry;
    }

    private static void Prop(XElement prop, Func<string, string, Field> add, TermbaseDefinition definition)
    {
        var type = (string?)prop.Attribute("type") ?? "";
        var value = prop.Value.Trim();
        if (type.Length == 0 || value.Length == 0) return;
        if (TradosProp.Match(type) is { Success: true } m) type = m.Groups[1].Value;
        if (DataCategories.OfType(type) is { } category)
        {
            var field = DataCategories.FieldFor(category, definition);
            add(field, DataCategories.FromPicklist(category, value, definition, field));
        }
        else add(type, value);
    }

    private static void Note(XElement note, Func<string, string, Field> add, TermbaseDefinition definition)
    {
        if (note.Value.Trim() is { Length: > 0 } text) add(DataCategories.FieldFor(DataCategories.Note, definition), text);
    }

    private static DateTime? Date(XElement tu, string attribute) =>
        DateTime.TryParseExact((string?)tu.Attribute(attribute), DateFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d.ToLocalTime() : null;

    /// <summary>
    /// Writes the languages given (all when empty) as a TMX 1.4 glossary, UTF-8: per entry a <c>tu</c> numbered as the
    /// entry, the first term of each language as its variant, fields as <c>prop</c>s (sub-fields after their field).
    /// Entries with no term in those languages are left out.  Returns the entries written.
    /// </summary>
    public static int Write(TtbTermbase termbase, string path, IReadOnlyList<string>? languages = null, IReadOnlyList<int>? ids = null,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var definition = termbase.Definition;
        var chosen = (languages is { Count: > 0 } ? languages.Select(definition.Index).OfType<IndexDefinition>() : definition.Languages).ToList();
        var list = ids ?? termbase.EntryIds();
        var full = Path.GetFullPath(path);
        var temp = full + ".part";
        var written = 0;
        try
        {
            using (var writer = XmlWriter.Create(temp, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            {
                writer.WriteStartDocument();
                writer.WriteStartElement("tmx");
                writer.WriteAttributeString("version", "1.4");
                new XElement("header",
                    new XAttribute("creationtool", "vocabula"), new XAttribute("creationtoolversion", "1"),
                    new XAttribute("datatype", "plaintext"), new XAttribute("segtype", "phrase"),
                    new XAttribute("adminlang", "en-US"),
                    new XAttribute("srclang", chosen.Count > 0 ? DataCategories.CodeOf(chosen[0].Locale) : "*all*"),
                    new XAttribute("o-tmf", "vocabula")).WriteTo(writer);
                writer.WriteStartElement("body");
                var done = 0;
                foreach (var id in list)
                {
                    cancel.ThrowIfCancellationRequested();
                    done++;
                    if (termbase.GetEntry(id) is not { } entry) continue;
                    var tu = new XElement("tu", new XAttribute("tuid", entry.Id));
                    if (entry.Transactions.FirstOrDefault(t => t.Type == "origination") is { Date: { } created } origination)
                    {
                        tu.Add(new XAttribute("creationdate", created.ToUniversalTime().ToString(DateFormat, CultureInfo.InvariantCulture)));
                        if (origination.User.Length > 0) tu.Add(new XAttribute("creationid", origination.User));
                    }
                    if (entry.Transactions.LastOrDefault(t => t.Type == "modification") is { Date: { } changed } modification)
                    {
                        tu.Add(new XAttribute("changedate", changed.ToUniversalTime().ToString(DateFormat, CultureInfo.InvariantCulture)));
                        if (modification.User.Length > 0) tu.Add(new XAttribute("changeid", modification.User));
                    }
                    tu.Add(Props(entry.Fields));
                    foreach (var index in chosen)
                    {
                        if (entry.Language(index.Name) is not { } language || language.Terms.FirstOrDefault() is not { } term) continue;
                        tu.Add(new XElement("tuv", new XAttribute(XNamespace.Xml + "lang", DataCategories.CodeOf(index.Locale)),
                            Props(language.Fields.Concat(term.Fields)), new XElement("seg", term.Text)));
                    }
                    if (!tu.Elements("tuv").Any()) continue;
                    tu.WriteTo(writer);
                    written++;
                    progress?.Report((double)done / Math.Max(1, list.Count));
                }
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        return written;
    }

    private static IEnumerable<XElement> Props(IEnumerable<Field> fields)
    {
        foreach (var field in fields)
        {
            if (field.Value.Trim() is { Length: > 0 } value) yield return new XElement("prop", new XAttribute("type", field.Type), value);
            foreach (var sub in Props(field.SubFields)) yield return sub;
        }
    }
}
