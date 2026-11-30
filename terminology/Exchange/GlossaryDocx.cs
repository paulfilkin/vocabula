using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Vocabula.Terminology.Model;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Vocabula.Terminology.Exchange;

/// <summary>
/// Writes a glossary document as Word (.docx) (#18): the cover page (its own section, without the running header), a
/// contents page (a TOC field Word fills when the document is opened), letter headings (Heading 1, so they make the
/// contents), and the entries as a dictionary or a table.  Everything goes through named styles (Title, Subtitle,
/// Heading 1, Glossary Term, Glossary Language, Glossary Label, Glossary Forbidden), so the document can be restyled in
/// Word.  Right-to-left languages are set right to left, and every run carries its language.
/// </summary>
public static class GlossaryDocx
{
    private const long EmuPerPixel = 9525;
    private const int TwipsPerCm = 567;

    /// <summary>Writes the document.  <paramref name="files"/> gives a stored picture by its id; <paramref name="logo"/> is the cover's picture file, or null.</summary>
    public static void Write(string path, GlossaryLayout layout, GlossaryContent content, GlossaryWords words, Func<int, StoredFile?> files, byte[]? logo, DateTime now)
    {
        using var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = doc.AddMainDocumentPart();
        main.Document = new W.Document(new W.Body());
        var body = main.Document.Body!;
        var writer = new Writer(main, layout, words, files);
        AddStyles(main, layout);
        if (layout.Contents)
        {
            var settings = main.AddNewPart<DocumentSettingsPart>();
            settings.Settings = new W.Settings(new W.UpdateFieldsOnOpen { Val = true });
        }

        // The cover, a section of its own without the header.
        if (layout.Cover)
        {
            writer.Cover(body, logo, now);
            body.Append(new W.Paragraph(new W.ParagraphProperties(writer.Section(header: false))));
        }
        if (layout.Contents)
        {
            body.Append(writer.Para(words.Contents, "TOCHeading"));
            body.Append(writer.Toc(content));
            body.Append(new W.Paragraph(new W.Run(new W.Break { Type = W.BreakValues.Page })));
        }
        writer.Entries(body, content);
        body.Append(writer.Section(header: true));
        main.Document.Save();
    }

    private static string Hex(string colour) => colour.TrimStart('#').Length == 6 ? colour.TrimStart('#').ToUpperInvariant() : "1F4E79";

    private static string HalfPoints(double points) => Math.Round(points * 2).ToString(CultureInfo.InvariantCulture);

