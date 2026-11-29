using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Vocabula.Cloud;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// Cloud termbases (TDD 13.2, #17): the service's lists and jobs against a stand-in answering in the shapes captured in
/// Docs/Research/Trados_Cloud_API.md, and the mapping between cloud termbases and .ttb both ways, with the four
/// decisions agreed: sub-fields flattened, multimedia and links left out, doubles as Number only when whole, the term's
/// cloud status kept in a field.  The data is invented.
/// </summary>
public sealed class CloudTermbaseTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vocabula-cloud-" + Guid.NewGuid().ToString("N"));

    public CloudTermbaseTests()
    {
        Directory.CreateDirectory(_folder);
        CloudTransfers.WorkFolder = Path.Combine(_folder, "work");
        CloudTermbaseService.PollEvery = TimeSpan.FromMilliseconds(1);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // ---- The structure the capture made: nine fields, every type, every level ----

    private static readonly CloudField[] CaptureFields =
    [
        new("f1", "Subject", "entry", "picklist", ["Legal", "Medical"], false, false),
        new("f2", "Note", "entry", "text", [], true, false),
        new("f3", "Reviewed", "entry", "boolean", [], false, false),
        new("f4", "Created on", "entry", "date", [], false, false),
        new("f5", "Definition", "language", "text", [], false, false),
        new("f6", "Score", "language", "double", [], false, false),
        new("f7", "Status", "term", "picklist", ["Preferred", "Admitted", "Deprecated"], false, false),
        new("f8", "Context", "term", "text", [], true, false),
        new("f9", "Count", "term", "double", [], false, false),
    ];

    private static CloudTermbase Capture => new("tb1", "Capture", "Invented entries.", "multifarious", "loc1", "Root",
        [new("de-DE", "German (Germany)"), new("fr", "French"), new("en-GB", "English (United Kingdom)")], CaptureFields);

    /// <summary>An export as the cloud writes it (history shortened to one transacGrp a level).</summary>
    private const string Export = """
        <?xml version='1.0'?>
        <mtf>
        <conceptGrp>
        	<concept alternativeId="LC6b0becf9">-1</concept>
        	<transacGrp><transac type="origination" target="u1">service user</transac><date>2026-11-29T09:14:33</date></transacGrp>
        	<descripGrp><descrip type="Subject">Medical</descrip></descripGrp>
        	<descripGrp><descrip type="Note">First note</descrip></descripGrp>
        	<descripGrp><descrip type="Reviewed">true</descrip></descripGrp>
        	<descripGrp><descrip type="Created on">2026-11-29 08:30:00</descrip></descripGrp>
        	<languageGrp>
        		<language type="English (United Kingdom)" lang="EN-GB"/>
        		<descripGrp><descrip type="Definition">A thing captured.</descrip></descripGrp>
        		<descripGrp><descrip type="Score">3.75</descrip></descripGrp>
        		<termGrp>
        			<term>seize</term>
        			<transacGrp><transac type="origination" target="u1">service user</transac><date>2026-11-29T09:14:33</date></transacGrp>
        			<descripGrp><descrip type="SYSTEM TermStatus">preferred</descrip></descripGrp>
        			<descripGrp><descrip type="Status">Preferred</descrip></descripGrp>
        			<descripGrp><descrip type="Count">12</descrip></descripGrp>
        		</termGrp>
        	</languageGrp>
        	<languageGrp>
        		<language type="French" lang="FR"/>
        		<termGrp><term>saisir</term><descripGrp><descrip type="Count">4</descrip></descripGrp></termGrp>
        	</languageGrp>
        </conceptGrp>
        <conceptGrp>
        	<concept alternativeId="7">-1</concept>
        	<descripGrp><descrip type="Reviewed">false</descrip></descripGrp>
        	<languageGrp><language type="German (Germany)" lang="DE-DE"/><termGrp><term>beschlagnahmen</term></termGrp></languageGrp>
        </conceptGrp>
        </mtf>
        """;

    /// <summary>The capture termbase as the service answers for it alone, fields included.</summary>
    private static JsonObject CaptureJson() => new()
    {
        ["id"] = "tb1", ["name"] = "Capture", ["description"] = "Invented entries.", ["copyright"] = "multifarious",
        ["location"] = new JsonObject { ["id"] = "loc1", ["name"] = "loc1" },
        ["termbaseStructure"] = new JsonObject
        {
            ["languages"] = new JsonArray(Capture.Languages.Select(l => (JsonNode)new JsonObject { ["languageCode"] = l.Code, ["englishName"] = l.EnglishName }).ToArray()),
            ["fields"] = new JsonArray(CaptureFields.Select(f => (JsonNode)new JsonObject
            {
                ["id"] = f.Id, ["name"] = f.Name, ["level"] = f.Level, ["dataType"] = f.DataType, ["allowMultiple"] = f.AllowMultiple,
                ["isMandatory"] = f.IsMandatory, ["allowCustomValues"] = false,
                ["pickListValues"] = new JsonArray(f.Picklist.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()),
            }).ToArray()),
        },
    };

    private static IEnumerable<XElement> Concepts(string xml) => XDocument.Parse(xml).Root!.Elements("conceptGrp");

    // ---- Download mapping ----

    [Fact]
    public void A_download_defines_languages_fields_and_levels_from_the_structure()
    {
        var download = CloudMapping.ForDownload(Capture, Concepts(Export));
        var d = download.Definition;
        Assert.Equal("Capture", d.Name);
        Assert.Equal(["German (Germany)/DE-DE", "French/FR", "English (United Kingdom)/EN-GB"], d.Languages.Select(l => $"{l.Name}/{l.Locale}"));
        Assert.Equal(FieldType.Picklist, d.Field("Subject")!.Type);
        Assert.Equal(["Legal", "Medical"], d.Field("Subject")!.Picklist);
        Assert.Equal(FieldType.Boolean, d.Field("Reviewed")!.Type);
        Assert.Equal(FieldType.Date, d.Field("Created on")!.Type);
        // Score holds 3.75: Text.  Count holds 12 and 4: Number.
        Assert.Equal(FieldType.Text, d.Field("Score")!.Type);
        Assert.Equal(FieldType.Number, d.Field("Count")!.Type);
        Assert.Equal(["Score (language)"], download.NumbersAsText);
        Assert.Equal(FieldType.Text, d.Field(CloudMapping.StatusField)!.Type);

        Assert.Equal(["Subject", "Note", "Reviewed", "Created on", "Index level"], d.Structure.Children.Select(c => c.Name));
        Assert.Equal(["Definition", "Score", "Term level"], d.IndexLevel!.Children.Select(c => c.Name));
        Assert.Equal(["Status", "Context", "Count", CloudMapping.StatusField], d.TermLevel!.Children.Select(c => c.Name));
        Assert.True(d.Structure.Children.Single(c => c.Name == "Note").Multiple);
        Assert.False(d.Structure.Children.Single(c => c.Name == "Subject").Multiple);
    }

    [Fact]
    public void A_downloaded_entry_is_named_coded_and_converted_the_ttb_way()
    {
        var download = CloudMapping.ForDownload(Capture, Concepts(Export));
        var entries = Concepts(Export).Select(download.ToEntry).ToList();
        var first = entries[0];
        Assert.Null(first.Xml.Element("concept")!.Attribute("alternativeId"));
        Assert.Empty(first.Xml.Descendants("transac").Attributes("target"));
        Assert.Equal("service user", first.Transactions.Single().User);
        Assert.Equal(FieldValues.BooleanTrue, first.Fields.Single(f => f.Type == "Reviewed").Value);
        Assert.Equal("2026-11-29-08:30:00", first.Fields.Single(f => f.Type == "Created on").Value);
        var english = first.Language("English (United Kingdom)")!;
        Assert.Equal("EN-GB", english.Locale);
        var seize = english.Terms.Single();
        Assert.Equal("preferred", seize.Fields.Single(f => f.Type == CloudMapping.StatusField).Value);
        Assert.DoesNotContain(seize.Fields, f => f.Type == CloudMapping.SystemStatus);
        Assert.Equal("3.75", english.Fields.Single(f => f.Type == "Score").Value);
        // A false boolean is no value in a .ttb.
        Assert.DoesNotContain(entries[1].Fields, f => f.Type == "Reviewed");
        Assert.Equal("DE-DE", entries[1].Language("German (Germany)")!.Locale);
    }

    [Fact]
    public void One_name_with_two_types_at_two_levels_names_the_lower_one_with_its_level()
    {
        CloudField[] fields = [new("a", "Status", "entry", "picklist", ["New", "Done"], false, false), new("b", "Status", "term", "text", [], false, false),
            new("c", "Note", "entry", "text", [], true, false), new("d", "Note", "term", "text", [], true, false)];
        var tb = Capture with { Fields = fields };
        var download = CloudMapping.ForDownload(tb, []);
        Assert.Equal(FieldType.Picklist, download.Definition.Field("Status")!.Type);
        Assert.Equal(FieldType.Text, download.Definition.Field("Status (term)")!.Type);
        Assert.Contains(download.Definition.TermLevel!.Children, c => c.Name == "Status (term)");
        // Note has one type: one field at both levels.
        Assert.Single(download.Definition.Fields, f => f.Name == "Note");
        var entry = download.ToEntry(XElement.Parse("<conceptGrp><concept>-1</concept><languageGrp><language type='French' lang='FR'/><termGrp><term>x</term><descripGrp><descrip type='Status'>ok</descrip></descripGrp></termGrp></languageGrp></conceptGrp>"));
        Assert.Equal("Status (term)", entry.Languages.Single().Terms.Single().Fields.Single().Type);
    }

    // ---- Upload mapping ----

    /// <summary>A .ttb definition with what the cloud can't hold: a sub-field, a multimedia field, a link.</summary>
    private static TermbaseDefinition Rich()
    {
        var d = new TermbaseDefinition { Name = "Rich" };
        d.Languages.Add(new IndexDefinition("English", "EN-GB"));
        d.Languages.Add(new IndexDefinition("Klingon", "XX-QQ"));
        d.Fields.Add(new FieldDefinition { Name = "Definition", Type = FieldType.Text });
        d.Fields.Add(new FieldDefinition { Name = "Source", Type = FieldType.Text });
        d.Fields.Add(new FieldDefinition { Name = "Picture", Type = FieldType.Multimedia });
        d.Fields.Add(new FieldDefinition { Name = "Approved", Type = FieldType.Boolean });
        d.Fields.Add(new FieldDefinition { Name = "Checked", Type = FieldType.Date });
        d.Fields.Add(new FieldDefinition { Name = "Uses", Type = FieldType.Number });
        d.Fields.Add(new FieldDefinition { Name = CloudMapping.StatusField, Type = FieldType.Text });
        var definition = new StructureNode { Name = "Definition", Level = StructureLevel.Field, Multiple = false, Mandatory = true };
        definition.Children.Add(new StructureNode { Name = "Source", Level = StructureLevel.Field, Multiple = false });
        d.Structure.Children.Insert(0, new StructureNode { Name = "Approved", Level = StructureLevel.Field, Multiple = false });
        d.Structure.Children.Insert(1, new StructureNode { Name = "Checked", Level = StructureLevel.Field, Multiple = false });
        d.Structure.Children.Insert(2, new StructureNode { Name = "Picture", Level = StructureLevel.Field });
        d.IndexLevel!.Children.Insert(0, definition);
        d.TermLevel!.Children.Add(new StructureNode { Name = "Uses", Level = StructureLevel.Field, Multiple = false });
        d.TermLevel!.Children.Add(new StructureNode { Name = CloudMapping.StatusField, Level = StructureLevel.Field, Multiple = false });
        return d;
    }

    private const string RichEntry = """
        <conceptGrp><concept>42</concept>
          <transacGrp><transac type="origination">ann</transac><date>2026-01-02T03:04:05</date></transacGrp>
          <descripGrp><descrip type="Approved">√</descrip></descripGrp>
          <descripGrp><descrip type="Checked">2026-03-04-05:06:07</descrip></descripGrp>
          <descripGrp multimedia="3"><descrip type="Picture">dog.png</descrip></descripGrp>
          <languageGrp><language type="English" lang="EN-GB"/>
            <descripGrp><descrip type="Definition">A dog, see <xref Tlink="Entry:2">hound</xref>.</descrip>
              <descripGrp><descrip type="Source">Field guide</descrip></descripGrp>
            </descripGrp>
            <termGrp><term>dog</term>
              <descripGrp><descrip type="Uses">3</descrip></descripGrp>
              <descripGrp><descrip type="Trados Cloud status">admitted</descrip></descripGrp>
            </termGrp>
          </languageGrp>
          <languageGrp><language type="Klingon" lang="XX-QQ"/><termGrp><term>targ</term></termGrp></languageGrp>
        </conceptGrp>
        """;

    [Fact]
    public void An_upload_flattens_sub_fields_and_leaves_out_multimedia_and_unknown_languages()
    {
        var upload = CloudMapping.ForUpload(Rich());
        Assert.Equal(["en-GB"], upload.Languages.Select(l => l.Code));
        Assert.Equal("Klingon", upload.UnknownLanguages.Single().Name);
        Assert.Equal(["Picture"], upload.LeftOut);
        Assert.Equal([("language", "Source")], upload.Flattened);
        Assert.True(upload.HasStatus);
        Assert.Equal(["entry Approved boolean", "entry Checked date", "language Definition text", "language Source text", "term Uses double"],
            upload.Fields.Select(f => $"{f.Level} {f.Name} {f.DataType}"));
        Assert.True(upload.Fields.Single(f => f.Name == "Definition").IsMandatory);
        // A flattened sub-field may repeat, as its field may hold one each time.
        Assert.True(upload.Fields.Single(f => f.Name == "Source").AllowMultiple);
    }

    [Fact]
    public void An_entry_for_import_is_flat_converted_and_counted()
    {
        var upload = CloudMapping.ForUpload(Rich());
        var counts = new UploadCounts();
        var xml = CloudMapping.ForImport(new Entry(XElement.Parse(RichEntry)), upload, counts);
        Assert.Equal("42", xml.Element("concept")!.Value);
        Assert.Equal("ann", xml.Element("transacGrp")!.Element("transac")!.Value);
        Assert.Equal(["Approved=true", "Checked=2026-03-04 05:06:07"], xml.Elements("descripGrp").Select(g => $"{g.Element("descrip")!.Attribute("type")!.Value}={g.Element("descrip")!.Value}"));
        var english = xml.Elements("languageGrp").Single();
        Assert.Equal("EN-GB", english.Element("language")!.Attribute("lang")!.Value);
        Assert.Equal(["Definition=A dog, see .", "Source=Field guide"], english.Elements("descripGrp").Select(g => $"{g.Element("descrip")!.Attribute("type")!.Value}={g.Element("descrip")!.Value}"));
        Assert.Empty(english.Descendants("descripGrp").Elements("descripGrp"));
        var term = english.Element("termGrp")!;
        Assert.Equal(["Uses=3", "SYSTEM TermStatus=admitted"], term.Elements("descripGrp").Select(g => $"{g.Element("descrip")!.Attribute("type")!.Value}={g.Element("descrip")!.Value}"));
        Assert.Equal(1, counts.Entries);
        Assert.Equal(1, counts.EntriesFlattened);
        Assert.Equal(1, counts.EntriesWithLeftOut);
        Assert.Equal(1, counts.LeftOutValues);
        Assert.Equal(1, counts.LinksLeftOut);
        Assert.Equal(1, counts.LanguagesLeftOut);
    }

    [Fact]
    public void A_downloaded_definition_uploads_back_to_the_same_fields()
    {
        var download = CloudMapping.ForDownload(Capture, Concepts(Export));
        var upload = CloudMapping.ForUpload(download.Definition);
        // Score came down as Text (a value wasn't whole), so it goes back as text; the others as they were.
        var expected = CaptureFields.Select(f => $"{f.Level} {f.Name} {(f.Name == "Score" ? "text" : f.DataType)} {f.AllowMultiple}");
        Assert.Equal(expected.Order(), upload.Fields.Select(f => $"{f.Level} {f.Name} {f.DataType} {f.AllowMultiple}").Order());
        Assert.Equal(["de-DE", "fr", "en-GB"], upload.Languages.Select(l => l.Code));
        Assert.True(upload.HasStatus);
        var counts = new UploadCounts();
        var back = CloudMapping.ForImport(download.ToEntry(Concepts(Export).First()), upload, counts);
        Assert.Equal("preferred", back.Descendants("descrip").Single(d => d.Attribute("type")!.Value == CloudMapping.SystemStatus).Value);
        Assert.Equal("2026-11-29 08:30:00", back.Descendants("descrip").Single(d => d.Attribute("type")!.Value == "Created on").Value);
        Assert.Equal("true", back.Descendants("descrip").Single(d => d.Attribute("type")!.Value == "Reviewed").Value);
    }

    [Fact]
    public void An_import_check_finds_languages_and_fields_the_termbase_lacks()
    {
        var check = CloudMapping.CheckImport(Capture, Concepts("""
            <mtf>
              <conceptGrp><concept>1</concept><descripGrp><descrip type="Domain">x</descrip></descripGrp>
                <languageGrp><language type="Spanish" lang="ES"/><termGrp><term>a</term></termGrp></languageGrp>
                <languageGrp><language type="English" lang="en-gb"/><termGrp><term>b</term><descripGrp><descrip type="Status">Preferred</descrip></descripGrp><descripGrp><descrip type="SYSTEM TermStatus">preferred</descrip></descripGrp></termGrp></languageGrp></conceptGrp>
              <conceptGrp><concept>2</concept><languageGrp><language type="Spanish" lang="ES"/><termGrp><term>c</term><descripGrp><descrip type="Subject">Legal</descrip></descripGrp></termGrp></languageGrp></conceptGrp>
            </mtf>
            """));
        Assert.Equal(2, check.Entries);
        Assert.Equal(2, check.Languages["ES"]);
        Assert.Single(check.Languages);
        Assert.Equal(1, check.Fields[("entry", "Domain")]);
        Assert.Equal(1, check.Fields[("term", "Subject")]);
        Assert.Equal(2, check.Fields.Count);
        Assert.False(check.Clean);
    }

    // ---- The service ----

    [Fact]
    public async Task Termbases_are_listed_page_by_page_with_their_structure()
    {
        var stand = new Stand();
        stand.On("GET", "/termbases", r =>
        {
            var skip = int.Parse(Query(r, "skip"));
            var items = Enumerable.Range(skip, skip == 0 ? 100 : 20).Select(i => (JsonNode)new JsonObject
            {
                ["id"] = $"tb{i}", ["name"] = $"Termbase {i}", ["location"] = new JsonObject { ["id"] = "loc1", ["name"] = "Root" },
                ["termbaseStructure"] = new JsonObject
                {
                    ["languages"] = new JsonArray(new JsonObject { ["languageCode"] = "en-GB", ["englishName"] = "English (United Kingdom)" }),
                    ["fields"] = new JsonArray(new JsonObject { ["id"] = "f1", ["name"] = "Note", ["level"] = "entry", ["dataType"] = "text", ["allowMultiple"] = true, ["pickListValues"] = new JsonArray() }),
                },
            }).ToArray();
            return Json(new JsonObject { ["itemCount"] = 120, ["items"] = new JsonArray(items) });
        });
        var list = await stand.Service.ListTermbasesAsync(Cancel);
        Assert.Equal(120, list.Count);
        Assert.Equal(2, stand.Calls.Count(c => c.Path == "/termbases"));
        Assert.Equal("Termbase 119", list[^1].Name);
        Assert.Equal(new CloudLanguage("en-GB", "English (United Kingdom)"), list[0].Languages.Single());
        // The list never gives fields (Docs/Research/Trados_Cloud_API.md): a listed termbase says it hasn't read them.
        Assert.All(list, t => Assert.False(t.FieldsRead));
        Assert.Contains("termbaseStructure.languages", stand.Calls[0].Query);
    }

    [Fact]
    public async Task A_termbase_read_on_its_own_has_its_fields()
    {
        var stand = new Stand();
        stand.On("GET", "/termbases/tb1", _ => Json(CaptureJson()));
        var tb = await stand.Service.GetTermbaseAsync("tb1", Cancel);
        Assert.True(tb.FieldsRead);
        Assert.Equal(CaptureFields.Select(f => f.Name), tb.Fields.Select(f => f.Name));
        var note = tb.Fields.Single(f => f.Name == "Note");
        Assert.Equal(("entry", "text", true), (note.Level, note.DataType, note.AllowMultiple));
        Assert.Equal(["Legal", "Medical"], tb.Fields.Single(f => f.Name == "Subject").Picklist);
        Assert.Contains("termbaseStructure.fields.dataType", stand.Calls[0].Query);
    }

    [Fact]
    public void Folders_name_their_path_without_the_root()
    {
        var root = CloudTermbaseService.ReadFolder(JsonNode.Parse("""{"id":"r","name":"6412abc","path":[]}""")!);
        var deep = CloudTermbaseService.ReadFolder(JsonNode.Parse("""{"id":"a","name":"Acids","path":[{"hasParent":true,"id":"v","name":"Vendors"},{"hasParent":false,"id":"r","name":"6412abc"}]}""")!);
        Assert.True(root.IsRoot);
        Assert.False(deep.IsRoot);
        Assert.Equal("Vendors › Acids", deep.Path);
    }

    [Fact]
    public async Task An_export_waits_for_its_job_and_downloads_it()
    {
        var stand = new Stand();
        var polls = 0;
        stand.On("POST", "/termbases/tb1/exports", _ => Json(new JsonObject { ["id"] = "x1", ["status"] = "queued" }));
        stand.On("GET", "/termbases/tb1/exports/x1", _ => Json(new JsonObject { ["id"] = "x1", ["status"] = ++polls < 3 ? "processing" : "done" }));
        stand.On("GET", "/termbases/tb1/exports/x1/download", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Export) });
        var statuses = new List<string>();
        var path = Path.Combine(_folder, "out.xml");
        await stand.Service.ExportAsync("tb1", CloudFileFormat.Xml, path, new SyncProgress<string>(statuses.Add), Cancel);
        Assert.Equal(Export, File.ReadAllText(path));
        Assert.Equal(["queued", "processing", "processing", "done"], statuses);
        Assert.Equal("""{"format":"xml","properties":{"downloadCompressed":false}}""", stand.Calls.First(c => c.Method == "POST").Body);
    }

    [Fact]
    public async Task A_job_that_fails_says_so()
    {
        var stand = new Stand();
        stand.On("POST", "/termbases/tb1/imports", _ => Json(new JsonObject { ["id"] = "i1", ["status"] = "queued" }));
        stand.On("GET", "/termbases/tb1/imports/i1", _ => Json(new JsonObject { ["id"] = "i1", ["status"] = "failed" }));
        var file = Path.Combine(_folder, "in.xml");
        File.WriteAllText(file, Export);
        var ex = await Assert.ThrowsAsync<CloudException>(() => stand.Service.ImportAsync("tb1", file, CloudDuplicates.Ignore, null, Cancel));
        Assert.Equal(CloudProblem.JobFailed, ex.Failure.Problem);
        Assert.Equal("failed", ex.Failure.Values.Single());
        Assert.Contains("duplicateEntriesStrategy=ignore", stand.Calls.First(c => c.Method == "POST").Query);
    }

    [Fact]
    public async Task A_download_makes_a_ttb_with_the_entries_and_their_history()
    {
        var stand = new Stand();
        stand.On("GET", "/termbases/tb1", _ => Json(CaptureJson()));
        stand.On("POST", "/termbases/tb1/exports", _ => Json(new JsonObject { ["id"] = "x1", ["status"] = "done" }));
        stand.On("GET", "/termbases/tb1/exports/x1/download", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Export) });
        var path = Path.Combine(_folder, "capture.ttb");
        // As listed: no fields.  The download reads the termbase again for them.
        var result = await CloudTransfers.DownloadAsync(stand.Service, Capture with { Fields = [], FieldsRead = false }, path, "tester", null, Cancel);
        Assert.Equal(2, result.Entries);
        Assert.Equal(["Score (language)"], result.NumbersAsText);
        using var ttb = TtbTermbase.Open(path, readOnly: true);
        Assert.Equal("Capture", ttb.Name);
        Assert.Equal(FieldType.Picklist, ttb.Definition.Field("Subject")!.Type);
        var entries = ttb.EntryIds().Select(id => ttb.GetEntry(id)!).ToList();
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.Language("English (United Kingdom)")?.Terms.Single().Text == "seize");
        // The cloud's history is kept, not replaced by the person downloading.
        Assert.Equal("service user", entries.Single(e => e.Language("English (United Kingdom)") is not null).Transactions.First().User);
        Assert.Empty(Directory.GetFiles(CloudTransfers.WorkFolder));
    }

    [Fact]
    public async Task An_upload_writes_the_entries_creates_the_termbase_and_imports_them()
    {
        var source = Path.Combine(_folder, "rich.ttb");
        using (var ttb = TtbTermbase.Create(source, Rich()))
            ttb.AddEntries([new Entry(XElement.Parse(RichEntry))], "tester");
        using var open = TtbTermbase.Open(source, readOnly: true);
        var plan = await CloudTransfers.PrepareUploadAsync(open, null, Cancel);
        Assert.Equal(1, plan.Counts.Entries);
        var written = XDocument.Load(plan.File);
        Assert.Single(written.Root!.Elements("conceptGrp"));

        var stand = new Stand();
        JsonNode? created = null;
        stand.On("POST", "/termbases", r =>
        {
            created = JsonNode.Parse(r.Body);
            return Json(new JsonObject { ["id"] = "new1", ["name"] = "Rich", ["location"] = new JsonObject { ["id"] = "loc1", ["name"] = "Root" } }, HttpStatusCode.Created);
        });
        stand.On("POST", "/termbases/new1/imports", _ => Json(new JsonObject { ["id"] = "i1", ["status"] = "done" }));
        stand.On("GET", "/termbases/new1/entries", _ => Json(new JsonObject { ["itemCount"] = 1, ["items"] = new JsonArray() }));
        var made = await CloudTransfers.UploadAsync(stand.Service, plan, "Rich", "Uploaded.", "multifarious", "loc1", null, Cancel);
        Assert.Equal(1, made.Entries);
        Assert.Equal("loc1", created!["location"]!.GetValue<string>());
        Assert.Equal(["en-GB"], created["termbaseStructure"]!["languages"]!.AsArray().Select(l => l!["languageCode"]!.GetValue<string>()));
        Assert.Equal(5, created["termbaseStructure"]!["fields"]!.AsArray().Count);
        Assert.Contains("duplicateEntriesStrategy=overwrite", stand.Calls.Single(c => c.Path == "/termbases/new1/imports").Query);
        Assert.False(File.Exists(plan.File));
    }

    // ---- The stand-in ----

    private static string Query(Stand.Call call, string name) =>
        call.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).FirstOrDefault(p => p[0] == name)?[1] ?? "";

    private static HttpResponseMessage Json(JsonNode json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json") };

    /// <summary>Reports at once, so the order of reports can be checked.</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    /// <summary>The sign-in service and the API, answering by method and path; calls are recorded.</summary>
    private sealed class Stand : HttpMessageHandler
    {
        public sealed record Call(string Method, string Path, string Query, string Body);

        private readonly Dictionary<(string, string), Func<Call, HttpResponseMessage>> _routes = [];

        public Stand()
        {
            var account = new CloudAccount { TenantId = "t", ClientId = "c", ApiHost = "https://api.test" };
            account.SetSecret("s");
            Service = new CloudTermbaseService(new TradosCloudClient(account, null, new HttpClient(this)) { AuthAddress = "https://auth.test/token" });
        }

        public CloudTermbaseService Service { get; }
        public List<Call> Calls { get; } = [];

        public void On(string method, string path, Func<Call, HttpResponseMessage> answer) => _routes[(method, path)] = answer;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri!.Host == "auth.test")
                return Json(new JsonObject { ["access_token"] = "token", ["expires_in"] = 86400 });
            var path = request.RequestUri.AbsolutePath["/public-api/v1".Length..];
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel);
            var call = new Call(request.Method.Method, path, request.RequestUri.Query, body);
            Calls.Add(call);
            return _routes.TryGetValue((call.Method, path), out var answer) ? answer(call) : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
        }
    }
}
