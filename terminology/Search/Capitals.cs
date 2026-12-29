using System.Globalization;
using System.Text;

namespace Vocabula.Terminology.Search;

/// <summary>How the capitals of a term and of a text with the same letters or stems go together.</summary>
internal enum CapitalsMatch
{
    /// <summary>One is in capitals and the other isn't, so they are different terms.</summary>
    Different,
    /// <summary>The term has no capitals that count.</summary>
    Plain,
    /// <summary>The term has capitals that count, and the text has them too.</summary>
    InCapitals,
}

/// <summary>
/// Tells a term in capitals (IT, AIDS) from the word that folds or stems the same (it, aid).  Translation check looks for
/// a term in a text with it (#147), and term extraction for a candidate in the termbase (#153).
/// </summary>
internal static class Capitals
{
    /// <summary>
    /// Which words of a term have to be in the same capitals elsewhere: those of two or more letters, all
    /// capitals, and a term that is one capital letter.  None in a term of several words without a small letter
    /// (PAPER TRAY), where the capitals are only a way of writing.
    /// </summary>
    public static bool[] Counted(string term, FoldedText folded, List<TextSpan> words)
    {
        var whole = new TextSpan(0, folded.Text.Length);
        if (words.Count > 1 && Letters(term, folded, whole).All(r => Rune.IsUpper(r) || Rune.IsDigit(r))) return new bool[words.Count];
        return words.Select(w => Letters(term, folded, w) is var letters && letters.All(Rune.IsUpper) && (letters.Count > 1 || w == whole)).ToArray();
    }

    /// <summary>Whether a word of a text is a word in capitals, with nothing or only small letters after it (LEDs for LED).</summary>
    public static bool Fit(FoldedText foldedTerm, TextSpan termWord, string text, FoldedText folded, TextSpan word)
    {
        var (start, length) = termWord;
        return word.Length >= length && foldedTerm.Text.AsSpan(start, length).SequenceEqual(folded.Text.AsSpan(word.Start, length))
            && Letters(text, folded, new TextSpan(word.Start, length)).All(Rune.IsUpper)
            && Letters(text, folded, new TextSpan(word.Start + length, word.Length - length)).All(Rune.IsLower);
    }

    /// <summary>
    /// Compares a term with a text that is the same once folded (<see cref="TermKey"/>, compact).  Only the term's
    /// capitals count: the letters are the same, so the text's can be those of a heading.
    /// </summary>
    public static CapitalsMatch CompareFolded(string term, string text, CultureInfo culture, bool matchAccents)
    {
        var foldedTerm = TermKey.Fold(term, culture, matchAccents, compact: false);
        var words = TermKey.Words(foldedTerm.Text);
        var counted = Counted(term, foldedTerm, words);
        if (!counted.Contains(true)) return CapitalsMatch.Plain;
        // The text can have its spaces and hyphens elsewhere, so the term's words are found by their place without them.
        var folded = TermKey.Fold(text, culture, matchAccents, compact: true);
        for (var k = 0; k < words.Count; k++)
        {
            if (!counted[k]) continue;
            var at = foldedTerm.Text.Take(words[k].Start).Count(c => c is not (' ' or '-'));
            if (!Letters(text, folded, new TextSpan(at, words[k].Length)).All(Rune.IsUpper)) return CapitalsMatch.Different;
        }
        return CapitalsMatch.InCapitals;
    }

    /// <summary>
    /// Compares a term with a text whose words have the same stems.  The text's capitals count too: a word in capitals
    /// (AIDS) isn't the term's word (aid) when only the stem is the same.
    /// </summary>
    public static CapitalsMatch CompareStemmed(string term, string text, CultureInfo culture, bool matchAccents)
    {
        var foldedTerm = TermKey.Fold(term, culture, matchAccents, compact: false);
        var folded = TermKey.Fold(text, culture, matchAccents, compact: false);
        var termWords = TermKey.Words(foldedTerm.Text);
        var words = TermKey.Words(folded.Text);
        if (termWords.Count != words.Count) return CapitalsMatch.Plain;
        var inTerm = Counted(term, foldedTerm, termWords);
        var inText = Counted(text, folded, words);
        for (var k = 0; k < words.Count; k++)
        {
            if (inTerm[k] && !Fit(foldedTerm, termWords[k], text, folded, words[k])) return CapitalsMatch.Different;
            if (!inText[k]) continue;
            var same = foldedTerm.Text.AsSpan(termWords[k].Start, termWords[k].Length).SequenceEqual(folded.Text.AsSpan(words[k].Start, words[k].Length));
            if (!same && !Fit(folded, words[k], term, foldedTerm, termWords[k])) return CapitalsMatch.Different;
        }
        return inTerm.Contains(true) ? CapitalsMatch.InCapitals : CapitalsMatch.Plain;
    }

    /// <summary>The letters and digits of a part of a folded text as the original has them, full-width ones as ordinary ones.</summary>
    private static List<Rune> Letters(string original, FoldedText folded, TextSpan part)
    {
        var span = folded.Original(part.Start, part.Length);
        return original.Substring(span.Start, span.Length).Normalize(NormalizationForm.FormKC).EnumerateRunes().Where(Rune.IsLetterOrDigit).ToList();
    }
}