    private static void AddStyles(MainDocumentPart main, GlossaryLayout layout)
    {
        var colour = Hex(layout.Colour);
        var part = main.AddNewPart<StyleDefinitionsPart>();
        W.RunFonts Fonts() => new() { Ascii = layout.Font, HighAnsi = layout.Font, ComplexScript = layout.Font, EastAsia = layout.Font };
        W.Style Paragraph(string id, string name, string? basedOn, W.StyleRunProperties run, W.StyleParagraphProperties? para = null, bool quick = true)
        {
            var s = new W.Style { Type = W.StyleValues.Paragraph, StyleId = id };
            s.Append(new W.StyleName { Val = name });
            if (basedOn is not null) s.Append(new W.BasedOn { Val = basedOn });
            if (quick) s.Append(new W.PrimaryStyle());
            if (para is not null) s.Append(para);
            s.Append(run);
            return s;
        }
        W.Style Character(string id, string name, W.StyleRunProperties run)
        {
            var s = new W.Style { Type = W.StyleValues.Character, StyleId = id };
            s.Append(new W.StyleName { Val = name }, new W.PrimaryStyle(), run);
            return s;
        }
        var size = HalfPoints(layout.FontSize);
        part.Styles = new W.Styles(
            new W.DocDefaults(
                new W.RunPropertiesDefault(new W.RunPropertiesBaseStyle(Fonts(), new W.FontSize { Val = size }, new W.FontSizeComplexScript { Val = size })),
                new W.ParagraphPropertiesDefault(new W.ParagraphPropertiesBaseStyle(new W.SpacingBetweenLines { After = "60", Line = "264", LineRule = W.LineSpacingRuleValues.Auto }))),
            Paragraph("Normal", "Normal", null, new W.StyleRunProperties()),
            Paragraph("Title", "Title", "Normal",
                new W.StyleRunProperties(new W.Bold(), new W.Color { Val = colour }, new W.FontSize { Val = HalfPoints(layout.FontSize * 3) }),
                new W.StyleParagraphProperties(new W.SpacingBetweenLines { Before = "2400", After = "240" })),
            Paragraph("Subtitle", "Subtitle", "Normal",
                new W.StyleRunProperties(new W.Color { Val = "595959" }, new W.FontSize { Val = HalfPoints(layout.FontSize * 1.6) }),
                new W.StyleParagraphProperties(new W.SpacingBetweenLines { After = "600" })),
            Paragraph("CoverLine", "Glossary Cover Line", "Normal", new W.StyleRunProperties(new W.FontSize { Val = HalfPoints(layout.FontSize * 1.2) }),
                new W.StyleParagraphProperties(new W.SpacingBetweenLines { After = "80" })),
            Paragraph("Heading1", "heading 1", "Normal",
                new W.StyleRunProperties(new W.Bold(), new W.Color { Val = colour }, new W.FontSize { Val = HalfPoints(layout.FontSize * 2) }),
                new W.StyleParagraphProperties(new W.KeepNext(), new W.ParagraphBorders(new W.BottomBorder { Val = W.BorderValues.Single, Size = 6, Space = 1, Color = colour }),
                    new W.SpacingBetweenLines { Before = "360", After = "120" }, new W.OutlineLevel { Val = 0 })),
            Paragraph("TOCHeading", "TOC Heading", "Heading1", new W.StyleRunProperties(), new W.StyleParagraphProperties(new W.OutlineLevel { Val = 9 })),
            Paragraph("TOC1", "toc 1", "Normal", new W.StyleRunProperties(), quick: false),
            Paragraph("GlossaryTerm", "Glossary Term", "Normal",
                new W.StyleRunProperties(new W.Bold(), new W.Color { Val = colour }, new W.FontSize { Val = HalfPoints(layout.TermSize) }, new W.FontSizeComplexScript { Val = HalfPoints(layout.TermSize) }),
                new W.StyleParagraphProperties(new W.KeepNext(), new W.SpacingBetweenLines { Before = "200", After = "40" })),
            Paragraph("GlossaryLanguageLine", "Glossary Language Line", "Normal", new W.StyleRunProperties(),
                new W.StyleParagraphProperties(new W.SpacingBetweenLines { After = "40" }, new W.Indentation { Left = "360" })),
            Paragraph("GlossaryField", "Glossary Field", "Normal", new W.StyleRunProperties(),
                new W.StyleParagraphProperties(new W.SpacingBetweenLines { After = "40" }, new W.Indentation { Left = "360" })),
            Paragraph("GlossaryTableHeading", "Glossary Table Heading", "Normal", new W.StyleRunProperties(new W.Bold(), new W.Color { Val = "FFFFFF" }), quick: false),
            Paragraph("Header", "header", "Normal", new W.StyleRunProperties(new W.Color { Val = "7F7F7F" }, new W.FontSize { Val = HalfPoints(layout.FontSize * 0.9) }), quick: false),
            Paragraph("Footer", "footer", "Normal", new W.StyleRunProperties(new W.Color { Val = "7F7F7F" }, new W.FontSize { Val = HalfPoints(layout.FontSize * 0.9) }),
                new W.StyleParagraphProperties(new W.Justification { Val = W.JustificationValues.Center }), quick: false),
            Character("GlossaryLanguage", "Glossary Language", new W.StyleRunProperties(new W.SmallCaps(), new W.Color { Val = colour })),
            Character("GlossaryLabel", "Glossary Label", new W.StyleRunProperties(new W.Italic(), new W.Color { Val = "595959" })),
            Character("GlossaryTermInline", "Glossary Term Inline", new W.StyleRunProperties(new W.Bold())),
            Character("GlossaryForbidden", "Glossary Forbidden", new W.StyleRunProperties(new W.Strike(), new W.Color { Val = "9C2A1F" })),
            Character("Hyperlink", "Hyperlink", new W.StyleRunProperties(new W.Color { Val = colour })));
    }

