using System.Globalization;
using System.Xml.Linq;

namespace Vocabula.Terminology.Model;

/// <summary>
/// One termbase entry (concept).  The entry is its full MultiTerm XML <c>conceptGrp</c>, kept whole so that anything a
/// termbase stores, including elements Vocabula has no view for, survives reading and writing.  The properties are
/// views over that XML; changing them changes the XML.
/// </summary>
public sealed class Entry
{
    public Entry(XElement conceptGrp)
    {
        if (conceptGrp.Name.LocalName != "conceptGrp")
            throw new ArgumentException("An entry must be a conceptGrp element.", nameof(conceptGrp));
        Xml = conceptGrp;
    }

    /// <summary>The full MultiTerm XML of the entry.</summary>
    public XElement Xml { get; }

    /// <summary>Reads an entry as a termbase stores it (short tags).</summary>
    public static Entry FromStored(string text) => new(EntryXml.Expand(text));

    /// <summary>The entry as a termbase stores it (short tags).</summary>
    public string ToStored() => EntryXml.Compress(Xml);

    /// <summary>A new, empty entry; its number is given when it is first saved.</summary>
    public static Entry New() => new(new XElement("conceptGrp", new XElement("concept", "0")));

    /// <summary>The entry number (the <c>concept</c> element), 0 for an entry not yet saved.</summary>
    public int Id
    {
        get => int.TryParse(Xml.Element("concept")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0;
        set
        {
            var concept = Xml.Element("concept");
            if (concept is null)
                Xml.AddFirst(new XElement("concept", value.ToString(CultureInfo.InvariantCulture)));
            else
                concept.Value = value.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>The entry class (<c>system type="entryClass"</c>), or null.</summary>
    public string? EntryClass => Xml.Elements("system").FirstOrDefault(s => (string?)s.Attribute("type") == "entryClass")?.Value;

    public IEnumerable<Transaction> Transactions => Transaction.In(Xml);

    public IEnumerable<Field> Fields => Field.In(Xml);

    public IEnumerable<LanguageGroup> Languages => Xml.Elements("languageGrp").Select(e => new LanguageGroup(e));

    /// <summary>The language group for an index name, or null.</summary>
    public LanguageGroup? Language(string indexName) =>
        Languages.FirstOrDefault(l => string.Equals(l.IndexName, indexName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds a language group in its place: after the entry's own fields, history and other languages.</summary>
    public LanguageGroup AddLanguage(string indexName, string locale)
    {
        var lg = new XElement("languageGrp", new XElement("language", new XAttribute("type", indexName), new XAttribute("lang", locale)));
        var last = Xml.Elements("languageGrp").LastOrDefault();
        if (last is not null) last.AddAfterSelf(lg);
        else Xml.Add(lg);
        return new LanguageGroup(lg);
    }

    /// <summary>Adds an entry-level field.</summary>
    public Field AddField(string type, string value) => Field.AddTo(Xml, type, value, before: Xml.Element("languageGrp"));

    /// <summary>Adds a history record (origination or modification) at entry level.</summary>
    public Transaction AddTransaction(string type, string user, DateTime date) =>
        Transaction.AddTo(Xml, type, user, date, before: Xml.Element("descripGrp") ?? Xml.Element("languageGrp"));

    /// <summary>A separate copy of the entry, to edit without touching this one.</summary>
    public Entry Clone() => new(new XElement(Xml));

    /// <summary>
    /// A copy to save as a new entry: no number and no history, so it gets its own when it is added.  Stored files
    /// keep their references until the copy is saved (multimedia is copied on save, Phase 2c).
    /// </summary>
    public Entry Duplicate()
    {
        var copy = Clone();
        copy.Id = 0;
        copy.Xml.Descendants("transacGrp").Remove();
        return copy;
    }
}

/// <summary>A language group: the language, its terms, and fields about the language in this entry.</summary>
public sealed class LanguageGroup(XElement xml)
{
    public XElement Xml { get; } = xml;

    /// <summary>The index (language) name, the <c>type</c> of the <c>language</c> element, e.g. "English".</summary>
    public string IndexName => (string?)Xml.Element("language")?.Attribute("type") ?? "";

    /// <summary>The MultiTerm language code, the <c>lang</c> of the <c>language</c> element, e.g. "EN-GB".</summary>
    public string Locale => (string?)Xml.Element("language")?.Attribute("lang") ?? "";

    public IEnumerable<TermGroup> Terms => Xml.Elements("termGrp").Select(e => new TermGroup(e));

    public IEnumerable<Field> Fields => Field.In(Xml);

    public IEnumerable<Transaction> Transactions => Transaction.In(Xml);

    /// <summary>Adds a term after the existing ones.</summary>
    public TermGroup AddTerm(string text)
    {
        var tg = new XElement("termGrp", new XElement("term", text));
        var last = Xml.Elements("termGrp").LastOrDefault();
        if (last is not null) last.AddAfterSelf(tg);
        else Xml.Add(tg);
        return new TermGroup(tg);
    }

    /// <summary>Adds a language-level field, before the terms.</summary>
    public Field AddField(string type, string value) => Field.AddTo(Xml, type, value, before: Xml.Element("termGrp"));

    /// <summary>Removes the language group, with its terms and fields, from the entry.</summary>
    public void Remove() => Xml.Remove();
}

/// <summary>A term with its fields and history.</summary>
public sealed class TermGroup(XElement xml)
{
    public XElement Xml { get; } = xml;

    public string Text
    {
        get => Xml.Element("term")?.Value ?? "";
        set
        {
            var term = Xml.Element("term");
            if (term is null) Xml.AddFirst(new XElement("term", value));
            else term.Value = value;
        }
    }

    public IEnumerable<Field> Fields => Field.In(Xml);

    public IEnumerable<Transaction> Transactions => Transaction.In(Xml);

    public Field AddField(string type, string value) => Field.AddTo(Xml, type, value, before: null);

    public Transaction AddTransaction(string type, string user, DateTime date) =>
        Transaction.AddTo(Xml, type, user, date, before: Xml.Element("descripGrp"));

    /// <summary>Removes the term, with its fields and history, from its language group.</summary>
    public void Remove() => Xml.Remove();
}

/// <summary>
/// A descriptive field: a <c>descripGrp</c> whose <c>descrip</c> has a <c>type</c> (the field name) and a value.  The
/// value may contain cross-references (<c>xref</c>), and the group may hold further fields (sub-fields).
/// </summary>
public sealed class Field(XElement descripGrp)
{
    public XElement Xml { get; } = descripGrp;

    private XElement? Descrip => Xml.Element("descrip");

    public string Type => (string?)Descrip?.Attribute("type") ?? "";

    /// <summary>
    /// The field's text, cross-reference text included.  Setting it replaces the whole value with plain text, so a
    /// field with cross-references loses them; check <see cref="HasXrefs"/> first.
    /// </summary>
    public string Value
    {
        get => Descrip?.Value ?? "";
        set
        {
            if (Descrip is { } d)
            {
                d.Nodes().Remove();
                d.Add(value);
            }
        }
    }

    public bool HasXrefs => Xrefs.Any();

    /// <summary>The cross-references in the value, in order.</summary>
    public IReadOnlyList<FieldLink> Links => Xrefs
        .Select(x => x.Attributes().FirstOrDefault(a => a.Name.LocalName is "Tlink" or "Clink" or "Ulink") is { } a ? new FieldLink(x.Value, a.Name.LocalName, a.Value) : null)
        .OfType<FieldLink>().ToList();

    /// <summary>
    /// Sets the value as text with cross-references.  Each link is placed on the first occurrence of its text after
    /// the previous link; a link whose text is no longer in the value can't be placed and is returned.
    /// </summary>
    public IReadOnlyList<FieldLink> SetValue(string text, IReadOnlyList<FieldLink> links)
    {
        if (Descrip is not { } d) return links;
        d.Nodes().Remove();
        var unplaced = new List<FieldLink>();
        var at = 0;
        foreach (var link in links)
        {
            var i = link.Text.Length == 0 ? -1 : text.IndexOf(link.Text, at, StringComparison.Ordinal);
            if (i < 0) { unplaced.Add(link); continue; }
            if (i > at) d.Add(new XText(text[at..i]));
            d.Add(new XElement("xref", new XAttribute(link.Kind, link.Target), link.Text));
            at = i + link.Text.Length;
        }
        if (at < text.Length) d.Add(new XText(text[at..]));
        return unplaced;
    }

    /// <summary>A file attached in the editor and not yet stored; storage writes it when the entry is saved.</summary>
    public StoredFile? PendingFile => Xml.Annotation<StoredFile>();

    /// <summary>
    /// Attaches a file to a multimedia field: the value becomes the file's name, and the file is stored when the entry
    /// is saved, replacing any file the field had.
    /// </summary>
    public void AttachFile(StoredFile file, string fileName)
    {
        Xml.RemoveAnnotations<StoredFile>();
        Xml.AddAnnotation(file);
        Xml.Attribute("multimedia")?.Remove();
        Value = fileName;
    }

    /// <summary>Removes the field, with its sub-fields, from where it is.</summary>
    public void Remove() => Xml.Remove();

    /// <summary>Adds a sub-field after the existing ones.</summary>
    public Field AddSubField(string type, string value) => AddTo(Xml, type, value, before: null);

    /// <summary>The cross-references inside the value.</summary>
    public IEnumerable<XElement> Xrefs => Descrip?.Elements("xref") ?? [];

    /// <summary>For a multimedia field, the id of its stored file (<c>multimedia</c> attribute), or null.</summary>
    public int? MultimediaId => int.TryParse((string?)Xml.Attribute("multimedia"), out var id) ? id : null;

    /// <summary>Fields nested in this one.</summary>
    public IEnumerable<Field> SubFields => In(Xml);

    /// <summary>The field's own history, for a field that keeps it (after its <c>descrip</c>).</summary>
    public IEnumerable<Transaction> Transactions => Transaction.In(Xml);

    internal static IEnumerable<Field> In(XElement parent) =>
        parent.Elements("descripGrp").Where(g => g.Element("descrip") is not null).Select(g => new Field(g));

    internal static Field AddTo(XElement parent, string type, string value, XElement? before)
    {
        var dg = new XElement("descripGrp", new XElement("descrip", new XAttribute("type", type), value));
        var lastField = parent.Elements("descripGrp").LastOrDefault();
        if (lastField is not null) lastField.AddAfterSelf(dg);
        else if (before is not null) before.AddBeforeSelf(dg);
        else parent.Add(dg);
        return new Field(dg);
    }
}

/// <summary>A file stored in a termbase for a multimedia field: its extension (without the dot) and its bytes.</summary>
public sealed record StoredFile(string Extension, byte[] Data)
{
    public bool IsImage => Extension.ToLowerInvariant() is "jpg" or "jpeg" or "png" or "gif" or "bmp" or "tif" or "tiff";
}

/// <summary>
/// A cross-reference inside a field value: the text that carries it, the kind (<c>Tlink</c> a term, written
/// "Index:term"; <c>Clink</c> an entry number; <c>Ulink</c> a web address) and where it points.
/// </summary>
public sealed record FieldLink(string Text, string Kind, string Target);

/// <summary>A history record (<c>transacGrp</c>): origination or modification, by whom and when.</summary>
public sealed class Transaction(XElement transacGrp)
{
    /// <summary>The date format termbases store: local time, no zone, seconds.</summary>
    public const string DateFormat = "yyyy-MM-dd'T'HH:mm:ss";

    public XElement Xml { get; } = transacGrp;

    public string Type => (string?)Xml.Element("transac")?.Attribute("type") ?? "";

    public string User => Xml.Element("transac")?.Value ?? "";

    /// <summary>The date as stored.</summary>
    public string DateText => Xml.Element("date")?.Value ?? "";

    public DateTime? Date =>
        DateTime.TryParse(DateText, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? d : null;

    internal static IEnumerable<Transaction> In(XElement parent) => parent.Elements("transacGrp").Select(e => new Transaction(e));

    internal static Transaction AddTo(XElement parent, string type, string user, DateTime date, XElement? before)
    {
        var tg = new XElement("transacGrp",
            new XElement("transac", new XAttribute("type", type), user),
            new XElement("date", date.ToString(DateFormat, CultureInfo.InvariantCulture)));
        var last = parent.Elements("transacGrp").LastOrDefault();
        if (last is not null) last.AddAfterSelf(tg);
        else if (before is not null) before.AddBeforeSelf(tg);
        else parent.Add(tg);
        return new Transaction(tg);
    }
}
