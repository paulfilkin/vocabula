using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Vocabula.Terminology.Extraction;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using S = DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Vocabula.Tests;

/// <summary>
/// The readers term extraction takes its text from (#16): SDLXLIFF, TMX, Studio projects and packages, the Studio
/// projects list, and documents.  Every file is invented here; the Studio project in the test data is read when there is one.
/// </summary>
public sealed class ExtractionSourceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public ExtractionSourceTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Write(string name, string text, Encoding? encoding = null)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        return path;
    }

    // An SDLXLIFF with a paired tag around a segment, a placeholder, a tracked deletion and insertion, a comment,
    // two segments in one unit, an untranslatable unit, and the statuses and a lock.
    private const string Sdlxliff = """
        <?xml version="1.0" encoding="utf-8"?>
        <xliff xmlns:sdl="http://sdl.com/FileTypes/SdlXliff/1.0" xmlns="urn:oasis:names:tc:xliff:document:1.2" version="1.2" sdl:version="1.0">
          <file original="a.docx" datatype="x-sdlfilterframework2" source-language="en-GB" target-language="de-DE">
            <header/>
            <body>
              <trans-unit translate="no" id="u0"><source><x id="0"/></source></trans-unit>
              <group>
                <trans-unit id="u1">
                  <source>Insert the ink cartridge.</source>
                  <seg-source><g id="1"><mrk mtype="seg" mid="1">Insert the <g id="2">ink</g> cartridge.</mrk></g></seg-source>
                  <target><g id="1"><mrk mtype="seg" mid="1">Setzen Sie die <g id="2">Tintenpatrone</g> ein.</mrk></g></target>
                  <sdl:seg-defs><sdl:seg id="1" conf="ApprovedSignOff" locked="true"/></sdl:seg-defs>
                </trans-unit>
              </group>
              <trans-unit id="u2">
                <source>x</source>
                <seg-source><mrk mtype="seg" mid="2">Close the<x id="3"/>paper tray.</mrk> <mrk mtype="seg" mid="3">Press   the button.</mrk></seg-source>
                <target><mrk mtype="seg" mid="2">Schließen Sie das <mrk mtype="x-sdl-deleted" sdl:revid="r1">Papierfach</mrk><mrk mtype="x-sdl-added" sdl:revid="r2">Papierkassette</mrk>.</mrk><mrk mtype="seg" mid="3"/></target>
                <sdl:seg-defs><sdl:seg id="2" conf="Translated"/><sdl:seg id="3"/></sdl:seg-defs>
              </trans-unit>
              <trans-unit id="u3">
                <source>x</source>
                <seg-source><mrk mtype="seg" mid="4">The <mrk mtype="x-sdl-comment" sdl:cid="c1">printer</mrk> is ready.</mrk></seg-source>
                <target><mrk mtype="seg" mid="4">Der Drucker ist bereit.</mrk></target>
                <sdl:seg-defs><sdl:seg id="4" conf="Draft"/></sdl:seg-defs>
              </trans-unit>
            </body>
          </file>
        </xliff>
        """;

    [Fact]
    public void Sdlxliff_reads_segments_without_tags_or_deletions()
    {
        var path = Write("a.docx.sdlxliff", Sdlxliff);
        Assert.Equal(("en-GB", "de-DE"), SdlxliffReader.Languages(path));

        var segments = SdlxliffReader.Read(path).ToList();
        Assert.Equal(["1", "2", "3", "4"], segments.Select(s => s.Location));
        Assert.All(segments, s => Assert.Equal("a.docx.sdlxliff", s.Document));

        Assert.Equal("Insert the ink cartridge.", segments[0].Source);
        Assert.Equal("Setzen Sie die Tintenpatrone ein.", segments[0].Target);
        Assert.Equal(SegmentStatus.SignedOff, segments[0].Status);
        Assert.True(segments[0].Locked);

        Assert.Equal("Close the paper tray.", segments[1].Source);
        Assert.Equal("Schließen Sie das Papierkassette.", segments[1].Target);
        Assert.Equal(SegmentStatus.Translated, segments[1].Status);
        Assert.False(segments[1].Locked);

        Assert.Equal("Press the button.", segments[2].Source);
        Assert.Null(segments[2].Target);
        Assert.Equal(SegmentStatus.NotTranslated, segments[2].Status);

        Assert.Equal("The printer is ready.", segments[3].Source);
        Assert.Equal(SegmentStatus.Draft, segments[3].Status);
    }

    [Fact]
    public void Sdlxliff_without_segment_marks_reads_each_unit_as_a_segment()
    {
        // Studio's copy in the source language: seg-source without segment marks.
        var path = Write("source.sdlxliff", """
            <?xml version="1.0" encoding="utf-8"?>
            <xliff xmlns="urn:oasis:names:tc:xliff:document:1.2" version="1.2">
              <file source-language="en-GB"><body>
                <trans-unit id="u1"><source>What MCP</source><seg-source>What <g id="1">MCP</g></seg-source><target/></trans-unit>
                <trans-unit id="u2"><source>x</source><seg-source> </seg-source><target/></trans-unit>
              </body></file>
            </xliff>
            """);
        var segment = Assert.Single(SdlxliffReader.Read(path));
        Assert.Equal(("What MCP", "u1", (string?)null), (segment.Source, segment.Location, segment.Target));
        Assert.Equal(("en-GB", (string?)null), SdlxliffReader.Languages(path));
    }

    [Fact]
    public void Sdlxliff_that_is_not_xml_is_unreadable()
    {
        var path = Write("broken.sdlxliff", "<xliff><file><body><trans-unit>");
        var e = Assert.Throws<SourceException>(() => SdlxliffReader.Read(path).ToList());
        Assert.Equal(SourceError.Unreadable, e.Error);
        Assert.Equal(SourceError.NotFound, Assert.Throws<SourceException>(() => SdlxliffReader.Read(Path.Combine(_folder, "none.sdlxliff"))).Error);
    }

    // A multilingual TMX: TMX 1.1's lang attribute on one variant, inline codes, a unit with no German.
    private const string Tmx = """
        <?xml version="1.0" encoding="utf-8"?>
        <!DOCTYPE tmx SYSTEM "tmx14.dtd">
        <tmx version="1.4">
          <header srclang="en-US" segtype="sentence" datatype="plaintext" adminlang="en-US" o-tmf="x" creationtool="x" creationtoolversion="1"/>
          <body>
            <tu>
              <tuv xml:lang="en-US"><seg>Open the <bpt i="1">&lt;b&gt;</bpt>cover<ept i="1">&lt;/b&gt;</ept>.</seg></tuv>
              <tuv xml:lang="de-DE"><seg>Öffnen Sie die <bpt i="1">&lt;b&gt;</bpt>Abdeckung<ept i="1">&lt;/b&gt;</ept>.</seg></tuv>
              <tuv xml:lang="fr-FR"><seg>Ouvrez le capot.</seg></tuv>
            </tu>
            <tu>
              <tuv lang="EN-us"><seg>Line one<ph x="1">&lt;br/&gt;</ph>line two <hi>here</hi>.</seg></tuv>
              <tuv xml:lang="fr-FR"><seg>Ligne un.</seg></tuv>
            </tu>
            <tu>
              <tuv xml:lang="de-DE"><seg>Nur Deutsch.</seg></tuv>
            </tu>
          </body>
        </tmx>
        """;

    [Fact]
    public void Tmx_reads_two_languages_of_a_multilingual_file()
    {
        var path = Write("memory.tmx", Tmx);
        Assert.Equal(["en-US", "de-DE", "fr-FR"], TmxReader.Languages(path));

        var segments = TmxReader.Read(path, "en-us", "de-de").ToList();
        Assert.Equal(2, segments.Count);
        Assert.Equal("Open the cover.", segments[0].Source);
        Assert.Equal("Öffnen Sie die Abdeckung.", segments[0].Target);
        Assert.Equal("Line one line two here.", segments[1].Source);
        Assert.Null(segments[1].Target);
        Assert.All(segments, s => Assert.Equal(SegmentStatus.NoStatus, s.Status));
        Assert.Equal(["1", "2"], segments.Select(s => s.Location));

        Assert.All(TmxReader.Read(path, "en-US", null), s => Assert.Null(s.Target));
        Assert.Equal(["Ouvrez le capot.", "Ligne un."], TmxReader.Read(path, "fr-FR", "en-US").Select(s => s.Source));
    }

    // A project: an English file, its German SDLXLIFF in two versions and the translated original as a later
    // version, a French file that isn't there, and a reference file.
    private static string Project(string physicalPrefix = "") => $"""
        <?xml version="1.0"?>
        <Project Guid="g" Version="4.0.0.0">
          <LanguageDirections>
            <LanguageDirection SourceLanguageCode="en-GB" TargetLanguageCode="de-DE"/>
            <LanguageDirection SourceLanguageCode="en-GB" TargetLanguageCode="fr-FR"/>
          </LanguageDirections>
          <ProjectFiles>
            <ProjectFile Path="" Role="Translatable" Name="a.docx">
              <LanguageFiles>
                <LanguageFile LanguageCode="en-GB"><FileVersions>
                  <FileVersion VersionNumber="1" FileName="a.docx" PhysicalPath="{physicalPrefix}en-GB\a.docx"/>
                  <FileVersion VersionNumber="2" FileName="a.docx.sdlxliff" PhysicalPath="{physicalPrefix}en-GB\a.docx.sdlxliff"/>
                </FileVersions></LanguageFile>
                <LanguageFile LanguageCode="de-DE"><FileVersions>
                  <FileVersion VersionNumber="3" FileName="a.docx.sdlxliff" PhysicalPath="{physicalPrefix}de-DE\old.sdlxliff"/>
                  <FileVersion VersionNumber="4" FileName="a.docx.sdlxliff" PhysicalPath="{physicalPrefix}de-DE\a.docx.sdlxliff"/>
                  <FileVersion VersionNumber="5" FileName="a.docx" PhysicalPath="{physicalPrefix}de-DE\a.docx"/>
                </FileVersions></LanguageFile>
                <LanguageFile LanguageCode="fr-FR"><FileVersions>
                  <FileVersion VersionNumber="6" FileName="a.docx.sdlxliff" PhysicalPath="{physicalPrefix}fr-FR\a.docx.sdlxliff"/>
                </FileVersions></LanguageFile>
              </LanguageFiles>
            </ProjectFile>
            <ProjectFile Path="" Role="Reference" Name="style.pdf">
              <LanguageFiles><LanguageFile LanguageCode="en-GB"><FileVersions>
                <FileVersion VersionNumber="1" FileName="style.pdf.sdlxliff" PhysicalPath="en-GB\style.pdf.sdlxliff"/>
              </FileVersions></LanguageFile></LanguageFiles>
            </ProjectFile>
          </ProjectFiles>
        </Project>
        """;

    [Fact]
    public void Studio_project_reads_the_newest_sdlxliff_in_each_language()
    {
        var projectPath = Write(@"Proj\Proj.sdlproj", Project());
        Write(@"Proj\en-GB\a.docx.sdlxliff", Sdlxliff);
        Write(@"Proj\de-DE\a.docx.sdlxliff", Sdlxliff);

        var project = StudioProject.Open(projectPath);
        Assert.Equal("Proj", project.Name);
        Assert.Equal("en-GB", project.SourceLanguage);
        Assert.Equal(["de-DE", "fr-FR"], project.TargetLanguages);
        Assert.Equal(3, project.Files.Count);
        var german = Assert.Single(project.Files, f => f.Language == "de-DE");
        Assert.EndsWith(@"de-DE\a.docx.sdlxliff", german.Path);
        Assert.True(german.Exists);
        Assert.False(Assert.Single(project.Files, f => f.Language == "fr-FR").Exists);

        var bilingual = project.Segments("de-DE").ToList();
        Assert.Equal(4, bilingual.Count);
        Assert.Equal("a.docx", bilingual[0].Document);
        Assert.Equal("Setzen Sie die Tintenpatrone ein.", bilingual[0].Target);

        var single = project.Segments().ToList();
        Assert.Equal(4, single.Count);
        Assert.All(single, s => Assert.Null(s.Target));
        Assert.Empty(project.Segments("fr-FR"));
    }

    [Fact]
    public void Studio_package_is_read_without_unpacking()
    {
        var package = Path.Combine(_folder, "Proj.sdlrpx");
        using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            void Add(string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(text);
            }
            // A return package: the project and the German file only.
            Add("Proj/Proj.sdlproj", Project());
            Add("Proj/de-DE/a.docx.sdlxliff", Sdlxliff);
        }

        var project = StudioProject.Open(package);
        Assert.Equal("Proj", project.Name);
        Assert.Equal("Proj/de-DE/a.docx.sdlxliff", Assert.Single(project.Files, f => f.Exists).Path);

        Assert.Equal("Schließen Sie das Papierkassette.", project.Segments("de-DE").ElementAt(1).Target);
        // No English file in a return package: the German file is read for its source.
        var single = project.Segments().ToList();
        Assert.Equal(4, single.Count);
        Assert.All(single, s => Assert.Null(s.Target));
        File.Delete(package);  // The package is closed once its segments are read.

        var empty = Path.Combine(_folder, "empty.sdlppx");
        using (ZipFile.Open(empty, ZipArchiveMode.Create)) { }
        Assert.Equal(SourceError.NoProjectInPackage, Assert.Throws<SourceException>(() => StudioProject.Open(empty)).Error);
    }

    [Fact]
    public void Studio_projects_are_found_from_each_versions_settings()
    {
        var settings = Path.Combine(_folder, "Settings");
        var documents = Path.Combine(_folder, "Documents");
        var projects19 = Path.Combine(_folder, "Elsewhere", "Projects");
        Directory.CreateDirectory(projects19);
        Write(@"Settings\Studio19\ProjectProviders.json",
            $$"""[{"LocalDataFolder":"{{projects19.Replace(@"\", @"\\")}}","UserId":"x"}]""");
        Write(@"Elsewhere\Projects\projects.xml", """
            <?xml version="1.0"?>
            <ProjectServer Version="3.2.0.0"><Projects>
              <ProjectListItem ProjectFilePath="One\One.sdlproj"><ProjectInfo Name="First project" CreatedAt="2026-08-15T18:53:44.4075953Z" Status="Started"/></ProjectListItem>
              <ProjectListItem ProjectFilePath="Two\Two.sdlproj"><ProjectInfo Name="Second" Status="Completed"/></ProjectListItem>
              <ProjectListItem ProjectFilePath="Cloud\Cloud.sdlproj"><ProjectInfo Name="Cloud only" LanguageCloudLocation="Root/Customers/x" Status="Started"/></ProjectListItem>
              <ProjectListItem ProjectFilePath="Fetched\Fetched.sdlproj"><ProjectInfo Name="Cloud fetched" LanguageCloudLocation="Root/Customers/x" Status="Started"/></ProjectListItem>
            </Projects></ProjectServer>
            """);
        Write(@"Elsewhere\Projects\One\One.sdlproj", Project());
        // Trados Cloud projects Studio lists while signed in: one with only its project file here, which is left out,
        // and one whose files Studio has fetched, which stays.
        Write(@"Elsewhere\Projects\Cloud\Cloud.sdlproj", Project());
        Write(@"Elsewhere\Projects\Fetched\Fetched.sdlproj", Project());
        Write(@"Elsewhere\Projects\Fetched\en-GB\a.docx.sdlxliff", Sdlxliff);
        // An older version with no ProjectProviders.json, its projects in Documents.
        Directory.CreateDirectory(Path.Combine(settings, "Studio17"));
        Write(@"Documents\Studio 2022\Projects\projects.xml", """<ProjectServer><Projects/></ProjectServer>""");

        var lists = StudioProjects.Installed(settings, documents);
        Assert.Equal(["Studio19", "Studio 2022"], lists.Select(l => l.Version));
        var projects = lists[0].Projects;
        Assert.Equal(["First project", "Second", "Cloud fetched"], projects.Select(p => p.Name));
        Assert.True(projects[0].Exists);
        Assert.False(projects[1].Exists);
        Assert.Equal("Started", projects[0].Status);
        Assert.Equal(2026, projects[0].CreatedAt?.Year);
        Assert.Empty(lists[1].Projects);

        // Scanning a folder finds every project file in it, the list's filter aside.
        Assert.Equal(3, StudioProjects.Scan(Path.Combine(_folder, "Elsewhere")).Count());
    }

    [Fact]
    public void Text_files_are_read_line_by_line_in_their_encoding()
    {
        var utf8 = Write("a.txt", "First line\r\n\r\n  Größe   des Papiers \r\nLast");
        var segments = DocumentReader.Read(utf8).ToList();
        Assert.Equal(["First line", "Größe des Papiers", "Last"], segments.Select(s => s.Source));
        Assert.Equal(["1", "3", "4"], segments.Select(s => s.Location));
        Assert.All(segments, s => Assert.Equal(SegmentStatus.NoStatus, s.Status));

        Assert.Equal("Größe", DocumentReader.Read(Write("b.txt", "Größe", Encoding.Unicode)).Single().Source);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var ansi = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage);
        if (ansi.CodePage == 1252) Assert.Equal("Größe", DocumentReader.Read(Write("c.txt", "Größe", ansi)).Single().Source);
    }

    [Fact]
    public void Html_and_xml_are_read_by_block()
    {
        var html = Write("a.html", """
            <html><head><title>Not this</title><style>p { color: red }</style></head>
            <body><h1>Paper &amp; ink</h1><!-- a note --><p>Load the <b>paper</b> tray.<br>Then print.</p>
            <script>var x = "<p>no</p>";</script><ul><li>One&nbsp;item</li></ul></body></html>
            """);
        Assert.Equal(["Paper & ink", "Load the paper tray.", "Then print.", "One item"], DocumentReader.Read(html).Select(s => s.Source));

        var xml = Write("a.xml", """
            <?xml version="1.0"?>
            <manual id="1"><section><title>Paper tray</title><para>Load the <term>paper</term>s into the tray.</para></section><empty/></manual>
            """);
        Assert.Equal(["Paper tray", "Load the papers into the tray."], DocumentReader.Read(xml).Select(s => s.Source));
    }

    [Fact]
    public void Word_documents_leave_out_deletions_and_field_codes()
    {
        var path = Path.Combine(_folder, "a.docx");
        using (var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new W.Document(new W.Body(
                new W.Paragraph(new W.Run(new W.Text("Insert the ")), new W.Run(new W.Text("ink cartridge"))),
                new W.Paragraph(
                    new W.Run(new W.Text("Close the ") { Space = SpaceProcessingModeValues.Preserve }),
                    new W.DeletedRun(new W.Run(new W.DeletedText("old "))),
                    new W.InsertedRun(new W.Run(new W.Text("paper"))),
                    new W.Run(new W.TabChar(), new W.Text("tray")),
                    new W.Run(new W.FieldCode(" PAGE "))),
                new W.Table(new W.TableRow(new W.TableCell(new W.Paragraph(new W.Run(new W.Text("In a cell")))))),
                new W.Paragraph()));
            main.AddNewPart<HeaderPart>().Header = new W.Header(new W.Paragraph(new W.Run(new W.Text("Header text"))));
        }
        Assert.Equal(["Insert the ink cartridge", "Close the paper tray", "In a cell", "Header text"],
            DocumentReader.Read(path).Select(s => s.Source));
    }

    [Fact]
    public void Excel_workbooks_give_their_text_cells()
    {
        var path = Path.Combine(_folder, "a.xlsx");
        using (var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook))
        {
            var workbook = doc.AddWorkbookPart();
            workbook.Workbook = new S.Workbook();
            var shared = workbook.AddNewPart<SharedStringTablePart>();
            shared.SharedStringTable = new S.SharedStringTable(
                new S.SharedStringItem(new S.Text("Paper tray")),
                new S.SharedStringItem(new S.Run(new S.Text("Ink ")), new S.Run(new S.Text("cartridge"))));
            var sheetPart = workbook.AddNewPart<WorksheetPart>();
            sheetPart.Worksheet = new S.Worksheet(new S.SheetData(new S.Row(
                new S.Cell { CellReference = "A1", DataType = S.CellValues.SharedString, CellValue = new S.CellValue("0") },
                new S.Cell { CellReference = "B1", CellValue = new S.CellValue("42") },
                new S.Cell { CellReference = "C1", DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text("Inline text")) },
                new S.Cell { CellReference = "D1", DataType = S.CellValues.SharedString, CellValue = new S.CellValue("1") })));
            workbook.Workbook.AppendChild(new S.Sheets(new S.Sheet { Id = workbook.GetIdOfPart(sheetPart), SheetId = 1, Name = "Terms" }));
        }
        var segments = DocumentReader.Read(path).ToList();
        Assert.Equal(["Paper tray", "Inline text", "Ink cartridge"], segments.Select(s => s.Source));
        Assert.Equal(["Terms!A1", "Terms!C1", "Terms!D1"], segments.Select(s => s.Location));
    }

    [Fact]
    public void PowerPoint_presentations_give_slides_then_notes()
    {
        var path = Path.Combine(_folder, "a.pptx");
        using (var doc = PresentationDocument.Create(path, PresentationDocumentType.Presentation))
        {
            var presentation = doc.AddPresentationPart();
            presentation.Presentation = new P.Presentation();
            var slide = presentation.AddNewPart<SlidePart>();
            slide.Slide = new P.Slide(new P.CommonSlideData(new P.ShapeTree(new P.Shape(new P.TextBody(
                new A.Paragraph(new A.Run(new A.Text("Paper")), new A.Break(), new A.Run(new A.Text("tray"))),
                new A.Paragraph(new A.Run(new A.Text("Ink cartridge"))))))));
            slide.AddNewPart<NotesSlidePart>().NotesSlide = new P.NotesSlide(new P.CommonSlideData(new P.ShapeTree(new P.Shape(new P.TextBody(
                new A.Paragraph(new A.Run(new A.Text("A note"))))))));
            presentation.Presentation.SlideIdList = new P.SlideIdList(new P.SlideId { Id = 256, RelationshipId = presentation.GetIdOfPart(slide) });
        }
        var segments = DocumentReader.Read(path).ToList();
        Assert.Equal(["Paper tray", "Ink cartridge", "A note"], segments.Select(s => s.Source));
        Assert.Equal(["1.1", "1.2", "1.3"], segments.Select(s => s.Location));
    }

    [Fact]
    public void Kinds_are_told_apart_by_extension()
    {
        Assert.Equal(SourceKind.StudioProject, SourceFiles.KindOf("a.SDLPROJ"));
        Assert.Equal(SourceKind.StudioPackage, SourceFiles.KindOf("a.sdlrpx"));
        Assert.Equal(SourceKind.Sdlxliff, SourceFiles.KindOf("a.docx.sdlxliff"));
        Assert.Equal(SourceKind.Tmx, SourceFiles.KindOf("a.tmx"));
        Assert.Equal(SourceKind.Document, SourceFiles.KindOf("a.pptx"));
        Assert.Equal(SourceKind.None, SourceFiles.KindOf("a.pdf"));
        Assert.Equal(SourceError.NotASource, Assert.Throws<SourceException>(() => DocumentReader.Read(Write("a.pdf", "x"))).Error);
    }

    [Fact]
    public void Studio_project_in_the_test_data_is_read()
    {
        Assert.SkipWhen(TestData.Folder is null, "VOCABULA_TESTDATA is not set.");
        var files = Directory.GetFiles(TestData.Folder!, "*.sdlproj", SearchOption.AllDirectories);
        Assert.SkipWhen(files.Length == 0, "No Studio project in the test data folder.");
        foreach (var file in files)
        {
            var project = StudioProject.Open(file);
            Assert.NotEmpty(project.TargetLanguages);
            Assert.NotEmpty(project.Segments(project.TargetLanguages[0]).ToList());
        }
    }
}
