using System.Text;
using Microsoft.Data.Sqlite;
using Vocabula.Ai;
using Vocabula.Ai.Extraction;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// The Extract workspace's session (#16), as the workspace drives it: sources and their languages, reading, a run by
/// statistics with known terms and translations compared with the termbase, review, merging, and the entries built
/// for adding with the fields chosen.
/// </summary>
public sealed class ExtractionSessionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public ExtractionSessionTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private string Tmx()
    {
        var units = new[]
        {
            ("Insert the ink cartridge.", "Setzen Sie die Tintenpatrone ein."),
            ("Remove the ink cartridge.", "Entfernen Sie die Tintenpatrone."),
            ("The ink cartridge is empty.", "Die Tintenpatrone ist leer."),
            ("Close the paper tray.", "Schließen Sie das Papierfach."),
            ("Open the paper tray.", "Öffnen Sie das Papierfach."),
            ("The paper tray is full.", "Das Papierfach ist voll."),
            ("Replace the toner cartridge.", "Ersetzen Sie die Tonerkartusche."),
            ("The toner cartridge is new.", "Die Tonerkartusche ist neu."),
        };
        var body = string.Concat(units.Select(u =>
            $"<tu><tuv xml:lang=\"en-GB\"><seg>{u.Item1}</seg></tuv><tuv xml:lang=\"de-DE\"><seg>{u.Item2}</seg></tuv></tu>"));
        return Write("memory.tmx", $"<?xml version=\"1.0\"?><tmx version=\"1.4\"><header srclang=\"en-GB\"/><body>{body}</body></tmx>");
    }

    /// <summary>English and German; Definition at entry level; Context (text) and Status (picklist) at term level.  One entry: paper tray / Papierschacht.</summary>
    private TtbTermbase Termbase()
    {
        var def = new TermbaseDefinition { Name = "Printing" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Definition" });
        def.Fields.Add(new FieldDefinition { Name = "Context" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Proposed" } });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Definition", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Context", Level = StructureLevel.Field });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });
        var tb = TtbTermbase.Create(Path.Combine(_folder, "Printing.ttb"), def);
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm("paper tray");
        e.AddLanguage("German", "DE-DE").AddTerm("Papierschacht");
        tb.AddEntry(e, "ann");
        return tb;
    }

    private static ExtractionSession Session(ExtractOptions? options = null) => new(new AssistantSettings(), options ?? new ExtractOptions());

    [Fact]
    public void Sources_give_their_languages_and_are_read_in_the_ones_chosen()
    {
        var tmx = ExtractionSource.Open(Tmx());
        Assert.Equal(["en-GB", "de-DE"], tmx.SourceLanguages);
        var text = ExtractionSource.Open(Write("notes.txt", "Check the paper tray.\nThe paper tray is full."));
        Assert.Empty(text.SourceLanguages);
        Assert.True(text.Has("fr-FR"));
        Assert.Equal(SourceError.NotFound, Assert.Throws<SourceException>(() => ExtractionSource.Open(Path.Combine(_folder, "none.docx"))).Error);

        var session = Session();
        session.Sources.Add(tmx);
        session.Sources.Add(text);
        Assert.Equal(["en-GB", "de-DE"], session.SourceLanguages);
        session.SourceLanguage = "en-GB";
        Assert.Equal(["de-DE"], session.TargetLanguages);
        session.TargetLanguage = "de-DE";
        var segments = session.Read(Cancel);
        Assert.Equal(10, segments.Count);
        Assert.Equal(8, segments.Count(s => s.Target is not null));
        // Read once until something changes.
        Assert.Same(segments, session.Read(Cancel));
        session.TargetLanguage = null;
        Assert.All(session.Read(Cancel), s => Assert.Null(s.Target));
    }

    [Fact]
    public void A_document_alone_has_no_language_and_a_new_termbase_starts_with_the_sources_languages()
    {
        // A document's language comes from the termbase, so with none chosen there is nothing to read it in.
        var session = Session();
        session.Sources.Add(ExtractionSource.Open(Write("notes.txt", "Check the paper tray.")));
        Assert.Empty(session.SourceLanguages);
        Assert.Empty(session.LanguagesForNewTermbase);
        Assert.Empty(session.Read(Cancel));

        // With a memory beside it, a new termbase starts with the memory's languages, each once.
        session.Sources.Add(ExtractionSource.Open(Tmx()));
        Assert.Equal(["en-GB", "de-DE"], session.LanguagesForNewTermbase);
    }

    [Fact]
    public async Task A_project_whose_files_are_missing_is_counted_and_its_run_asks_the_model_nothing()
    {
        // Only the .sdlproj: its English and German files aren't beside it, as with a project whose folders were removed.
        Directory.CreateDirectory(Path.Combine(_folder, "Gone"));
        var project = Write(@"Gone\Gone.sdlproj", """
            <?xml version="1.0"?>
            <Project Guid="g" Version="4.0.0.0">
              <LanguageDirections><LanguageDirection SourceLanguageCode="en-GB" TargetLanguageCode="de-DE"/></LanguageDirections>
              <ProjectFiles>
                <ProjectFile Path="" Role="Translatable" Name="a.txt">
                  <LanguageFiles>
                    <LanguageFile LanguageCode="en-GB"><FileVersions><FileVersion VersionNumber="1" FileName="a.txt.sdlxliff" PhysicalPath="en-GB\a.txt.sdlxliff"/></FileVersions></LanguageFile>
                    <LanguageFile LanguageCode="de-DE"><FileVersions><FileVersion VersionNumber="2" FileName="a.txt.sdlxliff" PhysicalPath="de-DE\a.txt.sdlxliff"/></FileVersions></LanguageFile>
                  </LanguageFiles>
                </ProjectFile>
              </ProjectFiles>
            </Project>
            """);
        var source = ExtractionSource.Open(project);
        Assert.Equal((2, 2), (source.MissingFiles, source.FileCount));
        Assert.Equal(0, ExtractionSource.Open(Tmx()).MissingFiles);

        // A model is set up, and every model the run makes is counted.
        var settings = new AssistantSettings();
        settings.SetApiKey(ModelProvider.Anthropic, "test-key");
        var models = 0;
        var session = new ExtractionSession(settings, new ExtractOptions(), _ => { models++; throw new InvalidOperationException("No request is expected."); });
        session.Sources.Add(source);
        (session.SourceLanguage, session.TargetLanguage) = ("en-GB", "de-DE");
        Assert.True(session.ModelReady);
        Assert.Empty(session.Read(Cancel));

        await session.RunAsync(null, Cancel);
        Assert.Empty(session.Rows);
        Assert.Empty(session.Reports);
        Assert.Equal(0, models);
    }

    [Fact]
    public async Task A_run_by_statistics_marks_known_terms_and_translations_differing_from_the_termbase()
    {
        using var tb = Termbase();
        var session = Session();
        session.Sources.Add(ExtractionSource.Open(Tmx()));
        (session.SourceLanguage, session.TargetLanguage, session.Termbase) = ("en-GB", "de-DE", tb);
        Assert.False(session.ModelReady);
        Assert.Empty(session.EstimateRun());

        await session.RunAsync(null, Cancel);
        Assert.Null(session.Model);
        var cartridge = Assert.Single(session.Rows, r => r.Term == "ink cartridge");
        Assert.Equal("Tintenpatrone", cartridge.Target);
        Assert.Null(cartridge.Candidate.Known);

        // Known, and translated differently in the text: shown, not only known.
        var tray = Assert.Single(session.Rows, r => r.Term == "paper tray");
        Assert.Equal("Papierfach", tray.Target);
        Assert.NotNull(tray.Candidate.Known);
        Assert.True(tray.Pairing!.DifferentFromTermbase);
        Assert.False(tray.KnownOnly);
        Assert.Equal("Papierschacht", Assert.Single(tray.Pairing.KnownTargets).Text);
    }

    [Fact]
    public async Task Accepted_rows_become_entries_with_the_fields_chosen_and_merged_rows_as_synonyms()
    {
        using var tb = Termbase();
        var options = new ExtractOptions { ContextField = "Context", DefinitionField = "Definition", StatusField = "Status", StatusValue = "Proposed" };
        var session = Session(options);
        session.Sources.Add(ExtractionSource.Open(Tmx()));
        (session.SourceLanguage, session.TargetLanguage, session.Termbase) = ("en-GB", "de-DE", tb);
        await session.RunAsync(null, Cancel);

        var cartridge = Assert.Single(session.Rows, r => r.Term == "ink cartridge");
        var ink = Assert.Single(session.Rows, r => r.Term == "toner cartridge");
        var count = session.Rows.Count;
        Assert.Same(cartridge, session.Merge([cartridge, ink]));
        Assert.Equal(count - 1, session.Rows.Count);
        cartridge.State = ReviewState.Accepted;
        cartridge.EditedTarget = "Druckerpatrone";

        var entries = session.EntriesToAdd();
        var (row, entry) = Assert.Single(entries);
        Assert.Same(cartridge, row);
        var english = entry.Language("English")!;
        Assert.Equal(["ink cartridge", ink.Term], english.Terms.Select(t => t.Text));
        var first = english.Terms.First();
        Assert.Equal("Insert the ink cartridge.", first.Fields.Single(f => f.Type == "Context").Value);
        Assert.All(english.Terms, t => Assert.Equal("Proposed", t.Fields.Single(f => f.Type == "Status").Value));
        var german = Assert.Single(entry.Language("German")!.Terms);
        Assert.Equal("Druckerpatrone", german.Text);
        // No draft definition, so no Definition field.
        Assert.Empty(entry.Fields);

        var (ids, _) = tb.AddEntries(entries.Select(e => e.Entry).ToList(), "ann");
        Assert.Single(ids);
    }

    [Fact]
    public void Rough_estimates_count_requests_and_tokens_for_the_terms_sent()
    {
        var settings = new AssistantSettings { Provider = ModelProvider.OpenAICompatible, Endpoint = "http://localhost:11434/v1" };
        var model = new ExtractionModel(settings);
        var targets = model.RoughEstimate(ExtractionStep.Targets, 25, 90);
        Assert.Equal(3, targets.Requests);
        Assert.Equal(25L * 5 * ExtractionModel.AnswerTokens, targets.OutputTokens);
        Assert.Equal(0m, targets.Cost);
        Assert.Equal(1, model.RoughEstimate(ExtractionStep.BaseForms, 50, 0).Requests);
        Assert.Equal(0, model.RoughEstimate(ExtractionStep.BaseForms, 0, 0).Requests);
    }
}
