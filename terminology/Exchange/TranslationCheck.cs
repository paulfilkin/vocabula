using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;

namespace Vocabula.Terminology.Exchange;

/// <summary>
/// One line of a translation check's test text (#63): the entry, its source term and the sentence sent (the term's
/// context sentence, or the term on its own), and the target terms expected (preferred), allowed (admitted) and not
/// allowed (deprecated or forbidden) in one target language.
/// </summary>
public sealed record TranslationTestItem(int Entry, string SourceTerm, string Sentence, bool FromContext,
    IReadOnlyList<string> Preferred, IReadOnlyList<string> Admitted, IReadOnlyList<string> Forbidden);

/// <summary>What a translation did with an item's terms.</summary>
public enum TranslationOutcome
{
    /// <summary>A preferred term is in the translation as it is.</summary>
    Used,
    /// <summary>A preferred term is in the translation in another form (by the language's stemmer).</summary>
    UsedInflected,
    /// <summary>An admitted term is in the translation, and no preferred one.</summary>
    AdmittedUsed,
    /// <summary>None of the item's target terms is in the translation.</summary>
    NotUsed,
}

/// <summary>
/// An item's result: the outcome, the term found (null for none), the forbidden terms found, the translated line (the
/// whole translation when the lines couldn't be told apart) and whether its line was found by its number.
/// </summary>
public sealed record TranslationResult(TranslationTestItem Item, TranslationOutcome Outcome, string? Found, IReadOnlyList<string> ForbiddenFound,
    string Line, bool LineFound);

/// <summary>
/// Checks that a translation service applies a termbase's terms (#63): <see cref="Build"/> makes a short test text from
/// entries with a preferred target term, <see cref="Text"/> numbers its lines, and <see cref="Evaluate"/> reads the
/// translation back, line by line where the numbers survive, otherwise in the whole text, allowing inflected forms by
/// the target language's stemmer.  Status and context fields are found by name (<see cref="DataCategories"/>).
/// </summary>
public static class TranslationCheck
{
    /// <summary>
    /// The test items for a source and target language: up to <paramref name="count"/> entries (all when null) with a
    /// source term and a preferred target term, chosen at random by <paramref name="seed"/> (in entry order when null),
    /// from <paramref name="among"/> when given.  One item per entry, its first source term.
    /// </summary>
    public static List<TranslationTestItem> Build(TtbTermbase termbase, string source, string target, int? count, IReadOnlySet<int>? among = null,
        int? seed = null, CancellationToken cancel = default)
    {
        var definition = termbase.Definition;
        string? FieldOf(DataCategory category) => definition.Fields.FirstOrDefault(f => DataCategories.OfField(f.Name) == category)?.Name;
        var status = FieldOf(DataCategories.AdministrativeStatus);
        var context = FieldOf(DataCategories.Context);
        var items = new List<TranslationTestItem>();
        var ids = among is null ? termbase.EntryIds() : termbase.EntryIds().Where(among.Contains).ToList();
        if (seed is { } s)
        {
            var random = new Random(s);
            ids = ids.OrderBy(_ => random.Next()).ToList();
        }
        foreach (var id in ids)
        {
            cancel.ThrowIfCancellationRequested();
            if (count is { } most && items.Count >= most) break;
            if (termbase.GetEntry(id) is not { } entry) continue;
            if (Item(entry, source, target, status, context) is { } item) items.Add(item);
        }
        return items;
    }

    /// <summary>An entry's item, or null when it has no source term or no preferred target term.</summary>
    public static TranslationTestItem? Item(Entry entry, string source, string target, string? statusField, string? contextField)
    {
        var sourceTerm = entry.Language(source)?.Terms.FirstOrDefault(t => t.Text.Trim().Length > 0);
        var targetTerms = entry.Language(target)?.Terms.Where(t => t.Text.Trim().Length > 0).ToList();
        if (sourceTerm is null || targetTerms is null || targetTerms.Count == 0) return null;
        string? Meaning(TermGroup t) => statusField is null ? null
            : t.Fields.FirstOrDefault(f => f.Type == statusField)?.Value.Trim() is { Length: > 0 } v ? DataCategories.ToPicklist(DataCategories.AdministrativeStatus, v) : null;
        var preferred = targetTerms.Where(t => Meaning(t) == "preferredTerm-admn-sts").Select(t => t.Text.Trim()).ToList();
        // Without a status field, or no term marked preferred, the first target term is the one expected.
        var admitted = targetTerms.Where(t => Meaning(t) is null or "admittedTerm-admn-sts").Select(t => t.Text.Trim()).ToList();
        var forbidden = targetTerms.Where(t => Meaning(t) is "deprecatedTerm-admn-sts" or "supersededTerm-admn-sts").Select(t => t.Text.Trim()).ToList();
        if (preferred.Count == 0)
        {
            if (statusField is not null && targetTerms.Any(t => Meaning(t) is not null)) return null;
            preferred = [admitted[0]];
            admitted = admitted.Skip(1).ToList();
        }
        admitted = admitted.Except(preferred, StringComparer.Ordinal).ToList();
        var term = sourceTerm.Text.Trim();
        var contexts = contextField is null ? [] : sourceTerm.Fields.Where(f => f.Type == contextField).Select(f => OneLine(f.Value)).Where(v => v.Length > 0).ToList();
        var sentence = contexts.FirstOrDefault(c => c.Contains(term, StringComparison.CurrentCultureIgnoreCase));
        return new TranslationTestItem(entry.Id, term, sentence ?? term, sentence is not null, preferred, admitted, forbidden);
    }

