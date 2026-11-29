using System.Xml;
using System.Xml.Linq;

namespace Vocabula.Terminology.Model;

/// <summary>
/// Converts entry XML between the short tags termbases store (<c>cG</c>, <c>lG</c>, <c>tG</c>…) and full MultiTerm XML
/// (<c>conceptGrp</c>, <c>languageGrp</c>, <c>termGrp</c>…).  Only element names change: attributes, text, whitespace,
/// order and elements with no short form (such as <c>xref</c>) are kept as they are, so a conversion both ways gives
/// back the same entry.  Research: Docs/Research/TTB_Format_Findings.md 1.2.
/// </summary>
public static class EntryXml
{
    private static readonly (string Short, string Long)[] Pairs =
    [
        ("cG", "conceptGrp"),
        ("c", "concept"),
        ("sy", "system"),
        ("trG", "transacGrp"),
        ("tr", "transac"),
        ("dt", "date"),
        ("dG", "descripGrp"),
        ("d", "descrip"),
        ("lG", "languageGrp"),
        ("l", "language"),
        ("tG", "termGrp"),
        ("t", "term"),
    ];

    private static readonly Dictionary<string, string> ToLong = Pairs.ToDictionary(p => p.Short, p => p.Long, StringComparer.Ordinal);
    private static readonly Dictionary<string, string> ToShort = Pairs.ToDictionary(p => p.Long, p => p.Short, StringComparer.Ordinal);

    static EntryXml()
    {
        // Some MultiTerm versions wrote "sY" for system.
        ToLong["sY"] = "system";
    }

    /// <summary>Parses stored (short-tag) entry text into a full MultiTerm XML <c>conceptGrp</c> element.</summary>
    public static XElement Expand(string stored)
    {
        var root = Parse(stored);
        Rename(root, ToLong);
        return root;
    }

    /// <summary>Full MultiTerm XML to the short-tag text stored in a termbase.</summary>
    public static string Compress(XElement conceptGrp)
    {
        var copy = new XElement(conceptGrp);
        Rename(copy, ToShort);
        return copy.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Stored text to stored text through the full form; used to check that nothing is lost.</summary>
    internal static string RoundTrip(string stored) => Compress(Expand(stored));

    /// <summary>Parses entry text, keeping whitespace, without DTDs or external resources.</summary>
    public static XElement Parse(string text)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = false,
        };
        using var reader = XmlReader.Create(new StringReader(text.Trim()), settings);
        return XElement.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static void Rename(XElement element, Dictionary<string, string> map)
    {
        foreach (var e in element.DescendantsAndSelf())
        {
            if (e.Name.Namespace == XNamespace.None && map.TryGetValue(e.Name.LocalName, out var name))
                e.Name = name;
        }
    }
}
