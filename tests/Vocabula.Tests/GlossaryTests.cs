using System.Globalization;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Vocabula.Tests;

/// <summary>
/// The glossary document (#18): its content (languages, sorting, letters, fields, forbidden terms) and the .docx
/// written from it (valid Open XML, the cover, letter headings, contents, both arrangements, right to left, pictures,
/// the page set-up, header and footer).
/// </summary>
public sealed class GlossaryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public GlossaryTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>A one-pixel PNG.</summary>
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    /// <summary>English, German and Arabic; Definition (entry), Status (term picklist), Image (entry).</summary>
    private TtbTermbase Termbase()
    {
        var def = new TermbaseDefinition { Name = "Glossary" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("Arabic", "AR-SA"));
        def.Fields.Add(new FieldDefinition { Name = "Definition" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Forbidden" } });
        def.Fields.Add(new FieldDefinition { Name = "Image", Type = FieldType.Multimedia });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Definition", Level = StructureLevel.Field, Multiple = false });
        def.Structure.Children.Insert(1, new StructureNode { Name = "Image", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });
        var tb = TtbTermbase.Create(Path.Combine(_folder, "G.ttb"), def);
        Entry Make(string? definition, params (string Language, string Locale, string Term, string? Status)[] terms)
        {
            var e = Entry.New();
            if (definition is not null) e.AddField("Definition", definition);
            foreach (var (language, locale, term, status) in terms)
            {
                var lg = e.Language(language) ?? e.AddLanguage(language, locale);
                var tg = lg.AddTerm(term);
                if (status is not null) tg.AddField("Status", status);
            }
            return e;
        }
        var printer = Make("A machine that prints.", ("English", "EN-GB", "printer", "Approved"), ("German", "DE-DE", "Drucker", "Approved"),
            ("German", "DE-DE", "Printer", "Forbidden"), ("Arabic", "AR-SA", "طابعة", null));
        printer.AddField("Image", "").AttachFile(new StoredFile("png", Png), "printer.png");
        tb.AddEntry(printer, "test");
        tb.AddEntry(Make(null, ("English", "EN-GB", "Ábaco", null), ("German", "DE-DE", "Abakus", null)), "test");
        tb.AddEntry(Make("Paper holder.", ("English", "EN-GB", "paper tray", null), ("German", "DE-DE", "Papierfach", null)), "test");
        tb.AddEntry(Make(null, ("German", "DE-DE", "Nur Deutsch", null)), "test");
        tb.AddEntry(Make(null, ("English", "EN-GB", "3D printer", null)), "test");
        return tb;
    }

    private static GlossaryLayout Layout() => new()
    {
        Title = "Printing glossary",
        Subtitle = "English, German and Arabic",
        Customer = "Example Ltd",
        PreparedBy = "A Terminologist",
        Date = "30 November 2026",
        Version = "1.0",
        Introduction = "Terms for the printer range.\n\nCheck with us before changing them.",
        Fields =
        [
            new GlossaryField { Name = "Definition", Level = GlossaryFieldLevel.Entry, Label = "Definition" },
            new GlossaryField { Name = "Image", Level = GlossaryFieldLevel.Entry },
            new GlossaryField { Name = "Nowhere", Level = GlossaryFieldLevel.Term, Label = "Ignored" },
        ],
        Contents = true,
    };

    private static readonly GlossaryWords Words = new("Contents", "Page {0}", "Prepared for {0}", "Prepared by {0}", "Version {0}", "(forbidden)");

    [Fact]
    public void The_content_is_sorted_and_lettered_by_the_sort_language_with_the_fields_chosen()
    {
        using var tb = Termbase();
        var content = GlossaryContent.Build(tb, Layout(), cancel: Cancel);
        Assert.Equal(["English", "German", "Arabic"], content.Languages.Select(l => l.Name));
        Assert.Equal("English", content.SortLanguage);
        // An entry without the sort language sorts by its first term; a heading that doesn't start with a letter goes under #.
        Assert.Equal(["3D printer", "Ábaco", "Nur Deutsch", "paper tray", "printer"], content.Entries.Select(e => e.Heading));
        Assert.Equal(["#", "A", "N", "P", "P"], content.Entries.Select(e => e.Letter));
        var printer = content.Entries.Single(e => e.Heading == "printer");
        Assert.Equal([new GlossaryValue("Definition", "Definition", "A machine that prints.")], printer.Fields);
        Assert.Single(printer.Pictures);
        Assert.True(printer.Languages.Single(l => l.Name == "German").Terms.Single(t => t.Text == "Printer").Forbidden);
        Assert.True(printer.Languages.Single(l => l.Name == "Arabic").RightToLeft);
        Assert.Equal(["Definition"], content.FieldColumns);

        var layout = Layout();
        layout.Forbidden = GlossaryForbidden.Leave;
        layout.Languages = ["German", "English"];
        layout.SortLanguage = "German";
        var german = GlossaryContent.Build(tb, layout, cancel: Cancel);
        Assert.Equal(["German", "English"], german.Languages.Select(l => l.Name));
        Assert.Equal(["3D printer", "Abakus", "Drucker", "Nur Deutsch", "Papierfach"], german.Entries.Select(e => e.Heading));
        Assert.DoesNotContain(german.Entries.SelectMany(e => e.Languages).SelectMany(l => l.Terms), t => t.Text == "Printer");
        Assert.Equal(2, GlossaryContent.Build(tb, layout, most: 2, cancel: Cancel).Entries.Count);
        Assert.Single(GlossaryContent.Build(tb, layout, among: new HashSet<int> { 1 }, cancel: Cancel).Entries);
    }

    private string Write(TtbTermbase tb, GlossaryLayout layout)
    {
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".docx");
        GlossaryDocx.Write(path, layout, GlossaryContent.Build(tb, layout, cancel: Cancel), Words, tb.GetFile, Png, new DateTime(2026, 11, 30));
        return path;
    }

    private static List<string> Errors(WordprocessingDocument doc) =>
        new OpenXmlValidator().Validate(doc).Select(e => $"{e.Path?.XPath}: {e.Description}").ToList();

    private static string StyleOf(W.Paragraph p) => p.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "";

    [Fact]
    public void A_dictionary_document_is_valid_with_its_cover_contents_letters_and_languages()
    {
        using var tb = Termbase();
        var path = Write(tb, Layout());
        using var doc = WordprocessingDocument.Open(path, false);
        Assert.Empty(Errors(doc));
        var body = doc.MainDocumentPart!.Document.Body!;
        var paragraphs = body.Elements<W.Paragraph>().ToList();
        Assert.Equal("Printing glossary", paragraphs.First(p => StyleOf(p) == "Title").InnerText);
        Assert.Contains(paragraphs, p => p.InnerText == "Prepared for Example Ltd");
        Assert.Contains(paragraphs, p => p.InnerText == "Check with us before changing them.");
        // The cover is a section of its own; the contents a TOC field; the letters Heading 1 in order.
        Assert.Equal(2, body.Descendants<W.SectionProperties>().Count());
        Assert.Contains(body.Descendants<W.FieldCode>(), f => f.Text.Contains("TOC", StringComparison.Ordinal));
        Assert.Equal(["#", "A", "N", "P"], paragraphs.Where(p => StyleOf(p) == "Heading1").Select(p => p.InnerText));
        Assert.Equal(["3D printer", "Ábaco", "Nur Deutsch", "paper tray", "printer"], paragraphs.Where(p => StyleOf(p) == "GlossaryTerm").Select(p => p.InnerText));
        // Arabic right to left with its language; the forbidden German term struck and marked.
        var arabic = paragraphs.First(p => p.InnerText.Contains("طابعة", StringComparison.Ordinal));
        Assert.NotNull(arabic.ParagraphProperties!.BiDi);
        Assert.Contains(arabic.Descendants<W.Languages>(), l => l.Bidi?.Value == "ar-SA");
        var german = paragraphs.First(p => p.InnerText.Contains("Drucker", StringComparison.Ordinal));
        Assert.Contains(german.Descendants<W.RunStyle>(), s => s.Val == "GlossaryForbidden");
        Assert.Contains("(forbidden)", german.InnerText);
        Assert.Contains(paragraphs, p => p.InnerText == "Definition: A machine that prints.");
        // The logo and the entry's picture; the header and the page number.
        Assert.Equal(2, doc.MainDocumentPart.ImageParts.Count());
        Assert.Equal("Printing glossary · Example Ltd", doc.MainDocumentPart.HeaderParts.Single().Header.InnerText);
        Assert.Contains(doc.MainDocumentPart.FooterParts.Single().Footer.Descendants<W.FieldCode>(), f => f.Text.Contains("PAGE", StringComparison.Ordinal));
        Assert.True(doc.MainDocumentPart.DocumentSettingsPart!.Settings.Elements<W.UpdateFieldsOnOpen>().Single().Val!.Value);
        Assert.Contains(doc.MainDocumentPart.StyleDefinitionsPart!.Styles!.Elements<W.Style>(), s => s.StyleId == "GlossaryTerm");
    }

    [Fact]
    public void A_table_document_has_a_row_per_entry_and_the_page_set_up_chosen()
    {
        using var tb = Termbase();
        var layout = Layout();
        layout.Arrangement = GlossaryArrangement.Table;
        layout.Cover = false;
        layout.Contents = false;
        layout.LetterHeadings = false;
        layout.Landscape = true;
        layout.PageSize = "Letter";
        layout.PageNumbers = false;
        layout.Header = false;
        var path = Write(tb, layout);
        using var doc = WordprocessingDocument.Open(path, false);
        Assert.Empty(Errors(doc));
        var body = doc.MainDocumentPart!.Document.Body!;
        var table = body.Elements<W.Table>().Single();
        var rows = table.Elements<W.TableRow>().ToList();
        Assert.Equal(6, rows.Count);
        Assert.Equal(["English", "German", "Arabic", "Definition"], rows[0].Elements<W.TableCell>().Select(c => c.InnerText));
        Assert.Equal("printer", rows[5].Elements<W.TableCell>().First().InnerText);
        Assert.Equal("A machine that prints.", rows[5].Elements<W.TableCell>().Last().InnerText);
        var size = body.Descendants<W.PageSize>().Single();
        Assert.Equal((15840u, 12240u), (size.Width!.Value, size.Height!.Value));
        Assert.Empty(doc.MainDocumentPart.HeaderParts);
        Assert.Empty(doc.MainDocumentPart.FooterParts);
        Assert.Null(doc.MainDocumentPart.DocumentSettingsPart);
    }

    [Fact]
    public void Letters_ignore_accents_and_a_layout_copies_whole()
    {
        Assert.Equal("A", GlossaryContent.Letter("ábaco", CultureInfo.GetCultureInfo("es-ES")));
        Assert.Equal("#", GlossaryContent.Letter("3D", CultureInfo.InvariantCulture));
        var layout = Layout();
        var copy = layout.Clone();
        copy.Fields[0].Label = "Changed";
        copy.Languages.Add("German");
        Assert.Equal("Definition", layout.Fields[0].Label);
        Assert.Empty(layout.Languages);
        Assert.Equal(layout.Introduction, copy.Introduction);
    }
}
