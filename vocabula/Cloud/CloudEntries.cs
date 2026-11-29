using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Vocabula.Terminology.Model;

namespace Vocabula.Cloud;

/// <summary>
/// A cloud entry's JSON and a .ttb entry (TDD 13.3).  Reading goes through the shape the cloud's own export has, so the
/// download mapping (<see cref="CloudDownload.ToEntry"/>) does the rest; writing goes through the shape its import takes
/// (<see cref="CloudMapping.ForImport"/>), then into JSON.  The rules of a PUT, found against the service
/// (Docs/Research/Trados_Cloud_API.md): a language the entry already has keeps its id or the PUT is refused, a field
/// value needs its field's id and name, terms are made again.
/// </summary>
public static class CloudEntries
{
    private static string Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    private static IEnumerable<JsonNode> Items(JsonNode? list) => (list as JsonArray)?.Where(n => n is not null).Select(n => n!) ?? [];

    /// <summary>
    /// A cloud entry as the cloud's MultiTerm XML export writes it: languages by code in capitals, fields by name, the
    /// term's status as <c>SYSTEM TermStatus</c>, and the entry's history from its dates and users.
    /// </summary>
    public static XElement ToExportShape(JsonNode entry, IReadOnlyDictionary<string, string> fieldNames)
    {
        var concept = new XElement("conceptGrp", new XElement("concept", "-1"));
        foreach (var (type, user, date) in new[] { ("origination", "createdBy", "createdAt"), ("modification", "lastModifiedBy", "lastModifiedAt") })
            if (DateTime.TryParse(Text(entry[date]), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var when))
                concept.Add(new XElement("transacGrp", new XElement("transac", new XAttribute("type", type), Text(entry[user]?["name"])),
                    new XElement("date", when.ToLocalTime().ToString(Transaction.DateFormat, System.Globalization.CultureInfo.InvariantCulture))));
        AddValues(concept, entry["termbaseFieldValues"], fieldNames);
        foreach (var language in Items(entry["languages"]))
        {
            var code = Text(language["language"]?["languageCode"]);
            var group = new XElement("languageGrp", new XElement("language", new XAttribute("type", Text(language["language"]?["englishName"])), new XAttribute("lang", code.ToUpperInvariant())));
            AddValues(group, language["termbaseFieldValues"], fieldNames);
            foreach (var term in Items(language["terms"]))
            {
                var t = new XElement("termGrp", new XElement("term", Text(term["text"])));
                if (Text(term["systemStatus"]) is { Length: > 0 } status)
                    t.Add(new XElement("descripGrp", new XElement("descrip", new XAttribute("type", CloudMapping.SystemStatus), status)));
                AddValues(t, term["termbaseFieldValues"], fieldNames);
                group.Add(t);
            }
            concept.Add(group);
        }
        return concept;
    }

    private static void AddValues(XElement to, JsonNode? values, IReadOnlyDictionary<string, string> fieldNames)
    {
        foreach (var v in Items(values))
        {
            var name = fieldNames.TryGetValue(Text(v["termbaseFieldId"]), out var known) ? known : Text(v["name"]);
            if (name.Length > 0) to.Add(new XElement("descripGrp", new XElement("descrip", new XAttribute("type", name), Text(v["value"]))));
        }
    }

    /// <summary>
    /// What an entry holds in the cloud, as a fingerprint: its values, languages, terms and statuses, not ids, dates or
    /// users.  Two reads of an unchanged entry give the same; a change anywhere gives another.
    /// </summary>
    public static string Hash(JsonNode entry)
    {
        var text = new StringBuilder();
        void Values(JsonNode? values)
        {
            foreach (var v in Items(values)) text.Append('[').Append(Text(v["termbaseFieldId"])).Append('=').Append(Text(v["value"])).Append(']');
        }
        Values(entry["termbaseFieldValues"]);
        foreach (var language in Items(entry["languages"]).OrderBy(l => Text(l["language"]?["languageCode"]), StringComparer.OrdinalIgnoreCase))
        {
            text.Append("\n{").Append(Text(language["language"]?["languageCode"]).ToLowerInvariant());
            Values(language["termbaseFieldValues"]);
            foreach (var term in Items(language["terms"]))
            {
                text.Append("\n<").Append(Text(term["text"])).Append('|').Append(Text(term["systemStatus"]));
                Values(term["termbaseFieldValues"]);
            }
        }
        return Fingerprint(text.ToString());
    }

