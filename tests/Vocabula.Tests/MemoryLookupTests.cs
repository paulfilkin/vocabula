using System.Globalization;
using System.Text.Json.Nodes;
using Vocabula.Ai.Mcp;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Tests;

/// <summary>
/// Target terms from translation memory matches (#64): the segments sent for a candidate, the matches accepted, the
/// matches added as segments and paired on; and a lookup tool: its rank, its unfilled settings, its arguments, the
/// matches read from answers of several shapes, the plan and a run against the stand-in MCP server.
/// </summary>
public sealed class MemoryLookupTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private static SourceSegment Doc(string text, int n) => new("manual.docx", n.ToString(CultureInfo.InvariantCulture), text, null, SegmentStatus.NoStatus, false);

    /// <summary>A monolingual source with "printer" in four segments (twice the same) and "toner" in two.</summary>
    private static (List<SourceSegment> Segments, TermCandidate Printer, TermCandidate Toner) Source()
    {
        var segments = new List<SourceSegment>
        {
            Doc("Switch the printer on.", 1),
            Doc("The printer needs paper.", 2),
            Doc("Switch the printer on.", 3),
            Doc("Clean the printer every week.", 4),
            Doc("The toner is low.", 5),
            Doc("Replace the toner carefully.", 6),
        };
        var candidates = CandidateExtractor.Extract(segments, En, new CandidateOptions { MinFrequency = 2, MaxWords = 2 }, Cancel);
        return (segments, candidates.Single(c => c.Text == "printer"), candidates.Single(c => c.Text == "toner"));
    }

    [Fact]
    public void A_candidates_segments_are_sent_once_each_and_matches_must_hold_it_and_score_enough()
    {
        var (segments, printer, _) = Source();
        var sent = MemoryLookup.SegmentsToSend(printer, segments, max: 3);
        Assert.Equal(3, sent.Count);
        Assert.Equal(3, sent.Select(s => segments[s].Source).Distinct().Count());
        Assert.Equal(2, MemoryLookup.SegmentsToSend(printer, segments, max: 2).Count);

        Assert.True(MemoryLookup.Accept(printer, new MemoryMatch("Switch the printer off.", "Schalten Sie den Drucker aus.", 85), En, 70));
        Assert.True(MemoryLookup.Accept(printer, new MemoryMatch("Two printers.", "Zwei Drucker.", null), En, 70));
        Assert.False(MemoryLookup.Accept(printer, new MemoryMatch("Switch the printer off.", "Schalten Sie den Drucker aus.", 60), En, 70));
        Assert.False(MemoryLookup.Accept(printer, new MemoryMatch("Switch the scanner off.", "Schalten Sie den Scanner aus.", 99), En, 70));
        Assert.False(MemoryLookup.Accept(printer, new MemoryMatch("The printer.", "", 99), En, 70));
    }

    [Fact]
    public void Matches_become_segments_and_the_candidates_are_paired_on_them()
    {
        var (segments, printer, toner) = Source();
        var count = segments.Count;
        (TermCandidate, MemoryMatch)[] accepted =
        [
            (printer, new MemoryMatch("Switch the printer on.", "Schalten Sie den Drucker ein.", 100)),
            (printer, new MemoryMatch("The printer needs paper.", "Der Drucker braucht Papier.", 92)),
            (printer, new MemoryMatch("Clean the printer every week.", "Reinigen Sie den Drucker jede Woche.", 88)),
            (printer, new MemoryMatch("Switch the printer on.", "Schalten Sie den Drucker ein.", 100)),
            (toner, new MemoryMatch("The toner is low.", "Der Toner ist fast leer.", 100)),
        ];
        var matches = MemoryLookup.AddMatches(segments, accepted);
        Assert.Equal(count + 4, segments.Count);
        Assert.All(segments.Skip(count), s => Assert.True(MemoryLookup.IsMatch(s)));
        Assert.Equal("92%", segments[count + 1].Location);
        Assert.Equal(3, matches[printer].Count);

        var pairings = MemoryLookup.Pair(segments, [printer, toner], matches, De, cancel: Cancel);
        Assert.Equal("Drucker", pairings[0].Preferred?.Text);
        Assert.True(pairings[0].Preferred!.Methods.HasFlag(CandidateMethods.Memory));
        // One match is too few for statistics: the model's step is for that.
        Assert.Null(pairings[1].Preferred);
        Assert.Single(pairings[1].PairedSegments);
    }

    private static McpToolInfo Tool(string name, string schema, string description = "") =>
        new() { Name = name, Description = description, InputSchema = JsonNode.Parse(schema)!.AsObject() };

    [Fact]
    public void A_lookup_tools_settings_and_answers_are_read()
    {
        var lookup = Tool("tm_lookup", """{"type":"object","properties":{"segments":{"type":"array","items":{"type":"string"}},"source_language":{"type":"string"},"target_language":{"type":"string"},"memory_id":{"type":"string"}},"required":["segments","memory_id"]}""", "Fuzzy lookup in a translation memory");
        var translate = Tool("translate_text", """{"type":"object","properties":{"text":{"type":"string"}}}""", "Translates text");
        Assert.True(McpMemory.Rank(lookup) > McpMemory.Rank(translate));
        var guess = McpTranslation.Guess(lookup);
        Assert.Equal(("segments", "source_language", "target_language"), (guess.Text, guess.Source, guess.Target));
        Assert.Equal(["memory_id"], McpMemory.Unfilled(lookup, guess));
        Assert.Equal(50, McpMemory.PerCall(lookup, guess));
        Assert.Equal(1, McpMemory.PerCall(translate, McpTranslation.Guess(translate)));
        var other = McpMemory.Other("""{"memory_id":"tm-7"}""");
        Assert.Equal("""{"memory_id":"tm-7","segments":["a","b"],"source_language":"en-GB","target_language":"de-DE"}""",
            McpMemory.Arguments(lookup, guess, ["a", "b"], En, De, other).ToJsonString());
        Assert.Null(McpMemory.Other("  "));
        Assert.Throws<System.Text.Json.JsonException>(() => McpMemory.Other("[1]"));

        Assert.Null(McpMemory.ReadMatches("No matches found."));
        var flat = McpMemory.ReadMatches("""{"matches":[{"source":"The printer","target":"Der Drucker","score":0.92},{"sourceText":"A printer","targetText":"Ein Drucker","matchPercent":"75%"}]}""")!;
        Assert.Equal([("The printer", "Der Drucker", (double?)92), ("A printer", "Ein Drucker", 75)], flat.Select(m => (m.Source, m.Target, m.Score)));
        var nested = McpMemory.ReadMatches("""[{"results":[{"source":{"text":"Toner"},"translation":{"text":"Toner"},"similarity":100}]}]""")!;
        Assert.Equal(("Toner", "Toner", (double?)100), (nested[0].Source, nested[0].Target, nested[0].Score));
        Assert.Empty(McpMemory.ReadMatches("""{"matches":[]}""")!);
    }

    [Fact]
    public async Task A_plan_sends_each_text_once_and_a_lookup_counts_answers_it_cant_read()
    {
        var (segments, printer, toner) = Source();
        var plan = McpMemory.Plan([printer, toner], segments, perCall: 1);
        Assert.Equal(5, plan.Texts.Count);
        Assert.Equal(5, plan.Calls);
        Assert.Equal(plan.Texts.Sum(t => t.Length), plan.Characters);

        using var server = new McpClientTests.StandIn();
        var config = new McpServerConfig { Id = "standin", Name = "Stand-in", Transport = McpTransportKind.Http, Url = server.Url, TimeoutSeconds = 10 };
        await using var hub = new McpHub();
        await hub.ApplyAsync([config], Cancel);
        var tool = hub.State("standin")!.Tools.Single(t => t.Name == "echo");
        // The stand-in says the text back, which isn't a match.
        var outcome = await McpMemory.LookupAsync(hub, "standin", tool, McpTranslation.Guess(tool), null, plan, En, De, 70, null, Cancel);
        Assert.Equal((0, 0, 5), (outcome.Accepted.Count, outcome.MatchesRead, outcome.Unread));
        Assert.Empty(outcome.Failed);
    }
}
