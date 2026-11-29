using System.Xml.Linq;
using Vocabula.Terminology.Definition;

namespace Vocabula.Terminology.Storage;

/// <summary>
/// A field of an input model (#65) at one place: the value a new entry starts with, whether it must be filled in
/// (stricter than the definition only, never looser) and whether a field with a value can be changed.
/// </summary>
public sealed record InputModelField(string Name, DefinitionUsage.Place Place, string Value = "", bool Required = false, bool ReadOnly = false);

/// <summary>
/// An input model saved in a termbase (#65): its catalogue number, name, description and fields.  New entries start
/// with its fields and values, in vocabula and, when the model is chosen there, in Trados Studio's termbase viewer.
/// </summary>
public sealed record TermbaseInputModel(long Id, string Name, string Description, IReadOnlyList<InputModelField> Fields)
{
    /// <summary>The model's field at a place, or null.</summary>
    public InputModelField? Field(string name, DefinitionUsage.Place place) =>
        Fields.FirstOrDefault(f => f.Place == place && f.Name == name);

    /// <summary>The fields at a place, in the model's order.</summary>
    public IEnumerable<InputModelField> At(DefinitionUsage.Place place) => Fields.Where(f => f.Place == place);

    /// <summary>The definition with the model's required fields mandatory, for checking an entry before it is saved.</summary>
    public TermbaseDefinition Require(TermbaseDefinition definition) => InputModelXml.Narrow(definition, Fields, keepOthers: true);
}

/// <summary>
/// The body of an input model, as Trados Studio reads it (research 8.8, <c>InputModelXmlProcessor</c>): the definition
/// XML cut down to the model's fields, whose schema gives each field's <c>descrip</c> element type a <c>default</c>
/// (the starting value) and <c>readOnly</c> (<c>yes</c> or <c>no</c>), and its <c>minOccurs</c> 1 when it is required.
/// Studio's reader expects both attributes on every field of the schema, sub-fields included, and finds them by
/// position (description, occurrences, then the element), as <see cref="SchemaBuilder"/> writes them.
/// </summary>
public static class InputModelXml
{
    /// <summary>The input model every termbase has, holding the definition; Studio passes over it, and so does vocabula.</summary>
    public const string DefaultName = "Default input model";

    /// <summary>
    /// The definition with the model's fields made mandatory where required and read-only where so; with
    /// <paramref name="keepOthers"/> false, the fields at the entry, language and term levels that the model hasn't are
    /// left out (sub-fields of a field kept go with it).
    /// </summary>
    public static TermbaseDefinition Narrow(TermbaseDefinition definition, IReadOnlyList<InputModelField> fields, bool keepOthers)
    {
        var def = definition.Clone();
        void Level(StructureNode? level, DefinitionUsage.Place place)
        {
            if (level is null) return;
            foreach (var node in level.Children.Where(c => c.Level == StructureLevel.Field).ToList())
            {
                var field = fields.FirstOrDefault(f => f.Place == place && f.Name == node.Name);
                if (field is null)
                {
                    if (!keepOthers) level.Children.Remove(node);
                    continue;
                }
                node.Mandatory |= field.Required;
                node.ReadOnly = field.ReadOnly;
            }
        }
        Level(def.Structure, DefinitionUsage.Place.Entry);
        Level(def.IndexLevel, DefinitionUsage.Place.Language);
        Level(def.TermLevel, DefinitionUsage.Place.Term);
        return def;
    }

    /// <summary>The body to store for a model of these fields, which must be placed where the definition places them.</summary>
    public static string Write(TermbaseDefinition definition, IReadOnlyList<InputModelField> fields)
    {
        var xml = Narrow(definition, fields, keepOthers: false).ToXml();
        var schema = xml.Element("Schema")?.Element("Schema");
        foreach (var (descrip, place, depth) in Descrips(schema))
        {
            var name = FieldName(descrip);
            var field = depth == 0 ? fields.FirstOrDefault(f => f.Place == place && f.Name == name) : null;
            descrip.SetAttributeValue("default", field?.Value ?? "");
            descrip.SetAttributeValue("readOnly", field?.ReadOnly == true ? "yes" : "no");
        }
        return xml.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>The fields of a stored model (sub-fields are not part of a model); none when it has no schema.</summary>
    public static List<InputModelField> Read(string body)
    {
        XElement output;
        try { output = XElement.Parse(body); }
        catch (System.Xml.XmlException) { return []; }
        var list = new List<InputModelField>();
        foreach (var (descrip, place, depth) in Descrips(output.Element("Schema")?.Element("Schema")))
        {
            if (depth > 0 || FieldName(descrip) is not { Length: > 0 } name) continue;
            var occurs = descrip.Elements("AttributeType").FirstOrDefault(a => (string?)a.Attribute("name") == "type")
                ?.Element("Occurences")?.Elements("Level").LastOrDefault();
            list.Add(new InputModelField(name, place,
                (string?)descrip.Attribute("default") ?? "",
                (string?)occurs?.Attribute("minOccurs") == "1",
                (string?)descrip.Attribute("readOnly") == "yes"));
        }
        return list;
    }

    /// <summary>The field's name: the values of its <c>type</c> attribute type.</summary>
    private static string? FieldName(XElement descrip) =>
        (string?)descrip.Elements("AttributeType").FirstOrDefault(a => (string?)a.Attribute("name") == "type")?.Attribute("values");

    /// <summary>
    /// Every field's <c>descrip</c> element type in a schema, with the place of its <c>descripGrp</c> (the entry, a
    /// language or a term, by the group it is in) and its depth (0 for a field at the level, more for a sub-field).
    /// </summary>
    private static IEnumerable<(XElement Descrip, DefinitionUsage.Place Place, int Depth)> Descrips(XElement? schema)
    {
        if (schema is null) yield break;
        static bool Is(XElement e, string name) => e.Name.LocalName == "ElementType" && (string?)e.Attribute("name") == name;

        IEnumerable<(XElement, DefinitionUsage.Place, int)> Groups(XElement parent, DefinitionUsage.Place place, int depth)
        {
            foreach (var child in parent.Elements("ElementType"))
            {
                if (Is(child, "descripGrp"))
                {
                    if (child.Elements("ElementType").FirstOrDefault(e => Is(e, "descrip")) is { } descrip)
                        yield return (descrip, place, depth);
                    foreach (var sub in Groups(child, place, depth + 1)) yield return sub;
                }
                else if (Is(child, "languageGrp"))
                    foreach (var g in Groups(child, DefinitionUsage.Place.Language, 0)) yield return g;
                else if (Is(child, "termGrp"))
                    foreach (var g in Groups(child, DefinitionUsage.Place.Term, 0)) yield return g;
            }
        }

        foreach (var concept in schema.Descendants("ElementType").Where(e => Is(e, "conceptGrp")).Take(1))
            foreach (var d in Groups(concept, DefinitionUsage.Place.Entry, 0)) yield return d;
    }
}
