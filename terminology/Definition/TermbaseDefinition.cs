using System.Xml.Linq;

namespace Vocabula.Terminology.Definition;

/// <summary>The kinds of descriptive field a termbase can define.  The numbers are those the field table stores.</summary>
public enum FieldType
{
    Undefined = 0,
    Picklist = 1,
    Date = 2,
    Number = 3,
    Text = 4,
    Boolean = 5,
    Multimedia = 6,
}

/// <summary>The levels of the entry structure tree.</summary>
public enum StructureLevel
{
    Entry = 0,
    Field = 1,
    Index = 2,
    Term = 3,
}

/// <summary>A language (index) of a termbase: its name, as entries refer to it, and its MultiTerm language code.</summary>
public sealed record IndexDefinition(string Name, string Locale, bool TargetOnly = false);

/// <summary>A descriptive field: its name, type, picklist values and whether its history is kept.</summary>
public sealed class FieldDefinition
{
    public required string Name { get; set; }
    public FieldType Type { get; set; } = FieldType.Text;
    public bool History { get; set; }
    public List<string> Picklist { get; } = [];
    public string Description { get; set; } = "";
}

/// <summary>
/// A node of the entry structure: the entry, a language level, a term level or a field placed at one of them, with
/// whether it is mandatory, may occur more than once and is read-only.
/// </summary>
public sealed class StructureNode
{
    public required string Name { get; set; }
    public StructureLevel Level { get; set; }
    public bool Mandatory { get; set; }
    public bool Multiple { get; set; } = true;
    public bool ReadOnly { get; set; }
    public string Labels { get; set; } = "";
    public string Description { get; set; } = "";
    public List<StructureNode> Children { get; } = [];

    /// <summary>The default structure: entry, language and term levels with no fields.</summary>
    public static StructureNode Default() => new()
    {
        Name = "Entry level",
        Level = StructureLevel.Entry,
        Mandatory = true,
        Children =
        {
            new StructureNode
            {
                Name = "Index level",
                Level = StructureLevel.Index,
                Mandatory = true,
                Children = { new StructureNode { Name = "Term level", Level = StructureLevel.Term, Mandatory = true } },
            },
        },
    };

    public IEnumerable<StructureNode> Descendants() => Children.SelectMany(c => c.Descendants().Prepend(c));
}

/// <summary>
/// A termbase definition: languages, fields, entry structure, name, description and copyright.  It is read from and
/// written to the definition XML termbases store (catalogue object -2), and generates the schema and the template
/// entries that go with it.  Research: Docs/Research/TTB_Format_Findings.md 6.
/// </summary>
public sealed class TermbaseDefinition
{
    private static readonly XNamespace Dt = "urn:schemas-microsoft-com:datatypes";

    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Copyright { get; set; } = "";
    public List<IndexDefinition> Languages { get; } = [];
    public List<FieldDefinition> Fields { get; } = [];
    public StructureNode Structure { get; set; } = StructureNode.Default();
    public bool CaseSensitive { get; set; }
    public bool IgnoreNonAlpha { get; set; }

    /// <summary>How the definition was made (0 predefined, 1 from a file, 2 new, 3 from a termbase); kept as found.</summary>
    public int Option { get; set; } = 2;

    /// <summary>Elements of the definition's <c>Object</c> this model has no view for (splash image, icon and so on),
    /// written back unchanged.</summary>
    public List<XElement> OtherObjectElements { get; } = [];