    /// <summary>A short fingerprint of a text (SHA-256, Base64).</summary>
    public static string Fingerprint(string text) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>
    /// A .ttb entry as the cloud takes it in a POST or PUT.  <paramref name="languageIds"/> are the cloud entry's language
    /// ids by code as it is now (for a PUT; null for a POST).  <paramref name="renamed"/> are the fields a download named
    /// otherwise (<see cref="CloudDownload.Renamed"/>), so their values go back to the cloud's field.  Values for fields
    /// the cloud termbase doesn't have are left out and counted.
    /// </summary>
    public static JsonObject ToJson(Entry entry, CloudTermbase termbase, CloudUpload upload, IReadOnlyDictionary<string, string>? languageIds,
        IReadOnlyDictionary<(string Level, string Name), string> renamed, UploadCounts counts)
    {
        var xml = CloudMapping.ForImport(entry, upload, counts);
        // By the name the .ttb gives each field at its level.
        var fields = termbase.Fields.GroupBy(f => (f.Level, renamed.TryGetValue((f.Level, f.Name), out var ttb) ? ttb : f.Name)).ToDictionary(g => g.Key, g => g.First());
        var json = new JsonObject { ["termbaseFieldValues"] = Values(xml, "entry", fields, counts) };
        var languages = new JsonArray();
        foreach (var lg in xml.Elements("languageGrp"))
        {
            var lang = (string?)lg.Element("language")?.Attribute("lang") ?? "";
            var code = termbase.Languages.FirstOrDefault(l => string.Equals(l.Code, lang, StringComparison.OrdinalIgnoreCase))?.Code;
            if (code is null)
            {
                counts.LanguagesLeftOut++;
                continue;
            }
            var language = new JsonObject();
            if (languageIds is not null && languageIds.TryGetValue(code, out var id)) language["id"] = id;
            language["language"] = new JsonObject { ["languageCode"] = code };
            language["termbaseFieldValues"] = Values(lg, "language", fields, counts);
            var terms = new JsonArray();
            foreach (var tg in lg.Elements("termGrp"))
            {
                var term = new JsonObject { ["text"] = tg.Element("term")?.Value ?? "" };
                var status = tg.Elements("descripGrp").Select(g => g.Element("descrip")).FirstOrDefault(d => (string?)d?.Attribute("type") == CloudMapping.SystemStatus);
                if (status is not null && status.Value.Trim().Length > 0) term["systemStatus"] = status.Value.Trim().ToLowerInvariant();
                term["termbaseFieldValues"] = Values(tg, "term", fields, counts);
                terms.Add(term);
            }
            language["terms"] = terms;
            languages.Add(language);
        }
        json["languages"] = languages;
        return json;
    }

    private static JsonArray Values(XElement level, string name, Dictionary<(string, string), CloudField> fields, UploadCounts counts)
    {
        var values = new JsonArray();
        foreach (var d in level.Elements("descripGrp").Select(g => g.Element("descrip")).OfType<XElement>())
        {
            var type = (string?)d.Attribute("type") ?? "";
            if (type == CloudMapping.SystemStatus) continue;
            if (!fields.TryGetValue((name, type), out var field))
            {
                counts.LeftOutValues++;
                continue;
            }
            values.Add(new JsonObject { ["termbaseFieldId"] = field.Id, ["name"] = field.Name, ["value"] = d.Value });
        }
        return values;
    }

    /// <summary>A cloud entry's language ids by code, for a PUT that keeps them.</summary>
    public static Dictionary<string, string> LanguageIds(JsonNode entry) =>
        Items(entry["languages"]).Where(l => Text(l["id"]).Length > 0)
            .GroupBy(l => Text(l["language"]?["languageCode"]), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Text(g.First()["id"]), StringComparer.OrdinalIgnoreCase);

    public static string IdOf(JsonNode entry) => Text(entry["id"]);
}
