using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Vocabula.Terminology.Extraction;

/// <summary>
/// Reads the segments of an SDLXLIFF file (#16), one translation unit at a time, read-only.  Each segment's source
/// comes from its seg-source and its target from the target, matched by the segment's mid.  Tags are taken out (a
/// placeholder becomes a space, a paired tag keeps its text), tracked deletions are left out and insertions kept, and
/// the status and lock come from the segment's sdl:seg.  Units marked translate="no" are skipped.
/// </summary>
public static class SdlxliffReader
{
    private static readonly XNamespace Xliff = "urn:oasis:names:tc:xliff:document:1.2";
    private static readonly XNamespace Sdl = "http://sdl.com/FileTypes/SdlXliff/1.0";

    /// <summary>The source and target languages of the file's first file element (the target null where it has none).</summary>
    public static (string Source, string? Target) Languages(string path)
    {
        SourceFiles.MustExist(path);
        using var stream = File.OpenRead(path);
        return Languages(stream, path);
    }

    /// <inheritdoc cref="Languages(string)"/>
    public static (string Source, string? Target) Languages(Stream stream, string name)
    {
        try
        {
            using var reader = XmlReader.Create(stream, Settings);
            while (reader.Read())
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "file" && reader.NamespaceURI == Xliff.NamespaceName)
                    return (reader.GetAttribute("source-language") ?? "", NullIfEmpty(reader.GetAttribute("target-language")));
        }
        catch (XmlException e) { throw new SourceException(SourceError.Unreadable, [name, e.Message], e); }
        throw new SourceException(SourceError.Unreadable, name, "no file element");
    }

    /// <summary>The file's segments, in order.  <paramref name="document"/> names the document in each segment.</summary>
    public static IEnumerable<SourceSegment> Read(string path, string? document = null)
    {
        SourceFiles.MustExist(path);
        return ReadOpened(() => File.OpenRead(path), path, document ?? Path.GetFileName(path));
    }

    /// <summary>The segments of an SDLXLIFF file in a stream, which is read and disposed as the segments are enumerated.</summary>
    public static IEnumerable<SourceSegment> Read(Func<Stream> open, string name, string document) => ReadOpened(open, name, document);

    private static IEnumerable<SourceSegment> ReadOpened(Func<Stream> open, string name, string document)
    {
        using var stream = open();
        using var reader = XmlReader.Create(stream, Settings);
        while (true)
        {
            XElement? unit;
            try
            {
                unit = NextUnit(reader);
            }
            catch (XmlException e) { throw new SourceException(SourceError.Unreadable, [name, e.Message], e); }
            if (unit is null) yield break;
            foreach (var segment in Segments(unit, document)) yield return segment;
        }
    }

    /// <summary>The next trans-unit element, or null at the end of the file.</summary>
    private static XElement? NextUnit(XmlReader reader)
    {
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "trans-unit" && reader.NamespaceURI == Xliff.NamespaceName)
                return (XElement)XNode.ReadFrom(reader);
            reader.Read();
        }
        return null;
    }

    private static IEnumerable<SourceSegment> Segments(XElement unit, string document)
    {
        if ((string?)unit.Attribute("translate") == "no") yield break;
        var segSource = unit.Element(Xliff + "seg-source");
        if (segSource is null) yield break;
        if (!SegmentMarks(segSource).Any())
        {
            // Not segmented (Studio's copy in the source language): the unit is one segment.
            var whole = Text(segSource);
            if (whole.Length > 0)
                yield return new SourceSegment(document, (string?)unit.Attribute("id") ?? "", whole,
                    unit.Element(Xliff + "target") is { } t0 ? NullIfEmpty(Text(t0)) : null, SegmentStatus.NotTranslated, false);
            yield break;
        }

        var targets = new Dictionary<string, XElement>();
        if (unit.Element(Xliff + "target") is { } target)
            foreach (var m in SegmentMarks(target))
                if ((string?)m.Attribute("mid") is { } mid) targets.TryAdd(mid, m);

        var defs = new Dictionary<string, XElement>();
        if (unit.Element(Sdl + "seg-defs") is { } segDefs)
            foreach (var s in segDefs.Elements(Sdl + "seg"))
                if ((string?)s.Attribute("id") is { } id) defs.TryAdd(id, s);

        foreach (var mark in SegmentMarks(segSource))
        {
            var mid = (string?)mark.Attribute("mid") ?? "";
            var source = Text(mark);
            if (source.Length == 0) continue;
            var targetText = targets.TryGetValue(mid, out var t) ? NullIfEmpty(Text(t)) : null;
            defs.TryGetValue(mid, out var def);
            yield return new SourceSegment(document, mid, source, targetText, StatusOf(def), (string?)def?.Attribute("locked") == "true");
        }
    }

    /// <summary>The segment marks in a seg-source or target, which paired tags may wrap.</summary>
    private static IEnumerable<XElement> SegmentMarks(XElement container) =>
        container.Descendants(Xliff + "mrk").Where(m => (string?)m.Attribute("mtype") == "seg");

    private static SegmentStatus StatusOf(XElement? def) => (string?)def?.Attribute("conf") switch
    {
        "Draft" => SegmentStatus.Draft,
        "Translated" => SegmentStatus.Translated,
        "RejectedTranslation" => SegmentStatus.TranslationRejected,
        "ApprovedTranslation" => SegmentStatus.TranslationApproved,
        "RejectedSignOff" => SegmentStatus.SignOffRejected,
        "ApprovedSignOff" => SegmentStatus.SignedOff,
        _ => SegmentStatus.NotTranslated,
    };

    /// <summary>A segment mark's text, cleaned (see <see cref="SourceFiles.Clean"/>).</summary>
    internal static string Text(XElement mark)
    {
        var sb = new StringBuilder();
        Append(mark, sb);
        return SourceFiles.Clean(sb.ToString());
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
                case XElement e when e.Name.LocalName is "x" or "bx" or "ex" or "ph":
                    // A placeholder stands between words more often than inside one.
                    sb.Append(' ');
                    break;
                case XElement e when e.Name.LocalName == "mrk" && ((string?)e.Attribute("mtype"))?.EndsWith("-deleted", StringComparison.Ordinal) == true:
                    // A tracked deletion (x-sdl-deleted) or a deletion in review feedback: not part of the text.
                    break;
                case XElement e when e.Name.LocalName == "sub":
                    break;
                case XElement e:
                    // Paired tags, insertions, comments, locked content and anything else keep their text.
                    Append(e, sb);
                    break;
            }
        }
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    internal static readonly XmlReaderSettings Settings = new()
    {
        DtdProcessing = DtdProcessing.Ignore,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        CloseInput = false,
    };
}