    public FieldDefinition? Field(string name) => Fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.Ordinal));

    public IndexDefinition? Index(string name) => Languages.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The language level of the entry structure, or null in a definition without one.</summary>
    public StructureNode? IndexLevel => Structure.Children.FirstOrDefault(c => c.Level == StructureLevel.Index);

    /// <summary>The term level of the entry structure, or null in a definition without one.</summary>
    public StructureNode? TermLevel => IndexLevel?.Children.FirstOrDefault(c => c.Level == StructureLevel.Term);

    /// <summary>A copy to change, through the definition XML, so that nothing is shared.</summary>
    public TermbaseDefinition Clone() => Load(ToXml());

    // ---- reading ----

    public static TermbaseDefinition Parse(string xml) => Load(XElement.Parse(xml));

    /// <summary>Reads a definition from its <c>Output</c> element.</summary>
    public static TermbaseDefinition Load(XElement output)
    {
        if (output.Name.LocalName != "Output")
            throw new DefinitionFormatException("Output");
        var obj = output.Element("Object") ?? throw new DefinitionFormatException("Object");
        var tree = obj.Element("Tree") ?? throw new DefinitionFormatException("Tree");
        var langs = obj.Element("Languages") ?? throw new DefinitionFormatException("Languages");

        var def = new TermbaseDefinition
        {
            Name = output.Element("name")?.Value ?? "",
            Description = output.Element("description")?.Value ?? obj.Element("TermbaseDescription")?.Value ?? "",
            Copyright = obj.Element("CopyrightText")?.Value ?? "",
            CaseSensitive = Bool(obj.Element("CaseSensitive"), missing: true),
            IgnoreNonAlpha = Bool(obj.Element("IgnoreNonAlpha"), missing: false),
            Option = int.TryParse(obj.Element("Option")?.Value, out var o) ? o : 2,
        };

        // Languages are repeating ItemLocale, ItemText and (not always present) IsTargetOnly; IsTargetOnly is written as
        // "true"/"false" by some programs and "1"/"0" by others.
        string? locale = null, name = null;
        void Flush(bool targetOnly)
        {
            if (locale is not null && name is not null) def.Languages.Add(new IndexDefinition(name, locale, targetOnly));
            locale = name = null;
        }
        foreach (var e in langs.Elements())
        {
            switch (e.Name.LocalName)
            {
                case "ItemLocale": Flush(false); locale = e.Value; break;
                case "ItemText": name = e.Value; break;
                case "IsTargetOnly": Flush(Bool(e, false)); break;
            }
        }
        Flush(false);

        foreach (var node in obj.Element("TerminologyFields")?.Elements("Node") ?? [])
        {
            var structure = node.Element("Structure");
            var field = new FieldDefinition
            {
                Name = node.Element("TextChild")?.Value ?? "",
                Type = ParseFieldType(structure?.Element("Type")?.Value),
                History = structure?.Element("History")?.Value == "T",
                Description = node.Element("Description")?.Value ?? "",
            };
            field.Picklist.AddRange(structure?.Elements("PicklistValue").Select(p => p.Value) ?? []);
            def.Fields.Add(field);
        }

        def.Structure = tree.Element("Node") is { } root ? ReadNode(root) : StructureNode.Default();

        string[] known = ["Tree", "Languages", "TerminologyFields", "Option", "CaseSensitive", "IgnoreNonAlpha", "TermbaseDescription", "CopyrightText"];
        def.OtherObjectElements.AddRange(obj.Elements().Where(e => !known.Contains(e.Name.LocalName)).Select(e => new XElement(e)));
        return def;
    }

    private static StructureNode ReadNode(XElement node)
    {
        var n = new StructureNode
        {
            Name = node.Element("TextChild")?.Value ?? "",
            Level = (StructureLevel)(int.TryParse(node.Element("NodeType")?.Value, out var t) ? t : 1),
            Mandatory = Bool(node.Element("Mandatory"), false),
            Multiple = Bool(node.Element("Multiply"), true),
            ReadOnly = Bool(node.Element("Readonly"), false),
            Labels = node.Element("labels")?.Value ?? "",
            Description = node.Element("description")?.Value ?? "",
        };
        n.Children.AddRange(node.Elements("Node").Select(ReadNode));
        return n;
    }

    private static bool Bool(XElement? e, bool missing) =>
        e is null ? missing : e.Value.Trim() is "1" or "true" or "True" or "T";

    public static FieldType ParseFieldType(string? text) => text?.Trim() switch
    {
        "Text" => FieldType.Text,
        "Number" => FieldType.Number,
        "Boolean" => FieldType.Boolean,
        "Date" => FieldType.Date,
        "Picklist" => FieldType.Picklist,
        "Multimedia File" => FieldType.Multimedia,
        _ => FieldType.Undefined,
    };

    public static string FieldTypeName(FieldType type) => type switch
    {
        FieldType.Number => "Number",
        FieldType.Boolean => "Boolean",
        FieldType.Date => "Date",
        FieldType.Picklist => "Picklist",
        FieldType.Multimedia => "Multimedia File",
        _ => "Text",
    };

    // ---- writing ----

    /// <summary>The definition XML as termbases store it, with its schema and template entries.</summary>
    public XElement ToXml()
    {
        var obj = new XElement("Object",
            new XElement("Tree", WriteNode(Structure)),
            new XElement("Languages", Languages.SelectMany(l => new[]
            {
                new XElement("ItemLocale", l.Locale),
                new XElement("ItemText", l.Name),
                new XElement("IsTargetOnly", l.TargetOnly ? "true" : "false"),
            })),
            new XElement("TerminologyFields", Fields.Select(f => new XElement("Node", new XAttribute("ID", "0"),
                Typed("TextChild", "string", f.Name),
                new XElement("Structure",
                    new XElement("Type", FieldTypeName(f.Type)),
                    new XElement("History", f.History ? "T" : "F"),
                    f.Picklist.Select(p => new XElement("PicklistValue", p))),
                f.Description.Length > 0 ? new XElement("Description", f.Description) : null))),
            Typed("Option", "i4", Option.ToString()),
            Typed("CaseSensitive", "boolean", CaseSensitive ? "1" : "0"),
            Typed("IgnoreNonAlpha", "boolean", IgnoreNonAlpha ? "1" : "0"),
            new XElement("TermbaseDescription", Description),
            new XElement("CopyrightText", Copyright));
        foreach (var other in OtherObjectElements) obj.Add(new XElement(other));
        foreach (var name in new[] { "SplashImage", "IconFile", "RefInfo" })
            if (obj.Element(name) is null) obj.Add(new XElement(name));

        return new XElement("Output",
            obj,
            new XElement("Schema", SchemaBuilder.Build(this)),
            new XElement("EmptyEntry", EntryTemplates.Empty(this)),
            new XElement("DummyEntry", EntryTemplates.Dummy(this)),
            new XElement("FullEntry", EntryTemplates.Full(this)),
            new XElement("name", Name),
            new XElement("description", Description));
    }

    private static XElement WriteNode(StructureNode n) =>
        new("Node", new XAttribute("ID", "0"),
            Typed("TextChild", "string", n.Name),
            Typed("NodeType", "i4", ((int)n.Level).ToString()),
            Typed("Mandatory", "boolean", n.Mandatory ? "1" : "0"),
            Typed("Multiply", "boolean", n.Multiple ? "1" : "0"),
            Typed("Readonly", "boolean", n.ReadOnly ? "1" : "0"),
            Typed("labels", "string", n.Labels),
            Typed("description", "string", n.Description),
            n.Children.Select(WriteNode));

    /// <summary>An element with an XDR data type, as the definition XML writes them.</summary>
    private static XElement Typed(string name, string type, string value) =>
        new(name, new XAttribute(XNamespace.Xmlns + "dt", Dt), new XAttribute(Dt + "dt", type), value);
}

/// <summary>
/// A termbase definition without an element every definition has; <see cref="Element"/> names it (Output, Object,
/// Tree or Languages).  The message is English, for the log; the interface words it from the element.
/// </summary>
public sealed class DefinitionFormatException(string element)
    : FormatException(element == "Output" ? "A termbase definition starts with an Output element." : $"The termbase definition has no {element} element.")
{
    public string Element { get; } = element;
}
