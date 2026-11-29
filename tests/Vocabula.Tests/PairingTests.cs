using System.Globalization;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Search;

namespace Vocabula.Tests;

/// <summary>
/// Statistical pairing (#16): which segments count, Dice and logDice, the preferred translation and variants, and
/// known terms translated differently from the termbase.
/// </summary>
public sealed class PairingTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static SourceSegment S(string source, string? target, SegmentStatus status, bool locked = false) =>
        new("a.docx", "1", source, target, status, locked);

    private static readonly List<SourceSegment> Segments =
    [
        S("Insert the ink cartridge.", "Setzen Sie die Tintenpatrone ein.", SegmentStatus.Translated),
        S("Remove the ink cartridge.", "Entfernen Sie die Tintenpatrone.", SegmentStatus.TranslationApproved),
        S("The ink cartridge is empty.", "Die Tintenpatrone ist leer.", SegmentStatus.SignedOff),
        S("Replace the ink cartridge.", "Ersetzen Sie die Patrone.", SegmentStatus.Translated),
        S("Swap the ink cartridge now.", "Tauschen Sie die Patrone jetzt aus.", SegmentStatus.Draft, locked: true),
        S("Check the ink cartridge.", "Prüfen Sie die Tintenpatrone.", SegmentStatus.Draft),
        S("Close the paper tray.", "Schließen Sie das Papierfach.", SegmentStatus.Translated),
        S("Open the paper tray.", "Öffnen Sie das Papierfach.", SegmentStatus.Translated),
        S("The paper tray is empty.", "Das Papierfach ist leer.", SegmentStatus.Translated),
    ];

    private static List<CandidatePairing> Pair(PairingOptions? options = null)
    {
        var candidates = CandidateExtractor.Extract(Segments, English, cancel: Cancel);
        return TermPairing.Pair(Segments, candidates, German, options, Cancel);
    }

    [Fact]
    public void Segments_count_by_status_and_lock()
    {
        Assert.True(TermPairing.Counts(Segments[0], PairingSegments.TranslatedOrLocked));
        Assert.False(TermPairing.Counts(Segments[0], PairingSegments.ApprovedOnly));
        Assert.True(TermPairing.Counts(Segments[1], PairingSegments.ApprovedOnly));
        Assert.True(TermPairing.Counts(Segments[4], PairingSegments.TranslatedOrLocked));
        Assert.False(TermPairing.Counts(Segments[4], PairingSegments.ApprovedOnly));
        Assert.False(TermPairing.Counts(Segments[5], PairingSegments.TranslatedOrLocked));
        Assert.True(TermPairing.Counts(S("a", "b", SegmentStatus.NoStatus), PairingSegments.ApprovedOnly));
        Assert.False(TermPairing.Counts(S("a", null, SegmentStatus.NoStatus), PairingSegments.TranslatedOrLocked));
    }

    [Fact]
    public void The_most_frequent_translation_is_preferred_and_others_are_variants()
    {
        var cartridge = Assert.Single(Pair(), p => p.Candidate.Text == "ink cartridge");
        // The draft segment doesn't count; the locked one does.
        Assert.Equal([0, 1, 2, 3, 4], cartridge.PairedSegments);

        var first = cartridge.Suggestions[0];
        Assert.Equal("Tintenpatrone", first.Text);
        Assert.Equal(3, first.Cooccurrences);
        Assert.Equal(3, first.TargetSegments);
        Assert.Equal(2.0 * 3 / (5 + 3), first.Dice!.Value, 6);
        Assert.Equal(14 + Math.Log2(0.75), first.LogDice!.Value, 6);

        Assert.Same(first, cartridge.Preferred);
        Assert.Equal([0, 1, 2], first.Segments);
        var variant = Assert.Single(cartridge.Variants);
        Assert.Equal("Patrone", variant.Text);
        Assert.Equal([3, 4], variant.Segments);
        Assert.True(cartridge.DifferentTranslations);
        Assert.Empty(cartridge.Unmatched);

        var tray = Assert.Single(Pair(), p => p.Candidate.Text == "paper tray");
        Assert.Equal("Papierfach", tray.Preferred?.Text);
        Assert.Equal(14, tray.Preferred!.LogDice!.Value, 6);
        Assert.False(tray.DifferentTranslations);
    }

    [Fact]
    public void A_longer_suggestion_holding_a_better_scored_one_takes_its_segments()
    {
        // "OS" scores best, as it is in every segment; "Mac OS" is in three of them.  English has stop words, so
        // those three are Mac OS's.
        List<SourceSegment> segments =
        [
            S("Mac OS starten.", "Start Mac OS.", SegmentStatus.Translated),
            S("Mac OS beenden.", "Quit Mac OS.", SegmentStatus.Translated),
            S("Mac OS installieren.", "Install Mac OS.", SegmentStatus.Translated),
            S("Mac OS aktualisieren.", "Update the OS.", SegmentStatus.Translated),
            S("Mac OS sichern.", "Back up the OS.", SegmentStatus.Translated),
        ];
        var candidates = CandidateExtractor.Extract(segments, German, cancel: Cancel);
        var mac = Assert.Single(TermPairing.Pair(segments, candidates, English, cancel: Cancel), p => p.Candidate.Text == "Mac OS");
        Assert.Equal(["OS", "Mac OS"], mac.Suggestions.Take(2).Select(s => s.Text));
        Assert.Equal("Mac OS", mac.Preferred?.Text);
        Assert.Equal([0, 1, 2], mac.Preferred!.Segments);
        Assert.Equal("OS", Assert.Single(mac.Variants).Text);
    }

    [Fact]
    public void Approved_only_and_shared_segments_limit_the_suggestions()
    {
        var approved = Assert.Single(Pair(new PairingOptions { Segments = PairingSegments.ApprovedOnly }), p => p.Candidate.Text == "ink cartridge");
        Assert.Equal([1, 2], approved.PairedSegments);
        Assert.Equal("Tintenpatrone", approved.Preferred?.Text);
        Assert.Equal(1, approved.Preferred!.Dice!.Value, 6);
        Assert.Empty(approved.Variants);

        var strict = Assert.Single(Pair(new PairingOptions { MinCooccurrences = 4 }), p => p.Candidate.Text == "paper tray");
        Assert.Empty(strict.Suggestions);
        Assert.Null(strict.Preferred);
        Assert.Equal(3, strict.Unmatched.Count);
    }

    [Fact]
    public void Known_terms_translated_differently_from_the_termbase_are_flagged()
    {
        var candidates = CandidateExtractor.Extract(Segments, English, cancel: Cancel);
        var source = new TermList([new ListedTerm("ink cartridge", 1, 1), new ListedTerm("paper tray", 2, 2), new ListedTerm("empty", 3, 3)], English);
        CandidateExtractor.MarkKnown(candidates, source.SearchIndex(false));
        var pairings = TermPairing.Pair(Segments, candidates, German, cancel: Cancel);
        var target = new TermList([new ListedTerm("Druckerpatrone", 11, 1), new ListedTerm("Papierfächer", 12, 2)], German);
        TermPairing.CompareWithTermbase(pairings, target);

        var cartridge = Assert.Single(pairings, p => p.Candidate.Text == "ink cartridge");
        Assert.True(cartridge.DifferentFromTermbase);
        Assert.Equal("Druckerpatrone", Assert.Single(cartridge.KnownTargets).Text);

        // Papierfächer is another form of Papierfach.
        var tray = Assert.Single(pairings, p => p.Candidate.Text == "paper tray");
        Assert.False(tray.DifferentFromTermbase);

        // Known, but with no German term: nothing to compare.
        var empty = pairings.Where(p => p.Candidate.Text == "empty").ToList();
        Assert.All(empty, p => Assert.False(p.DifferentFromTermbase));
        Assert.All(pairings.Where(p => p.Candidate.Known is null), p => Assert.Empty(p.KnownTargets));
    }
}
