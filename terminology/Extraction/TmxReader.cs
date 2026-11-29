using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Vocabula.Terminology.Extraction;

/// <summary>
/// Reads a TMX file (#16), one translation unit at a time, read-only.  A file may hold more than two languages, so the
/// caller names the two to read.  Inline codes (bpt, ept, it, ph, ut) are taken out with their native code, a
/// placeholder becoming a space; hi keeps its text and sub is left out.  Language codes are matched without regard
/// to case, and TMX 1.1's lang attribute is read as well as xml:lang.
/// </summary>
public static class TmxReader
{
    private static readonly XNamespace XmlNs = XNamespace.Xml;

    /// <summary>Every language the file's translation units use, the header's source language first, in the file's own spelling.</summary>
    public static IReadOnlyList<string> Languages(string path)
    {
        SourceFiles.MustExist(path);
        var languages = new List<string>();
        void Add(string? code)
        {
            if (!string.IsNullOrEmpty(code) && code != "*all*" && !languages.Contains(code, StringComparer.OrdinalIgnoreCase)) languages.Add(code);
        }
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = XmlReader.Create(stream, SdlxliffReader.Settings);
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                if (reader.LocalName == "header") Add(reader.GetAttribute("srclang"));
                else if (reader.LocalName == "tuv") Add(LanguageOf(reader));
            }
        }
        catch (XmlException e) { throw new SourceException(SourceError.Unreadable, [path, e.Message], e); }
        return languages;
    }

    /// <summary>
    /// The file's segments in <paramref name="source"/>, with their translation in <paramref name="target"/> (null for
    /// a single-language read, or where a unit has none).  Units with no text in the source language are skipped.
    /// </summary>
    public static IEnumerable<SourceSegment> Read(string path, string source, string? target, string? document = null)
    {
        SourceFiles.MustExist(path);
        return ReadFile(path, source, target, document ?? Path.GetFileName(path));
    }

    private static IEnumerable<SourceSegment> ReadFile(string path, string source, string? target, string document)
    {
        using var stream = File.OpenRead(path);
        using var reader = XmlReader.Create(stream, SdlxliffReader.Settings);
        var number = 0;
        while (true)
        {
            XElement? unit;
            try
            {
                unit = NextUnit(reader);
            }
            catch (XmlException e) { throw new SourceException(SourceError.Unreadable, [path, e.Message], e); }
            if (unit is null) yield break;
            number++;
            var sourceText = SegmentIn(unit, source);
            if (string.IsNullOrEmpty(sourceText)) continue;
            var targetText = target is null ? null : SegmentIn(unit, target);
            yield return new SourceSegment(document, number.ToString(System.Globalization.CultureInfo.InvariantCulture), sourceText,
                string.IsNullOrEmpty(targetText) ? null : targetText, SegmentStatus.NoStatus, false);
        }
    }

    private static XElement? NextUnit(XmlReader reader)
    {
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "tu") return (XElement)XNode.ReadFrom(reader);
            reader.Read();
        }
        return null;
    }

    /// <summary>The cleaned text of the unit's first variant in the language, or null where it has none.</summary>
    private static string? SegmentIn(XElement unit, string language)
    {
        foreach (var tuv in unit.Elements().Where(e => e.Name.LocalName == "tuv"))
        {
            var code = (string?)tuv.Attribute(XmlNs + "lang") ?? (string?)tuv.Attribute("lang");
            if (!string.Equals(code, language, StringComparison.OrdinalIgnoreCase)) continue;
            if (tuv.Elements().FirstOrDefault(e => e.Name.LocalName == "seg") is not { } seg) return null;
            var sb = new StringBuilder();
            Append(seg, sb);
            return SourceFiles.Clean(sb.ToString());
        }
        return null;
    }

    private static void Append(XElement element, StringBuilder sb)
    {
        foreach (var node in element.Nodes())
        {
            switch (node)
            {
                case XText text:
                    sb.Append(text.Value);
                    break;
                case XElement e when e.Name.LocalName == "hi":
                    Append(e, sb);
                    break;
                case XElement e when e.Name.LocalName is "ph" or "it" or "ut":
                    sb.Append(' ');
                    break;
                default:
                    // bpt, ept and sub: native code, or text that isn't part of the segment.
                    break;
            }
        }
    }

    private static string? LanguageOf(XmlReader reader) => reader.GetAttribute("xml:lang") ?? reader.GetAttribute("lang");
}
