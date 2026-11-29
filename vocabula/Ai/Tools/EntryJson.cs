using System.Text.Json.Nodes;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;

namespace Vocabula.Ai.Tools;

/// <summary>
/// Entries and definitions as the model reads them: plain JSON with names, not MultiTerm's XML.  An entry is its number,
/// its fields, and its languages, each with fields and terms, each term with fields; a field is its name and value, with
/// its links and sub-fields when it has them.  The same shape is what add_entry and update_entry take (TDD 12).
/// </summary>
public static class EntryJson
{
    public static JsonObject Entry(Entry entry, bool history = false)
    {
        var json = new JsonObject { ["entry"] = entry.Id };
        if (entry.EntryClass is { Length: > 0 } entryClass) json["class"] = entryClass;
        if (history && History(entry.Transactions) is { } h) json["history"] = h;
        if (Fields(entry.Fields, history) is { } fields) json["fields"] = fields;
        var languages = new JsonArray();
        foreach (var language in entry.Languages)
        {
            var lang = new JsonObject { ["language"] = language.IndexName, ["code"] = language.Locale };
            if (Fields(language.Fields, history) is { } lf) lang["fields"] = lf;
            var terms = new JsonArray();
            foreach (var term in language.Terms)
            {
                var t = new JsonObject { ["term"] = term.Text };
                if (Fields(term.Fields, history) is { } tf) t["fields"] = tf;
                if (history && History(term.Transactions) is { } th) t["history"] = th;
                terms.Add(t);
            }
            lang["terms"] = terms;
            languages.Add(lang);
        }
        json["languages"] = languages;
        return json;
    }

    private static JsonArray? Fields(IEnumerable<Field> fields, bool history)
    {
        var array = new JsonArray();
        foreach (var field in fields)
        {
            var f = new JsonObject { ["name"] = field.Type, ["value"] = field.Value };
            if (field.MultimediaId is not null || field.PendingFile is not null) f["file"] = true;
            if (field.Links.Count > 0)
                f["links"] = new JsonArray(field.Links.Select(l => (JsonNode)new JsonObject { ["text"] = l.Text, ["kind"] = LinkKind(l.Kind), ["to"] = l.Target }).ToArray());
            if (Fields(field.SubFields, history) is { } sub) f["fields"] = sub;
            if (history && History(field.Transactions) is { } h) f["history"] = h;
            array.Add(f);
        }
        return array.Count == 0 ? null : array;
    }

    private static string LinkKind(string kind) => kind switch
    {
        "Ulink" => "web address",
        "Clink" => "entry",
        "Tlink" => "term",
        _ => kind,
    };

    /// <summary>"created": "2026-11-29T10:04:00 by Paul", and "changed" likewise.</summary>
    private static JsonObject? History(IEnumerable<Transaction> transactions)
    {
        var json = new JsonObject();
        foreach (var t in transactions)
        {
            var key = t.Type switch { "origination" => "created", "modification" => "changed", _ => null };
            if (key is null) continue;
            json[key] = t.User.Length > 0 ? $"{t.DateText} by {t.User}" : t.DateText;
        }
        return json.Count == 0 ? null : json;
    }

    /// <summary>
    /// The definition for the model: each language with its code, and each field with its type, picklist values and
    /// the places the structure puts it (entry, language, term, or inside another field), required and repeatable.
    /// </summary>
    public static JsonArray FieldsOf(TermbaseDefinition definition)
    {
        var places = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        void Walk(StructureNode node, string place)
        {
            foreach (var child in node.Children)
            {
                switch (child.Level)
                {
                    case StructureLevel.Field:
                        if (!places.TryGetValue(child.Name, out var list)) places[child.Name] = list = [];
                        var p = new JsonObject { ["place"] = place };
                        if (child.Mandatory) p["required"] = true;
                        if (!child.Multiple) p["once"] = true;
                        if (child.ReadOnly) p["read_only"] = true;
                        list.Add(p);
                        Walk(child, "inside " + child.Name);
                        break;
                    case StructureLevel.Index:
                        Walk(child, "language");
                        break;
                    case StructureLevel.Term:
                        Walk(child, "term");
                        break;
                }
            }
        }
        Walk(definition.Structure, "entry");
        var fields = new JsonArray();
        foreach (var field in definition.Fields)
        {
            var f = new JsonObject { ["name"] = field.Name, ["type"] = TypeName(field.Type) };
            if (field.Type == FieldType.Picklist) f["values"] = new JsonArray(field.Picklist.Select(v => (JsonNode)v).ToArray());
            if (field.Description.Length > 0) f["description"] = field.Description;
            f["places"] = places.TryGetValue(field.Name, out var at) ? at : [];
            fields.Add(f);
        }
        return fields;
    }

    public static string TypeName(FieldType type) => type switch
    {
        FieldType.Picklist => "picklist",
        FieldType.Date => "date",
        FieldType.Number => "number",
        FieldType.Boolean => "yes/no",
        FieldType.Multimedia => "file",
        _ => "text",
    };
}
