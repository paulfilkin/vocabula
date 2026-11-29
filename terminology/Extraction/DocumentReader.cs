using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using S = DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Vocabula.Terminology.Extraction;

/// <summary>
/// Reads single-language documents for term extraction (#16), read-only: plain text, Word, Excel and PowerPoint files,
/// HTML and XML.  Each paragraph (a line, a cell, a block of HTML, an element's text) is one segment, with no target
/// and no status; splitting into sentences is the extraction's work.  Locations are numbers counted through the
/// document: a line or paragraph, a cell as Sheet1!B4, a slide and paragraph as 3.2.
/// </summary>
public static partial class DocumentReader
{
    /// <summary>The document's segments.  <paramref name="document"/> names the document in each segment.</summary>
    public static IEnumerable<SourceSegment> Read(string path, string? document = null)
    {
        SourceFiles.MustExist(path);
        var name = document ?? Path.GetFileName(path);
        var texts = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".txt" => Lines(path),
            ".docx" => Word(path),
            ".xlsx" => Excel(path),
            ".pptx" => PowerPoint(path),
            ".htm" or ".html" => Html(path),
            ".xml" => Xml(path),
            _ => throw new SourceException(SourceError.NotASource, path),
        };
        return Segments(texts, path, name);
    }

    private static IEnumerable<SourceSegment> Segments(IEnumerable<(string Location, string Text)> texts, string path, string document)
    {
        using var e = texts.GetEnumerator();
        while (true)
        {
            try
            {
                if (!e.MoveNext()) yield break;
            }
            catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or XmlException or FileFormatException)
            {
                throw new SourceException(SourceError.Unreadable, [path, ex.Message], ex);
            }
            var text = SourceFiles.Clean(e.Current.Text);
            if (text.Length > 0) yield return new SourceSegment(document, e.Current.Location, text, null, SegmentStatus.NoStatus, false);
        }
    }

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static IEnumerable<(string, string)> Lines(string path)
    {
        var n = 0;
        foreach (var line in SourceFiles.ReadText(path).Split('\n'))
            yield return (Number(++n), line);
    }

    // Word: the body (tables and text boxes included), then headers, footers, footnotes and endnotes.  Deleted and
    // moved-away text in tracked changes, and field codes, are left out.
    private static IEnumerable<(string, string)> Word(string path)
    {
        using var doc = WordprocessingDocument.Open(path, false);
        var main = doc.MainDocumentPart;
        if (main is null) yield break;
        var roots = new List<OpenXmlElement?> { main.Document?.Body };
        roots.AddRange(main.HeaderParts.Select(p => (OpenXmlElement?)p.Header));
        roots.AddRange(main.FooterParts.Select(p => (OpenXmlElement?)p.Footer));
        roots.Add(main.FootnotesPart?.Footnotes);
        roots.Add(main.EndnotesPart?.Endnotes);
        var n = 0;
        foreach (var root in roots.OfType<OpenXmlElement>())
        foreach (var paragraph in root.Descendants<W.Paragraph>())
        {
            var sb = new StringBuilder();
            WordText(paragraph, sb);
            yield return (Number(++n), sb.ToString());
        }
    }

    /// <summary>A Word paragraph's own text: a paragraph inside it (in a text box) is a segment of its own.</summary>
    private static void WordText(OpenXmlElement element, StringBuilder sb)
    {
        foreach (var child in element.ChildElements)
        {
            switch (child)
            {
                case W.Paragraph:
                case W.MoveFrom:
                case W.MoveFromRun:
                case W.Deleted:
                case W.DeletedRun:
                    break;
                case W.Text t:
                    sb.Append(t.Text);
                    break;
                case W.TabChar or W.Break or W.CarriageReturn:
                    sb.Append(' ');
                    break;
                case W.NoBreakHyphen:
                    sb.Append('-');
                    break;
                default:
                    WordText(child, sb);
                    break;
            }
        }
    }

    // Excel: every sheet's text cells, in sheet order, read a row at a time.  Numbers, dates and Booleans are left out.
    private static IEnumerable<(string, string)> Excel(string path)
    {
        using var doc = SpreadsheetDocument.Open(path, false);
        var workbook = doc.WorkbookPart;
        if (workbook?.Workbook?.Sheets is null) yield break;
        var shared = workbook.SharedStringTablePart?.SharedStringTable?.Elements<S.SharedStringItem>().Select(ItemText).ToList() ?? [];
        foreach (var sheet in workbook.Workbook.Sheets.Elements<S.Sheet>())
        {
            if (sheet.Id?.Value is not { } id || workbook.GetPartById(id) is not WorksheetPart part) continue;
            var sheetName = sheet.Name?.Value ?? "";
            using var reader = OpenXmlReader.Create(part);
            while (reader.Read())
            {
                if (reader.ElementType != typeof(S.Cell) || !reader.IsStartElement) continue;
                var cell = (S.Cell)reader.LoadCurrentElement()!;
                var text = CellText(cell, shared);
                if (text is not null) yield return (sheetName + "!" + cell.CellReference?.Value, text);
            }
        }
    }

    private static string? CellText(S.Cell cell, List<string> shared)
    {
        var type = cell.DataType?.Value;
        if (type == S.CellValues.SharedString)
            return int.TryParse(cell.CellValue?.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < shared.Count ? shared[i] : null;
        if (type == S.CellValues.InlineString) return cell.InlineString is { } inline ? ItemText(inline) : null;
        if (type == S.CellValues.String) return cell.CellValue?.Text;
        return null;
    }

    /// <summary>A shared or inline string's text, rich text runs joined, phonetic readings left out.</summary>
    private static string ItemText(OpenXmlElement item)
    {
        var sb = new StringBuilder();
        foreach (var t in item.Descendants<S.Text>())
            if (t.Ancestors<S.PhoneticRun>().FirstOrDefault() is null) sb.Append(t.Text);
        return sb.ToString();
    }

    // PowerPoint: each slide's paragraphs in slide order, then its notes.
    private static IEnumerable<(string, string)> PowerPoint(string path)
    {
        using var doc = PresentationDocument.Open(path, false);
        var presentation = doc.PresentationPart;
        if (presentation?.Presentation?.SlideIdList is null) yield break;
        var slideNumber = 0;
        foreach (var slideId in presentation.Presentation.SlideIdList.Elements<DocumentFormat.OpenXml.Presentation.SlideId>())
        {
            slideNumber++;
            if (slideId.RelationshipId?.Value is not { } id || presentation.GetPartById(id) is not SlidePart slide) continue;
            var paragraphs = new List<OpenXmlElement>();
            if (slide.Slide is { } s) paragraphs.AddRange(s.Descendants<A.Paragraph>());
            if (slide.NotesSlidePart?.NotesSlide is { } notes) paragraphs.AddRange(notes.Descendants<A.Paragraph>());
            var n = 0;
            foreach (var paragraph in paragraphs)
            {
                var sb = new StringBuilder();
                foreach (var e in paragraph.Descendants())
                {
                    if (e is A.Text t) sb.Append(t.Text);
                    else if (e is A.Break) sb.Append(' ');
                }
                yield return (Number(slideNumber) + "." + Number(++n), sb.ToString());
            }
        }
    }

    // HTML: the text between block elements, with scripts, styles, comments and the head left out and character
    // references decoded.  HTML is read as text, not parsed, as it needn't be well-formed.
    private static IEnumerable<(string, string)> Html(string path)
    {
        var html = SourceFiles.ReadText(path);
        html = HiddenHtml().Replace(html, " ");
        var n = 0;
        foreach (var block in BlockHtml().Split(html))
            yield return (Number(++n), WebUtility.HtmlDecode(AnyTag().Replace(block, "")));
    }

    [GeneratedRegex(@"<!--.*?-->|<(script|style|head|template|noscript)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HiddenHtml();

    // Non-capturing, as Split would return a captured group among the blocks.
    [GeneratedRegex(@"</?(?:p|div|br|hr|li|ul|ol|dl|dt|dd|h[1-6]|table|tr|td|th|caption|thead|tbody|tfoot|blockquote|pre|section|article|aside|header|footer|nav|main|figure|figcaption|title|body|html|option|label|button|summary|details)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockHtml();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex AnyTag();

    // XML: each element whose text is its own (it has text of its own, or nothing but text) is a segment, its
    // child elements' text included; an element holding only elements is read through.  Attributes are left out.
    private static IEnumerable<(string, string)> Xml(string path)
    {
        XDocument doc;
        using (var reader = XmlReader.Create(path, SdlxliffReader.Settings)) doc = XDocument.Load(reader);
        if (doc.Root is null) yield break;
        var n = 0;
        foreach (var text in XmlTexts(doc.Root)) yield return (Number(++n), text);
    }

    private static IEnumerable<string> XmlTexts(XElement element)
    {
        var hasText = element.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value));
        if (hasText || !element.HasElements)
        {
            // Child elements here are inline markup, so their text joins without a space.
            yield return element.Value;
            yield break;
        }
        foreach (var child in element.Elements())
        foreach (var text in XmlTexts(child))
            yield return text;
    }
}
