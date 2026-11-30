using System.Globalization;
using System.Text;
using Vocabula.Ai;
using Vocabula.Ai.Extraction;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Tests;

/// <summary>
/// An extraction kept in a file (#49): segments, candidates and pairings rebuilt exactly; the review, merges and edits
/// kept; a changed source noticed; the review carried over a run; and a new extraction empty.
/// </summary>
public sealed class ExtractionProjectTests : IDisposable
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public ExtractionProjectTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Tmx(params (string Source, string Target)[] extra)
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
        }.Concat(extra);
        var body = string.Concat(units.Select(u =>
            $"<tu><tuv xml:lang=\"en-GB\"><seg>{u.Item1}</seg></tuv><tuv xml:lang=\"de-DE\"><seg>{u.Item2}</seg></tuv></tu>"));
        var path = Path.Combine(_folder, "memory.tmx");
        File.WriteAllText(path, $"<?xml version=\"1.0\"?><tmx version=\"1.4\"><header srclang=\"en-GB\"/><body>{body}</body></tmx>", new UTF8Encoding(false));
        return path;
    }

    private async Task<ExtractionSession> Run(string tmx)
    {
        var session = new ExtractionSession(new AssistantSettings(), new ExtractOptions());
        session.Sources.Add(ExtractionSource.Open(tmx));
        (session.SourceLanguage, session.TargetLanguage) = ("en-GB", "de-DE");
        await session.RunAsync(null, Cancel);
        return session;
    }

    [Fact]
    public void Candidates_and_pairings_come_back_as_they_were()
    {
        var english = CultureInfo.GetCultureInfo("en-GB");
        List<SourceSegment> segments =
        [
            new("a.docx", "1", "Insert the ink cartridges.", "Setzen Sie die Tintenpatronen ein.", SegmentStatus.TranslationApproved, true),
            new("a.docx", "2", "Remove the ink cartridge.", "Entfernen Sie die Tintenpatrone.", SegmentStatus.Translated, false),
            new("b.docx", "1", "The ink cartridge is empty.", null, SegmentStatus.NoStatus, false),
        ];
        var candidates = CandidateExtractor.Extract(segments, english, cancel: Cancel);
        var pairings = TermPairing.Pair(segments, candidates, CultureInfo.GetCultureInfo("de-DE"), cancel: Cancel);
        var ink = candidates.Single(c => c.Text.StartsWith("ink cartridge", StringComparison.Ordinal));
        Assert.True(ink.UseBaseForm("ink cartridge"));

        var (backSegments, backCandidates, backPairings) = ExtractionFile.Read(ExtractionFile.Write(segments, candidates, pairings.Cast<CandidatePairing?>().ToList()));
        Assert.Equal(segments, backSegments);
        Assert.Equal(candidates.Count, backCandidates.Count);
        for (var i = 0; i < candidates.Count; i++)
        {
            var (a, b) = (candidates[i], backCandidates[i]);
            Assert.Equal((a.Key, a.Text, a.Words, a.CValue, a.Methods, a.BaseForm, a.Segments, a.Documents), (b.Key, b.Text, b.Words, b.CValue, b.Methods, b.BaseForm, b.Segments, b.Documents));
            Assert.Equal(a.Forms, b.Forms);
            Assert.Equal(a.Occurrences, b.Occurrences);
            var (p, q) = (pairings[i], backPairings[i]!);
            Assert.Equal(p.PairedSegments, q.PairedSegments);
            Assert.Equal(p.Preferred?.Entry, q.Preferred?.Entry);
            Assert.Equal(p.Variants.Select(v => v.Entry), q.Variants.Select(v => v.Entry));
            Assert.Equal(p.Unmatched, q.Unmatched);
            Assert.Equal(p.Suggestions.Select(s => (s.Text, s.Dice, s.Cooccurrences)), q.Suggestions.Select(s => (s.Text, s.Dice, s.Cooccurrences)));
        }
    }

    [Fact]
    public async Task An_extraction_opens_with_its_review_merges_and_edits()
    {
        var session = await Run(Tmx());
        var ink = session.Rows.Single(r => r.Term == "ink cartridge");
        var toner = session.Rows.Single(r => r.Term == "toner cartridge");
        var tray = session.Rows.Single(r => r.Term == "paper tray");
        ink.State = ReviewState.Accepted;
        ink.EditedTarget = "Druckerpatrone";
        tray.State = ReviewState.Rejected;
        session.Merge([ink, toner]);
        var path = Path.Combine(_folder, "Printing" + ExtractionProject.Extension);
        ExtractionProject.Write(ExtractionProject.ToJson(session, null), path);

        var opened = new ExtractionSession(new AssistantSettings(), new ExtractOptions());
        var result = ExtractionProject.Open(opened, path);
        Assert.Empty(result.Missing);
        Assert.Empty(result.Changed);
        Assert.Equal(path, opened.FilePath);
        Assert.Equal(("en-GB", "de-DE"), (opened.SourceLanguage, opened.TargetLanguage));
        Assert.Equal(session.Segments.Count, opened.Segments.Count);
        Assert.Equal(session.Rows.Select(r => (r.Number, r.Term, r.Target, r.State)), opened.Rows.Select(r => (r.Number, r.Term, r.Target, r.State)));
        var back = opened.Rows.Single(r => r.Term == "ink cartridge");
        Assert.Equal("Druckerpatrone", back.Target);
        Assert.Equal("toner cartridge", Assert.Single(back.Merged).Term);
        Assert.DoesNotContain(opened.Rows, r => r.Term == "toner cartridge");
        // The segments count as read, so the estimate doesn't read them again.
        Assert.Same(opened.Segments, opened.Read(Cancel));
    }

    [Fact]
    public async Task A_changed_source_is_noticed_and_a_run_keeps_the_review_of_candidates_found_again()
    {
        var tmx = Tmx();
        var session = await Run(tmx);
        session.Rows.Single(r => r.Term == "ink cartridge").State = ReviewState.Accepted;
        session.Rows.Single(r => r.Term == "paper tray").EditedTarget = "Papierschacht";
        var path = Path.Combine(_folder, "Printing" + ExtractionProject.Extension);
        ExtractionProject.Write(ExtractionProject.ToJson(session, null), path);

        // The memory grows a unit after the save.
        Tmx(("Check the ink cartridge.", "Prüfen Sie die Tintenpatrone."));
        File.SetLastWriteTimeUtc(tmx, DateTime.UtcNow.AddMinutes(1));
        var opened = new ExtractionSession(new AssistantSettings(), new ExtractOptions());
        var result = ExtractionProject.Open(opened, path);
        Assert.Equal(["memory.tmx"], result.Changed);
        Assert.Equal(["memory.tmx"], opened.ChangedSources);

        // Run reads it again: the new unit's occurrence counts, and the review stays with the candidates.
        await opened.RunAsync(null, Cancel);
        Assert.Equal(9, opened.Segments.Count);
        var ink = opened.Rows.Single(r => r.Term == "ink cartridge");
        Assert.Equal(4, ink.Candidate.Frequency);
        Assert.Equal(ReviewState.Accepted, ink.State);
        Assert.Equal("Papierschacht", opened.Rows.Single(r => r.Term == "paper tray").Target);
        Assert.Empty(opened.ChangedSources);
    }

    [Fact]
    public async Task A_missing_source_leaves_its_segments_and_a_new_extraction_is_empty()
    {
        var tmx = Tmx();
        var session = await Run(tmx);
        var path = Path.Combine(_folder, "Printing" + ExtractionProject.Extension);
        ExtractionProject.Write(ExtractionProject.ToJson(session, null), path);
        File.Delete(tmx);

        var opened = new ExtractionSession(new AssistantSettings(), new ExtractOptions());
        var result = ExtractionProject.Open(opened, path);
        Assert.Equal(["memory.tmx"], result.Missing);
        Assert.Empty(opened.Sources);
        Assert.Equal(session.Rows.Count, opened.Rows.Count);
        Assert.Equal(8, opened.Segments.Count);

        opened.Clear();
        Assert.False(opened.HasWork);
        Assert.Empty(opened.Segments);
        Assert.Null(opened.FilePath);
        Assert.Null(opened.SourceLanguage);
    }

    /// <summary>
    /// Writes "Printing.vextract" and its memory into the folder named by VOCABULA_TESTOUT, to open in vocabula for check
    /// pictures (--extract-open).  Skipped when the variable isn't set.
    /// </summary>
    [Fact]
    public async Task Writes_a_sample_extraction_for_check_pictures()
    {
        var folder = Environment.GetEnvironmentVariable("VOCABULA_TESTOUT");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "VOCABULA_TESTOUT is not set.");
        var tmx = Path.Combine(folder!, "Printing.tmx");
        File.Copy(Tmx(), tmx, overwrite: true);
        var session = await Run(tmx);
        session.Rows.Single(r => r.Term == "ink cartridge").State = ReviewState.Accepted;
        session.Rows.Single(r => r.Term == "paper tray").State = ReviewState.Rejected;
        ExtractionProject.Write(ExtractionProject.ToJson(session, null), Path.Combine(folder!, "Printing" + ExtractionProject.Extension));
        // Changed after the save, so opening says so.
        File.SetLastWriteTimeUtc(tmx, DateTime.UtcNow.AddMinutes(1));
    }

    [Fact]
    public void A_file_that_is_not_an_extraction_is_refused()
    {
        var path = Path.Combine(_folder, "other" + ExtractionProject.Extension);
        File.WriteAllText(path, "{\"something\": 1}");
        var session = new ExtractionSession(new AssistantSettings(), new ExtractOptions());
        Assert.Equal(ProjectError.Unreadable, Assert.Throws<ProjectException>(() => ExtractionProject.Open(session, path)).Error);
        File.WriteAllText(path, "{\"vocabula\": \"extraction\", \"version\": 99}");
        Assert.Equal(ProjectError.Newer, Assert.Throws<ProjectException>(() => ExtractionProject.Open(session, path)).Error);
        File.WriteAllText(path, "not json");
        Assert.Equal(ProjectError.Unreadable, Assert.Throws<ProjectException>(() => ExtractionProject.Open(session, path)).Error);
    }
}