    /// <summary>Builds the document's parts; one per document.</summary>
    private sealed class Writer(MainDocumentPart main, GlossaryLayout layout, GlossaryWords words, Func<int, StoredFile?> files)
    {
        private uint _pictures;
        private int _bookmarks;
        private readonly Dictionary<string, string> _letterBookmarks = [];

        // ---- runs and paragraphs ----

        /// <summary>A run of text in a language: its culture's language tag, right to left when the language is.</summary>
        public static W.Run Run(string text, CultureInfo? culture = null, string? style = null)
        {
            var props = new W.RunProperties();
            if (style is not null) props.Append(new W.RunStyle { Val = style });
            if (culture?.TextInfo.IsRightToLeft == true) props.Append(new W.RightToLeftText());
            if (culture is not null && culture.Name.Length > 0)
                props.Append(culture.TextInfo.IsRightToLeft ? new W.Languages { Bidi = culture.Name } : IsEastAsian(culture) ? new W.Languages { EastAsia = culture.Name } : new W.Languages { Val = culture.Name });
            var run = new W.Run();
            if (props.HasChildren) run.Append(props);
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0) run.Append(new W.Break());
                run.Append(new W.Text(lines[i]) { Space = SpaceProcessingModeValues.Preserve });
            }
            return run;
        }

        private static bool IsEastAsian(CultureInfo c) => c.TwoLetterISOLanguageName is "ja" or "zh" or "ko";

        public W.Paragraph Para(string text, string style, CultureInfo? culture = null) =>
            Para(style, culture?.TextInfo.IsRightToLeft == true, Run(text, culture));

        public static W.Paragraph Para(string style, bool rightToLeft, params OpenXmlElement[] runs)
        {
            var props = new W.ParagraphProperties(new W.ParagraphStyleId { Val = style });
            if (rightToLeft) props.Append(new W.BiDi());
            var p = new W.Paragraph(props);
            p.Append(runs);
            return p;
        }

        // ---- the page ----

        /// <summary>The page setup, with the running header and page numbers when <paramref name="header"/>.</summary>
        public W.SectionProperties Section(bool header)
        {
            var a4 = !string.Equals(layout.PageSize, "Letter", StringComparison.OrdinalIgnoreCase);
            uint w = a4 ? 11906u : 12240u, h = a4 ? 16838u : 15840u;
            if (layout.Landscape) (w, h) = (h, w);
            var margin = (int)Math.Round(Math.Clamp(layout.MarginCm, 0.5, 5) * TwipsPerCm);
            var section = new W.SectionProperties();
            if (header)
            {
                var text = layout.Customer.Trim().Length > 0 && layout.Title.Trim().Length > 0 ? $"{layout.Title.Trim()} · {layout.Customer.Trim()}" : layout.Title.Trim() + layout.Customer.Trim();
                if (layout.Header && text.Length > 0)
                {
                    var part = main.AddNewPart<HeaderPart>();
                    part.Header = new W.Header(Para(text, "Header"));
                    section.Append(new W.HeaderReference { Type = W.HeaderFooterValues.Default, Id = main.GetIdOfPart(part) });
                }
                if (layout.PageNumbers)
                {
                    var part = main.AddNewPart<FooterPart>();
                    var at = words.Page.IndexOf("{0}", StringComparison.Ordinal);
                    var before = at < 0 ? words.Page + " " : words.Page[..at];
                    var after = at < 0 ? "" : words.Page[(at + 3)..];
                    var p = Para("Footer", false, Run(before));
                    p.Append(Field("PAGE", "1"));
                    if (after.Length > 0) p.Append(Run(after));
                    part.Footer = new W.Footer(p);
                    section.Append(new W.FooterReference { Type = W.HeaderFooterValues.Default, Id = main.GetIdOfPart(part) });
                }
            }
            section.Append(
                new W.PageSize { Width = w, Height = h, Orient = layout.Landscape ? W.PageOrientationValues.Landscape : W.PageOrientationValues.Portrait },
                new W.PageMargin { Top = margin, Bottom = margin, Left = (uint)margin, Right = (uint)margin, Header = 567, Footer = 567, Gutter = 0 });
            return section;
        }

        /// <summary>A field (PAGE, TOC…) with the text shown until Word updates it.</summary>
        private static OpenXmlElement[] Field(string instruction, string shown) =>
        [
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin }),
            new W.Run(new W.FieldCode($" {instruction} ") { Space = SpaceProcessingModeValues.Preserve }),
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate }),
            new W.Run(new W.Text(shown)),
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.End }),
        ];

        // ---- the cover ----

        public void Cover(W.Body body, byte[]? logo, DateTime now)
        {
            if (logo is not null && Picture(logo, 220) is { } picture) body.Append(new W.Paragraph(picture));
            if (layout.Title.Trim().Length > 0) body.Append(Para(layout.Title.Trim(), "Title"));
            if (layout.Subtitle.Trim().Length > 0) body.Append(Para(layout.Subtitle.Trim(), "Subtitle"));
            void Line(string format, string value)
            {
                if (value.Trim().Length > 0) body.Append(Para(string.Format(CultureInfo.CurrentCulture, format, value.Trim()), "CoverLine"));
            }
            Line(words.PreparedFor, layout.Customer);
            Line(words.PreparedBy, layout.PreparedBy);
            body.Append(Para(layout.Date.Trim().Length > 0 ? layout.Date.Trim() : now.ToString("D", CultureInfo.CurrentCulture), "CoverLine"));
            Line(words.Version, layout.Version);
            if (layout.Introduction.Trim().Length > 0)
            {
                body.Append(new W.Paragraph(new W.ParagraphProperties(new W.SpacingBetweenLines { Before = "600" })));
                foreach (var paragraph in layout.Introduction.Replace("\r\n", "\n").Split("\n\n"))
                    if (paragraph.Trim().Length > 0) body.Append(Para(paragraph.Trim(), "Normal"));
            }
        }

        // ---- the contents ----

        /// <summary>A TOC field over Heading 1, its result the letters as links until Word fills in the page numbers.</summary>
        public W.Paragraph Toc(GlossaryContent content)
        {
            var p = new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = "TOC1" }));
            var field = Field("TOC \\o \"1-1\" \\h \\z \\u", "");
            p.Append(field[0], field[1], field[2]);
            var letters = layout.LetterHeadings ? content.Entries.Select(e => e.Letter).Distinct().ToList() : [];
            for (var i = 0; i < letters.Count; i++)
            {
                if (i > 0) p.Append(new W.Run(new W.Break()));
                var link = new W.Hyperlink { Anchor = LetterBookmark(letters[i]), History = true };
                link.Append(Run(letters[i], null, "Hyperlink"));
                p.Append(link);
            }
            p.Append(field[4]);
            return p;
        }

        private string LetterBookmark(string letter)
        {
            if (!_letterBookmarks.TryGetValue(letter, out var name)) _letterBookmarks[letter] = name = "_Letter" + _letterBookmarks.Count.ToString(CultureInfo.InvariantCulture);
            return name;
        }

        // ---- the entries ----

        public void Entries(W.Body body, GlossaryContent content)
        {
            var groups = layout.LetterHeadings
                ? Runs(content.Entries).Select(g => (Letter: (string?)g.Letter, g.Entries)).ToList()
                : [(null, content.Entries.ToList())];
            var first = true;
            foreach (var (letter, entries) in groups)
            {
                if (letter is not null)
                {
                    var heading = Para(letter, "Heading1");
                    if (layout.LetterNewPage && !first) heading.ParagraphProperties!.Append(new W.PageBreakBefore());
                    var id = (++_bookmarks).ToString(CultureInfo.InvariantCulture);
                    heading.InsertAfter(new W.BookmarkStart { Name = LetterBookmark(letter), Id = id }, heading.ParagraphProperties);
                    heading.Append(new W.BookmarkEnd { Id = id });
                    body.Append(heading);
                }
                first = false;
                if (layout.Arrangement == GlossaryArrangement.Table) body.Append(Table(content, entries));
                else foreach (var e in entries) Dictionary(body, e, content);
            }
        }

        /// <summary>The entries in runs of the same letter, in their order.</summary>
        private static List<(string Letter, List<GlossaryEntry> Entries)> Runs(IEnumerable<GlossaryEntry> entries)
        {
            var runs = new List<(string, List<GlossaryEntry>)>();
            foreach (var e in entries)
            {
                if (runs.Count == 0 || runs[^1].Item1 != e.Letter) runs.Add((e.Letter, []));
                runs[^1].Item2.Add(e);
            }
            return runs;
        }

        private void Dictionary(W.Body body, GlossaryEntry e, GlossaryContent content)
        {
            var sort = e.Languages.FirstOrDefault(l => l.Name == content.SortLanguage);
            var head = sort?.Terms[0];
            body.Append(Para("GlossaryTerm", sort?.RightToLeft == true, Run(e.Heading, sort?.Culture)));
            if (head is not null && head.Forbidden) body.Append(Para("GlossaryField", false, Run(words.ForbiddenMark, null, "GlossaryLabel")));
            foreach (var f in e.Fields) body.Append(FieldPara(f, null));
            foreach (var picture in e.Pictures) PictureLine(body, picture);
            foreach (var lg in e.Languages)
            {
                // The sort language's first term is the heading; its other terms and fields still show.
                var terms = lg == sort ? lg.Terms.Skip(1).ToList() : lg.Terms.ToList();
                var line = Para("GlossaryLanguageLine", lg.RightToLeft, Run(lg.Name + "  ", null, "GlossaryLanguage"));
                for (var i = 0; i < terms.Count; i++)
                {
                    if (i > 0) line.Append(Run("; ", lg.Culture));
                    line.Append(Run(terms[i].Text, lg.Culture, terms[i].Forbidden ? "GlossaryForbidden" : "GlossaryTermInline"));
                    if (terms[i].Forbidden) line.Append(Run(" " + words.ForbiddenMark, null, "GlossaryLabel"));
                }
                if (terms.Count > 0) body.Append(line);
                foreach (var t in lg.Terms)
                {
                    foreach (var f in t.Fields) body.Append(FieldPara(f, lg.Culture));
                    foreach (var picture in t.Pictures) PictureLine(body, picture);
                }
                foreach (var f in lg.Fields) body.Append(FieldPara(f, lg.Culture));
                foreach (var picture in lg.Pictures) PictureLine(body, picture);
            }
        }

        private W.Paragraph FieldPara(GlossaryValue f, CultureInfo? culture)
        {
            var p = Para("GlossaryField", culture?.TextInfo.IsRightToLeft == true);
            if (f.Label.Length > 0) p.Append(Run(f.Label + ": ", null, "GlossaryLabel"));
            p.Append(Run(f.Value, culture));
            return p;
        }

        private void PictureLine(W.Body body, int id)
        {
            if (files(id) is { IsImage: true } file && Picture(file.Data, 300) is { } picture)
                body.Append(Para("GlossaryField", false, picture));
        }

        private W.Table Table(GlossaryContent content, List<GlossaryEntry> entries)
        {
            var colour = Hex(layout.Colour);
            var table = new W.Table(new W.TableProperties(
                new W.TableWidth { Width = "5000", Type = W.TableWidthUnitValues.Pct },
                new W.TableBorders(
                    new W.TopBorder { Val = W.BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new W.BottomBorder { Val = W.BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new W.InsideHorizontalBorder { Val = W.BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new W.InsideVerticalBorder { Val = W.BorderValues.Single, Size = 4, Color = "BFBFBF" }),
                new W.TableCellMarginDefault(new W.TopMargin { Width = "40", Type = W.TableWidthUnitValues.Dxa }, new W.BottomMargin { Width = "40", Type = W.TableWidthUnitValues.Dxa })));
            var columns = content.Languages.Select(l => l.Name).ToList();
            var grid = new W.TableGrid();
            foreach (var _ in columns.Concat(content.FieldColumns)) grid.Append(new W.GridColumn());
            table.Append(grid);
            var head = new W.TableRow(new W.TableRowProperties(new W.TableHeader(), new W.CantSplit()));
            foreach (var name in columns.Concat(content.FieldColumns))
                head.Append(new W.TableCell(new W.TableCellProperties(new W.Shading { Val = W.ShadingPatternValues.Clear, Fill = colour }),
                    Para(name, "GlossaryTableHeading")));
            table.Append(head);
            foreach (var e in entries)
            {
                var row = new W.TableRow(new W.TableRowProperties(new W.CantSplit()));
                foreach (var (name, culture) in content.Languages)
                {
                    var lg = e.Languages.FirstOrDefault(l => l.Name == name);
                    var p = Para("Normal", culture?.TextInfo.IsRightToLeft == true);
                    var terms = lg?.Terms ?? [];
                    for (var i = 0; i < terms.Count; i++)
                    {
                        if (i > 0) p.Append(new W.Run(new W.Break()));
                        p.Append(Run(terms[i].Text, culture, terms[i].Forbidden ? "GlossaryForbidden" : name == content.SortLanguage && i == 0 ? "GlossaryTermInline" : null));
                        if (terms[i].Forbidden) p.Append(Run(" " + words.ForbiddenMark, null, "GlossaryLabel"));
                    }
                    row.Append(new W.TableCell(p));
                }
                foreach (var column in content.FieldColumns)
                    row.Append(new W.TableCell(Para(GlossaryContent.Column(e, column), "Normal")));
                table.Append(row);
            }
            return table;
        }

        // ---- pictures ----

        /// <summary>An inline picture at most <paramref name="maxWidth"/> pixels wide, or null when its size can't be read.</summary>
        public W.Run? Picture(byte[] data, int maxWidth)
        {
            if (ImageSize.Of(data) is not { } size) return null;
            var type = size.Type;
            var part = main.AddImagePart(type);
            using (var stream = new MemoryStream(data)) part.FeedData(stream);
            var id = ++_pictures;
            var scale = Math.Min(1.0, maxWidth / (double)size.Width);
            long cx = (long)(size.Width * scale * EmuPerPixel), cy = (long)(size.Height * scale * EmuPerPixel);
            var name = "Picture " + id.ToString(CultureInfo.InvariantCulture);
            var graphic = new A.Graphic(new A.GraphicData(
                new PIC.Picture(
                    new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = id, Name = name }, new PIC.NonVisualPictureDrawingProperties()),
                    new PIC.BlipFill(new A.Blip { Embed = main.GetIdOfPart(part) }, new A.Stretch(new A.FillRectangle())),
                    new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }),
                        new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" });
            var inline = new DW.Inline(
                new DW.Extent { Cx = cx, Cy = cy },
                new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 },
                new DW.DocProperties { Id = id, Name = name },
                new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
                graphic)
            { DistanceFromTop = 0, DistanceFromBottom = 0, DistanceFromLeft = 0, DistanceFromRight = 0 };
            return new W.Run(new W.Drawing(inline));
        }
    }
}

