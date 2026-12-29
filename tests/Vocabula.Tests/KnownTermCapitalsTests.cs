using System.Globalization;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Search;

namespace Vocabula.Tests;

/// <summary>Terms in capitals and the known terms of term extraction (TDD 9.14, #153): "aid" isn't "AIDS".</summary>
public sealed class KnownTermCapitalsTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static TermList Terms(CultureInfo culture, params string[] terms) =>
        new(terms.Select((t, i) => new ListedTerm(t, i + 1, i + 1)), culture);

    private static List<SourceSegment> Segments(params (string Source, string? Target)[] texts) =>
        texts.Select((t, i) => new SourceSegment("a.txt", (i + 1).ToString(CultureInfo.InvariantCulture), t.Source, t.Target, SegmentStatus.NoStatus, false)).ToList();

    private static TermCandidate Candidate(string text, string[] termbase, params string[] lines)
    {
        var candidates = CandidateExtractor.Extract(Segments(lines.Select(l => (l, (string?)null)).ToArray()), English, cancel: Cancel);
        CandidateExtractor.MarkKnown(candidates, Terms(English, termbase).SearchIndex(matchAccents: false));
        return Assert.Single(candidates, c => c.Text == text);
    }

    [Theory]
    // The term's capitals count.
    [InlineData("AIDS", "aid", false)]
    [InlineData("AIDS", "AIDS", true)]
    [InlineData("IT", "it", false)]
    [InlineData("PDF", "pdf", false)]
    [InlineData("LED", "LED", true)]
    [InlineData("LED", "LEDs", true)]
    [InlineData("LED", "LEDS", false)]
    [InlineData("LEDs", "LED", true)]
    [InlineData("C", "c", false)]
    [InlineData("IT department", "IT departments", true)]
    [InlineData("IT department", "it departments", false)]
    [InlineData("IT-system", "it system", false)]
    [InlineData("IT-system", "IT system", true)]
    // The text's capitals count where only the stem is the same.
    [InlineData("aid", "AIDS", false)]
    [InlineData("tray", "TRAYS", false)]
    [InlineData("first aid", "first AIDS", false)]
    // The same letters: a heading in capitals.
    [InlineData("warning", "WARNING", true)]
    [InlineData("pin", "PIN", true)]
    [InlineData("paper tray", "PAPER TRAY", true)]
    [InlineData("paper tray", "PAPER TRAYS", true)]
    // Capitals that are only a way of writing.
    [InlineData("PAPER TRAY", "paper tray", true)]
    [InlineData("PAPER TRAY", "paper trays", true)]
    [InlineData("COVID-19", "Covid-19", true)]
    [InlineData("SO2", "so2", true)]
    [InlineData("MistJet", "mistjets", true)]
    [InlineData("Ink Cartridges", "ink cartridge", true)]
    [InlineData("ＬＥＤ", "LEDs", true)]
    [InlineData("ＬＥＤ", "led", false)]
    public void Capitals_count_for_the_same_term(string termbase, string text, bool known) =>
        Assert.Equal(known ? termbase : null, Terms(English, termbase).SearchIndex(matchAccents: false).FindSame(text)?.Text);

    [Theory]
    [InlineData("Strasse", "STRASSE", true)]
    [InlineData("Straße", "STRASSE", true)]
    [InlineData("ÖBB", "öbb", false)]
    [InlineData("ÖBB", "ÖBB", true)]
    [InlineData("LKW", "Lkw", false)]
    public void Capitals_count_in_German(string termbase, string text, bool known) =>
        Assert.Equal(known ? termbase : null, Terms(German, termbase).SearchIndex(matchAccents: false).FindSame(text)?.Text);

    [Theory]
    [InlineData("aid", "aid")]
    [InlineData("aids", "aid")]
    [InlineData("AIDS", "AIDS")]
    [InlineData("led", "led")]
    [InlineData("LED", "LED")]
    [InlineData("LEDs", "LED")]
    public void With_both_in_the_termbase_each_finds_its_own(string text, string expected)
    {
        Assert.Equal(expected, Terms(English, "aid", "AIDS", "led", "LED").SearchIndex(false).FindSame(text)?.Text);
        Assert.Equal(expected, Terms(English, "LED", "led", "AIDS", "aid").SearchIndex(false).FindSame(text)?.Text);
    }

    [Fact]
    public void A_word_is_new_when_the_termbase_has_only_the_term_in_capitals() =>
        Assert.Null(Candidate("aid", ["AIDS"], "The hearing aid is in the box.", "Clean the hearing aid every day.",
            "First aid is in the red box.", "Send the aid to the port.", "The aid arrives in March.").Known);

    [Fact]
    public void An_abbreviation_is_new_when_the_termbase_has_only_the_word() =>
        Assert.Null(Candidate("AIDS", ["aid"], "AIDS is treated here.", "He has AIDS now.").Known);

    [Fact]
    public void The_most_frequent_form_decides_for_a_candidate_with_both()
    {
        string[] mostlyWord = ["The aid is here.", "Send the aid now.", "AIDS is treated.", "The aid arrives."];
        Assert.Null(Candidate("aid", ["AIDS"], mostlyWord).Known);
        Assert.Equal("aid", Candidate("aid", ["aid"], mostlyWord).Known?.Text);

        string[] mostlyCapitals = ["AIDS is treated.", "He has AIDS now.", "The aid arrives."];
        Assert.Null(Candidate("AIDS", ["aid"], mostlyCapitals).Known);
        Assert.Equal("AIDS", Candidate("AIDS", ["AIDS"], mostlyCapitals).Known?.Text);
    }

    [Fact]
    public void Other_forms_with_the_same_capitals_are_still_looked_up() =>
        Assert.Equal("inkjet", Candidate("ink jets", ["inkjet"], "Clean the ink jets.", "The ink jets are blocked.", "Each ink jet is small.").Known?.Text);

    [Fact]
    public void A_heading_in_capitals_is_the_term_in_small_letters() =>
        Assert.Equal("warning", Candidate("WARNING", ["warning"], "WARNING", "WARNING", "Read this first.").Known?.Text);

    [Theory]
    [InlineData("AIDS", true)]
    [InlineData("aid", false)]
    public void A_translation_is_compared_with_its_capitals(string inTermbase, bool different)
    {
        var segments = Segments(("Die Hilfe kommt.", "The aid arrives."), ("Die Hilfe ist da.", "The aid is here."), ("Schicken Sie Hilfe.", "Send aid."));
        var candidates = CandidateExtractor.Extract(segments, German, cancel: Cancel);
        CandidateExtractor.MarkKnown(candidates, Terms(German, "Hilfe").SearchIndex(matchAccents: false));
        var pairings = TermPairing.Pair(segments, candidates, English, cancel: Cancel);
        TermPairing.CompareWithTermbase(pairings, Terms(English, inTermbase));

        var pairing = Assert.Single(pairings, p => p.Candidate.Text == "Hilfe");
        Assert.Equal("aid", pairing.Preferred?.Text);
        Assert.Equal(different, pairing.DifferentFromTermbase);
    }
}
