using System.Xml.Linq;

namespace Vocabula.Terminology.Definition;

/// <summary>
/// Generates the entry schema a termbase definition carries (<c>Output/Schema/Schema</c>, also stored as the
/// <c>definition</c> system value).  Programs that open termbases validate and edit entries against it.  It is an XDR-style
/// schema: nested <c>ElementType</c>s numbered depth-first from 1, each with an empty <c>description</c> and an
/// <c>Occurences</c> list.  The shape is taken from the schemas in existing termbases, where:
/// <list type="bullet">
/// <item>the entry holds <c>concept</c>, <c>system</c> and <c>transacGrp</c>, then its structure nodes in tree order;</item>
/// <item>a language level is a <c>languageGrp</c> holding <c>language</c> (with the index names and codes), then its nodes;</item>
/// <item>a term level is a <c>termGrp</c> holding <c>term</c> and <c>transacGrp</c>, then its nodes;</item>
/// <item>a field is a <c>descripGrp</c> holding a <c>descrip</c> of the field's data type (<c>string</c>, <c>ui4</c> for a
/// number, <c>date</c>, <c>boolean</c>, <c>enumeration</c> with the picklist values, <c>file</c>), with <c>xref</c> allowed
/// inside; a field that keeps its history also holds a <c>transacGrp</c> after the <c>descrip</c>;</item>
/// <item>a field's <c>type</c> attribute ends with <c>1..</c> for a mandatory field, <c>0..</c> otherwise, then <c>*</c> or
/// <c>1</c> for whether it can repeat.</item>
/// </list>
/// Confirmed against a termbase made in MultiTerm 19 with every field type, mandatory and once-only fields and a field
/// that keeps its history (#12).  Sub-fields are not yet confirmed.
/// </summary>
public static class SchemaBuilder
{
    public const string SchemaName = "Termbase Definition";

    public static XElement Build(TermbaseDefinition def)
    {
        var id = 0;
        XElement Element(string name, string content, string? type = null, params object[] extra)
        {
            var e = new XElement("ElementType", new XAttribute("ID", ++id), new XAttribute("name", name), new XAttribute("content", content), new XAttribute("order", "many"));
            if (type is not null) e.Add(new XAttribute("type", type));
            e.Add(extra.OfType<XAttribute>());
            e.Add(new XElement("description"));
            return e;
        }

        XElement History()
        {
            var group = Element("transacGrp", "eltOnly");
            group.Add(Occurs((0, "*")));
            var transac = Element("transac", "textOnly", "string");
            transac.Add(Occurs((1, "1"), (0, "*")),
                Attribute("type", "enumeration", "origination|modification", (1, "1")));
            var date = Element("date", "textOnly", "date");
            date.Add(Occurs((1, "1"), (0, "*")));
            group.Add(transac, date);
            return group;
        }

        XElement FieldElement(StructureNode node)
        {
            var field = def.Field(node.Name);
            var group = Element("descripGrp", "eltOnly", null, new XAttribute("history", field?.History == true ? "T" : "F"));
            group.Add(Occurs((1, "*")));
            var (dataType, values) = DataType(field);
            var descrip = values is null
                ? Element("descrip", "mixed", dataType)
                : Element("descrip", "mixed", dataType, new XAttribute("values", values));
            descrip.Add(Occurs((1, "1")),
                Attribute("type", "enumeration", node.Name, (1, "1"), (1, "1"), (node.Mandatory ? 1 : 0, node.Multiple ? "*" : "1")));
            var xref = Element("xref", "textOnly", "string");
            xref.Add(Occurs((0, "*")));
            foreach (var link in new[] { "Tlink", "Ulink", "Clink" })
                xref.Add(Attribute(link, "string", null, (1, "1"), (0, "*")));
            descrip.Add(xref);
            group.Add(descrip);
            if (field?.History == true) group.Add(History());
            // Fields inside a field (sub-fields) follow its descrip, as entries hold them; unconfirmed until compared
            // with a termbase that has them.
            foreach (var sub in node.Children.Where(c => c.Level == StructureLevel.Field))
                group.Add(FieldElement(sub));
            return group;
        }

        void AddChildren(XElement parent, StructureNode node)
        {
            foreach (var child in node.Children)
            {
                switch (child.Level)
                {
                    case StructureLevel.Field:
                        parent.Add(FieldElement(child));
                        break;
                    case StructureLevel.Index:
                        var lg = Element("languageGrp", "eltOnly");
                        lg.Add(Occurs((0, "*")));
                        var language = Element("language", "empty");
                        language.Add(Occurs((1, "1")),
                            Attribute("type", "languages", string.Join("|", def.Languages.Select(l => l.Name)), (1, "1"), (0, "*")),
                            Attribute("lang", "locales", string.Join("|", def.Languages.Select(l => l.Locale)), (1, "1"), (0, "*")));
                        lg.Add(language);
                        AddChildren(lg, child);
                        parent.Add(lg);
                        break;
                    case StructureLevel.Term:
                        var tg = Element("termGrp", "eltOnly", null, new XAttribute("readOnly", child.ReadOnly ? "yes" : "no"));
                        tg.Add(Occurs((1, "*")));
                        var term = Element("term", "textOnly", "string");
                        term.Add(Occurs((1, "1")));
                        tg.Add(term, History());
                        AddChildren(tg, child);
                        parent.Add(tg);
                        break;
                }
            }
        }

        var schema = new XElement("Schema", new XAttribute("name", SchemaName));
        var mtf = Element("mtf", "eltOnly");
        var concept = Element("conceptGrp", "eltOnly");
        concept.Add(Occurs((1, "*")));
        var conceptId = Element("concept", "textOnly", "ui4");
        conceptId.Add(Occurs((1, "1")));
        var system = Element("system", "textOnly", "ui4");
        system.Add(Occurs((0, "1")));
        concept.Add(conceptId, system, History());
        AddChildren(concept, def.Structure);
        mtf.Add(concept);
        schema.Add(mtf);
        return schema;
    }

    /// <summary>The <c>descrip</c> data type for a field, and its values for a picklist.</summary>
    private static (string Type, string? Values) DataType(FieldDefinition? field) => field?.Type switch
    {
        FieldType.Picklist => ("enumeration", string.Join("|", field.Picklist)),
        FieldType.Multimedia => ("file", null),
        FieldType.Number => ("ui4", null),
        FieldType.Date => ("date", null),
        FieldType.Boolean => ("boolean", null),
        _ => ("string", null),
    };

    private static XElement Occurs(params (int Min, string Max)[] levels) =>
        new("Occurences", levels.Select(l => new XElement("Level", new XAttribute("minOccurs", l.Min), new XAttribute("maxOccurs", l.Max))));

    private static XElement Attribute(string name, string type, string? values, params (int Min, string Max)[] levels)
    {
        var a = new XElement("AttributeType", new XAttribute("name", name), new XAttribute("type", type));
        if (values is not null) a.Add(new XAttribute("values", values));
        a.Add(new XElement("description"), Occurs(levels));
        return a;
    }
}