/// <summary>A picture's type and size in pixels, read from its header (PNG, JPEG, GIF, BMP), without a graphics library.</summary>
internal static class ImageSize
{
    public static (PartTypeInfo Type, int Width, int Height)? Of(byte[] d)
    {
        try
        {
            if (d.Length > 24 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G')
                return (ImagePartType.Png, BigEndian(d, 16), BigEndian(d, 20));
            if (d.Length > 10 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F')
                return (ImagePartType.Gif, d[6] | d[7] << 8, d[8] | d[9] << 8);
            if (d.Length > 26 && d[0] == 'B' && d[1] == 'M')
                return (ImagePartType.Bmp, BitConverter.ToInt32(d, 18), Math.Abs(BitConverter.ToInt32(d, 22)));
            if (d.Length > 4 && d[0] == 0xFF && d[1] == 0xD8)
            {
                var i = 2;
                while (i + 9 < d.Length)
                {
                    if (d[i] != 0xFF) { i++; continue; }
                    var marker = d[i + 1];
                    var length = d[i + 2] << 8 | d[i + 3];
                    if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                        return (ImagePartType.Jpeg, d[i + 7] << 8 | d[i + 8], d[i + 5] << 8 | d[i + 6]);
                    i += 2 + length;
                }
            }
        }
        catch (ArgumentException) { }
        return null;
    }

    private static int BigEndian(byte[] d, int at) => d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3];
}
