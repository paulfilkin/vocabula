using System.Globalization;
using System.Text.Json.Nodes;
using Vocabula.Ai;
using Vocabula.Ai.Extraction;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Tests;

/// <summary>
/// Stop words (#47): the Welsh list, the frequent short words of a language without a list, the person's own words
/// added and taken out, the current list cleaned of them, and the AI model run on the list as it stands.
/// </summary>
public sealed class StopWordTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    private static readonly CultureInfo Welsh = CultureInfo.GetCultureInfo("cy-GB");
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    private static SourceSegment S(string source, string? target = null) => new("a.docx", "1", source, target, SegmentStatus.Translated, false);

    [Fact]
    public void Welsh_has_a_list_of_its_grammar_words()
    {
        Assert.True(StopWords.HasList(Welsh));
        var words = StopWords.For(Welsh);
        foreach (var word in new[] { "yn", "ar", "gyfer", "mewn", "am", "ei", "yr", "mae", "o", "neu", "gall" })
            Assert.Contains(word, words);
    }

    [Fact]
    public void A_language_without_a_list_uses_the_short_words_found_in_many_segments()
    {
        Assert.False(StopWords.HasList(Polish));
        // "w" and "na" are in every segment, "drukarka" too but is long; "kabel" is short but rare.
        var texts = Enumerable.Range(0, 40).Select(i => i == 0 ? "kabel w drukarka na stole" : $"drukarka {i} w biurze na stole").ToList();
        var found = StopWords.Frequent(texts, Polish);
        Assert.Contains("w", found);
        Assert.Contains("na", found);
        Assert.DoesNotContain("drukarka", found);
        Assert.DoesNotContain("kabel", found);
        // Too few segments to say.
        Assert.Empty(StopWords.Frequent(texts.Take(StopWords.FrequentMinSegments - 1).ToList(), Polish));
    }

    [Fact]
    public void Own_words_are_added_and_built_in_ones_taken_out_in_lower_case()
    {
        var words = StopWords.Apply(StopWords.For(English), [" Printer "], ["The"], English);
        Assert.Contains("printer", words);
        Assert.DoesNotContain("the", words);
        Assert.Contains("and", words);
        Assert.True(StopWords.StartsOrEnds("Printer driver", words, English));
        Assert.True(StopWords.StartsOrEnds("ink and", words, English));
        Assert.False(StopWords.StartsOrEnds("ink printer cable", words, English));
        Assert.Equal(["ar", "gyfer"], StopWords.WordsOf("ar gyfer", Welsh));
    }

    [Fact]
    public void A_run_takes_the_stop_words_given()
    {
        List<SourceSegment> segments = [S("Insert the ink cartridge."), S("Remove the ink cartridge."), S("The ink cartridge is empty.")];
        Assert.Contains(CandidateExtractor.Extract(segments, English, cancel: Cancel), c => c.Text == "ink cartridge");
        var withInk = new CandidateOptions { StopWords = StopWords.Apply(StopWords.For(English), ["ink"], [], English) };
        var candidates = CandidateExtractor.Extract(segments, English, withInk, Cancel);
        Assert.DoesNotContain(candidates, c => c.Text.StartsWith("ink", StringComparison.Ordinal));
        Assert.Contains(candidates, c => c.Text == "cartridge");
    }

    private static string Tmx(string folder)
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
        var path = Path.Combine(folder, "memory.tmx");
        File.WriteAllText(path, $"<?xml version=\"1.0\"?><tmx version=\"1.4\"><header srclang=\"en-GB\"/><body>{body}</body></tmx>");
        return path;
    }

    [Fact]
    public async Task The_persons_words_are_kept_as_changes_and_rejecting_as_stop_words_cleans_the_list()
    {
        var folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var options = new ExtractOptions();
            var session = new ExtractionSession(new AssistantSettings(), options);
            session.Sources.Add(ExtractionSource.Open(Tmx(folder)));
            (session.SourceLanguage, session.TargetLanguage) = ("en-GB", "de-DE");
            await session.RunAsync(null, Cancel);
            Assert.Contains(session.Rows, r => r.Term == "ink cartridge");

            // Kept as the changes to the built-in list.
            session.SetStopWords(English, session.StopWordsFor(English).Where(w => w != "the").Append("Tray"));
            var changes = options.StopWords["en"];
            Assert.Equal(["tray"], changes.Added);
            Assert.Equal(["the"], changes.Removed);
            Assert.Contains("tray", session.StopWordsFor(English));

            // Rejecting "ink cartridge" as stop words: it is rejected and kept; "toner cartridge" ends with one and goes,
            // but an accepted "paper tray" stays although "tray" is a stop word now.
            var ink = session.Rows.Single(r => r.Term == "ink cartridge");
            var tray = session.Rows.Single(r => r.Term == "paper tray");
            tray.State = ReviewState.Accepted;
            var gone = session.RejectAsStopWords([ink]);
            Assert.True(gone > 0);
            Assert.Equal(ReviewState.Rejected, ink.State);
            Assert.Contains(ink, session.Rows);
            Assert.Contains(tray, session.Rows);
            Assert.DoesNotContain(session.Rows, r => r.Term == "toner cartridge");
            Assert.Contains("cartridge", options.StopWords["en"].Added);

            // Back to the built-in list: no changes are kept.
            session.SetStopWords(English, StopWords.For(English));
            Assert.False(options.StopWords.ContainsKey("en"));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>A model that answers the candidates request with the terms given.</summary>
    private sealed class CandidatesModel(JsonObject terms) : IChatProvider
    {
        public int Requests { get; private set; }

        public Task<ChatReply> CompleteAsync(string system, IReadOnlyList<ChatTurn> turns, IReadOnlyList<ToolSpec> tools, CancellationToken cancel, Action<string>? onText = null)
        {
            Requests++;
            return Task.FromResult(new ChatReply("", [new ToolCall("c1", "report_terms", terms)], "tool_use", 100, 20));
        }
    }

    [Fact]
    public async Task The_AI_model_runs_on_the_list_as_it_stands_and_the_review_is_kept()
    {
        var folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var settings = new AssistantSettings();
            settings.SetApiKey(ModelProvider.Anthropic, "test-key");
            // Statistics first: the model steps off.
            var options = new ExtractOptions { ModelCandidates = false, ModelTargets = false, ModelBaseForms = false };
            var terms = new JsonObject { ["terms"] = new JsonArray(new JsonObject { ["term"] = "toner", ["segment"] = 7 }) };
            var model = new CandidatesModel(terms);
            var session = new ExtractionSession(settings, options, _ => model);
            session.Sources.Add(ExtractionSource.Open(Tmx(folder)));
            (session.SourceLanguage, session.TargetLanguage) = ("en-GB", "de-DE");
            await session.RunAsync(null, Cancel);
            Assert.Equal(0, model.Requests);
            Assert.False(session.CanRunModel);

            var ink = session.Rows.Single(r => r.Term == "ink cartridge");
            ink.State = ReviewState.Accepted;
            var tray = session.Rows.Single(r => r.Term == "paper tray");
            tray.State = ReviewState.Rejected;
            var before = session.Rows.Count;
            var last = session.Rows.Max(r => r.Number);

            // Then the model's candidates on the list as it is.
            options.ModelCandidates = true;
            Assert.True(session.CanRunModel);
            Assert.Equal([RunStage.ModelCandidates, RunStage.Pairing], session.PlannedModelRun());
            await session.RunModelAsync(null, Cancel);
            Assert.Equal(1, model.Requests);
            Assert.Equal(before + 1, session.Rows.Count);
            Assert.Same(ink, session.Rows.Single(r => r.Term == "ink cartridge"));
            Assert.Equal(ReviewState.Accepted, ink.State);
            Assert.Equal(ReviewState.Rejected, tray.State);
            var toner = session.Rows.Single(r => r.Term == "toner");
            Assert.True(toner.Number > last);
            Assert.True(toner.Candidate.Methods.HasFlag(CandidateMethods.Model));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }
}