    private static string OneLine(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    /// <summary>The test text: one numbered line per item ("1. …").</summary>
    public static string Text(IReadOnlyList<TranslationTestItem> items)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < items.Count; i++) sb.Append(CultureInfo.InvariantCulture, $"{i + 1}. {items[i].Sentence}\n");
        return sb.ToString().TrimEnd('\n');
    }

    private static readonly Regex Numbered = new(@"^\s*(\d+)\s*[.)．、:]\s*", RegexOptions.Multiline);

    /// <summary>
    /// Reads a translation of <see cref="Text"/> back: each item's line by its number when every number is there once,
    /// otherwise the whole translation for every item.
    /// </summary>
    public static List<TranslationResult> Evaluate(IReadOnlyList<TranslationTestItem> items, string translation, string targetLocale)
    {
        var culture = MultiTermLocales.ToCulture(targetLocale) ?? CultureInfo.InvariantCulture;
        var stemmer = Stemmers.For(culture);
        var lines = Lines(translation, items.Count);
        var results = new List<TranslationResult>();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var line = lines?[i] ?? translation.Trim();
            var (outcome, found) = Find(item, line, culture, stemmer);
            var forbidden = item.Forbidden.Where(f => Contains(line, f, culture, stemmer) is not null).ToList();
            results.Add(new TranslationResult(item, outcome, found, forbidden, line, lines is not null));
        }
        return results;
    }

    /// <summary>The lines of a numbered translation by number (index 0 for line 1), or null when they can't all be found once.</summary>
    internal static string[]? Lines(string translation, int count)
    {
        var matches = Numbered.Matches(translation);
        var lines = new string?[count];
        for (var m = 0; m < matches.Count; m++)
        {
            if (!int.TryParse(matches[m].Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < 1 || n > count) continue;
            var start = matches[m].Index + matches[m].Length;
            var end = m + 1 < matches.Count ? matches[m + 1].Index : translation.Length;
            if (lines[n - 1] is not null) return null;
            lines[n - 1] = translation[start..end].Trim();
        }
        return lines.Any(l => l is null) ? null : lines.Select(l => l!).ToArray();
    }

    private static (TranslationOutcome, string?) Find(TranslationTestItem item, string line, CultureInfo culture, Stemmer? stemmer)
    {
        foreach (var p in item.Preferred)
            if (Contains(line, p, culture, null) is not null) return (TranslationOutcome.Used, p);
        foreach (var p in item.Preferred)
            if (stemmer is not null && Contains(line, p, culture, stemmer) is not null) return (TranslationOutcome.UsedInflected, p);
        foreach (var a in item.Admitted)
            if (Contains(line, a, culture, stemmer) is not null) return (TranslationOutcome.AdmittedUsed, a);
        return (TranslationOutcome.NotUsed, null);
    }

    /// <summary>
    /// Whether a term is in a text, folded as searching does (case, widths, dashes), as whole words (anywhere in
    /// languages written without spaces); with a stemmer, word by word by their stems, except that where only the last
    /// part of a hyphenated compound inflects (<see cref="Stemmer.OnlyLastPartInflects"/>) a part joined to the next by
    /// a hyphen, in the term or in the text, has to be the same word.  A word of the term in capitals (IT, AIDS) has to
    /// be in the same capitals in the text, where only an ending in small letters can follow (<see cref="InCapitals"/>).
    /// The term as found, or null.
    /// </summary>
    public static string? Contains(string text, string term, CultureInfo culture, Stemmer? stemmer)
    {
        var folded = TermKey.Fold(text, culture, matchAccents: true, compact: false);
        var foldedTerm = TermKey.Fold(term, culture, matchAccents: true, compact: false);
        var key = foldedTerm.Text; // folding leaves no space at either end
        if (key.Length == 0) return null;
        var termWords = TermKey.Words(key);
        var inCapitals = InCapitals(term, foldedTerm, termWords);

        // Whether a word of the text has the capitals of the term's word k, where they count.
        bool CapitalsFit(int k, TextSpan word)
        {
            var (start, length) = termWords[k];
            return !inCapitals[k]
                || (word.Length >= length && key.AsSpan(start, length).SequenceEqual(folded.Text.AsSpan(word.Start, length))
                    && Letters(text, folded, new TextSpan(word.Start, length)).All(Rune.IsUpper)
                    && Letters(text, folded, new TextSpan(word.Start + length, word.Length - length)).All(Rune.IsLower));
        }

        if (stemmer is null)
        {
            var unspaced = TermKey.HasUnspacedScript(key);
            for (var at = folded.Text.IndexOf(key, StringComparison.Ordinal); at >= 0; at = folded.Text.IndexOf(key, at + 1, StringComparison.Ordinal))
            {
                var before = at == 0 || !char.IsLetterOrDigit(folded.Text[at - 1]);
                var after = at + key.Length >= folded.Text.Length || !char.IsLetterOrDigit(folded.Text[at + key.Length]);
                if ((unspaced || (before && after)) && termWords.Select((w, k) => CapitalsFit(k, new TextSpan(at + w.Start, w.Length))).All(x => x))
                {
                    var span = folded.Original(at, key.Length);
                    return text.Substring(span.Start, span.Length);
                }
            }
            return null;
        }
        var termStems = termWords.Select(w => stemmer.Stem(key.Substring(w.Start, w.Length))).ToList();
        if (termStems.Count == 0) return null;
        var words = TermKey.Words(folded.Text);
        var stems = words.Select(w => stemmer.Stem(folded.Text.Substring(w.Start, w.Length))).ToList();

        // Whether the term's word k can be the text's word n; the term's last word is always compared by its stem.
        bool Same(int k, int n)
        {
            if (termStems[k] != stems[n] || !CapitalsFit(k, words[n])) return false;
            if (!stemmer.OnlyLastPartInflects || k == termWords.Count - 1) return true;
            if (!Joined(key, termWords, k) && !Joined(folded.Text, words, n)) return true;
            return key.AsSpan(termWords[k].Start, termWords[k].Length).SequenceEqual(folded.Text.AsSpan(words[n].Start, words[n].Length));
        }

        for (var i = 0; i + termStems.Count <= stems.Count; i++)
        {
            if (!termStems.Select((_, k) => Same(k, i + k)).All(x => x)) continue;
            var first = words[i];
            var last = words[i + termStems.Count - 1];
            var span = folded.Original(first.Start, last.End - first.Start);
            return text.Substring(span.Start, span.Length);
        }
        return null;
    }

    /// <summary>
    /// Which words of a term have to be in the same capitals in a text (#147): those of two or more letters, all
    /// capitals, and a term that is one capital letter.  None in a term of several words without a small letter
    /// (PAPER TRAY), where the capitals are only a way of writing.
    /// </summary>
    private static bool[] InCapitals(string term, FoldedText folded, List<TextSpan> words)
    {
        var whole = new TextSpan(0, folded.Text.Length);
        if (words.Count > 1 && Letters(term, folded, whole).All(r => Rune.IsUpper(r) || Rune.IsDigit(r))) return new bool[words.Count];
        return words.Select(w => Letters(term, folded, w) is var letters && letters.All(Rune.IsUpper) && (letters.Count > 1 || w == whole)).ToArray();
    }

    /// <summary>The letters and digits of a part of a folded text as the original has them, full-width ones as ordinary ones.</summary>
    private static List<Rune> Letters(string original, FoldedText folded, TextSpan part)
    {
        var span = folded.Original(part.Start, part.Length);
        return original.Substring(span.Start, span.Length).Normalize(NormalizationForm.FormKC).EnumerateRunes().Where(Rune.IsLetterOrDigit).ToList();
    }

    /// <summary>Whether a word of a folded text is joined to the next by a hyphen alone.</summary>
    private static bool Joined(string folded, List<TextSpan> words, int n) =>
        n + 1 < words.Count && words[n + 1].Start == words[n].End + 1 && folded[words[n].End] == '-';
}
