using System.Xml.Linq;

namespace Vocabula.Terminology.Definition;

/// <summary>
/// The three template entries a termbase definition carries: the empty entry that new entries start from, a sample
/// entry with terms only, and a sample entry with every field, used to preview layouts.  Fields are placed by the
/// structure tree: entry fields before the languages, language fields before the terms, term fields after the term.
/// </summary>
public static class EntryTemplates
{
    private const string SampleUser = "Vocabula";
    private const string SampleDate = "2026-01-01T00:00:00";

    /// <summary>One language group per language with an empty term, and an empty value for each mandatory field.</summary>
    public static XElement Empty(TermbaseDefinition def) => Build(def, sample: false, allFields: false);

    /// <summary>A term and a synonym in every language, with history.</summary>
    public static XElement Dummy(TermbaseDefinition def) => Build(def, sample: true, allFields: false);

    /// <summary>Every field of the structure with sample text, a cross-reference in the first field of each level.</summary>
    public static XElement Full(TermbaseDefinition def) => Build(def, sample: true, allFields: true);

    private static XElement Build(TermbaseDefinition def, bool sample, bool allFields)
    {
        var index = def.Structure.Children.FirstOrDefault(c => c.Level == StructureLevel.Index);
        var term = index?.Children.FirstOrDefault(c => c.Level == StructureLevel.Term);

        var cg = new XElement("conceptGrp");
        if (sample) cg.Add(new XElement("concept", "1"));
        cg.Add(new XElement("system", new XAttribute("type", "entryClass"), "1"));
        if (sample) cg.Add(History());
        cg.Add(Fields(def.Structure, sample, allFields));

        foreach (var lang in def.Languages)
        {
            var lg = new XElement("languageGrp", new XElement("language", new XAttribute("type", lang.Name), new XAttribute("lang", lang.Locale)));
            if (index is not null) lg.Add(Fields(index, sample, allFields));
            var tg = new XElement("termGrp", new XElement("term", sample ? "Sample term" : ""));
            if (term is not null) tg.Add(Fields(term, sample, allFields));
            lg.Add(tg);
            if (sample) lg.Add(new XElement("termGrp", new XElement("term", "Sample synonym")));
            cg.Add(lg);
        }
        return cg;
    }

    private static IEnumerable<XElement> Fields(StructureNode level, bool sample, bool allFields)
    {
        var first = true;
        foreach (var node in level.Children.Where(c => c.Level == StructureLevel.Field))
        {
            if (!(allFields || node.Mandatory)) continue;
            var descrip = new XElement("descrip", new XAttribute("type", node.Name));
            if (sample)
            {
                descrip.Add($"Sample {node.Name}.");
                if (first) descrip.Add(" ", new XElement("xref", new XAttribute("Tlink", "Sample term"), "Sample cross-reference"));
            }
            first = false;
            yield return new XElement("descripGrp", descrip);
        }
    }

    private static IEnumerable<XElement> History() =>
    [
        new XElement("transacGrp", new XElement("transac", new XAttribute("type", "origination"), SampleUser), new XElement("date", SampleDate)),
        new XElement("transacGrp", new XElement("transac", new XAttribute("type", "modification"), SampleUser), new XElement("date", SampleDate)),
    ];
}
