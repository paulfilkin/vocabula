namespace Vocabula.Terminology.Search.Stemming;

/// <summary>The Snowball Russian stemming algorithm (snowballstem.org, 3.2.0).</summary>
internal sealed class RussianStemmer : Stemmer
{
    private const string Vowels = "аеиоуыэюя";

    // In each list the suffixes of the first group go only after а or я, those of the second group anywhere.
    private static readonly string[] PerfectiveGerund1 = ["в", "вши", "вшись"];
    private static readonly string[] PerfectiveGerund2 = ["ив", "ивши", "ившись", "ыв", "ывши", "ывшись"];

    private static readonly string[] Adjective =
    [
        "ее", "ие", "ые", "ое", "ими", "ыми", "ей", "ий", "ый", "ой", "ем", "им", "ым", "ом", "его", "ого", "ему",
        "ому", "их", "ых", "ую", "юю", "ая", "яя", "ою", "ею",
    ];

    private static readonly string[] Participle1 = ["ем", "нн", "вш", "ющ", "щ"];
    private static readonly string[] Participle2 = ["ивш", "ывш", "ующ"];

    private static readonly string[] Reflexive = ["ся", "сь"];

    private static readonly string[] Verb1 =
        ["ла", "на", "ете", "йте", "ли", "й", "л", "ем", "н", "ло", "но", "ет", "ют", "ны", "ть", "ешь", "нно"];
    private static readonly string[] Verb2 =
    [
        "ила", "ыла", "ена", "ейте", "уйте", "ите", "или", "ыли", "ей", "уй", "ил", "ыл", "им", "ым", "ен", "ило",
        "ыло", "ено", "ят", "ует", "уют", "ит", "ыт", "ены", "ить", "ыть", "ишь", "ую", "ю",
    ];

    private static readonly string[] Noun =
    [
        "а", "ев", "ов", "ие", "ье", "е", "иями", "ями", "ами", "еи", "ии", "и", "ией", "ей", "ой", "ий", "й",
        "иям", "ям", "ием", "ем", "ам", "ом", "о", "у", "ах", "иях", "ях", "ы", "ь", "ию", "ью", "ю", "ия", "ья", "я",
    ];

    private static readonly string[] Derivational = ["ост", "ость"];

    private static readonly string[] TidyUp = ["ейш", "ейше", "н", "ь"];

    public override string Stem(string word)
    {
        // ё is treated as е.
        var w = word.Replace('ё', 'е');
        var (pV, p2) = MarkRegions(w);

        // Every step works within RV, the part after pV.
        if (!PerfectiveGerund(ref w, pV))
        {
            Remove(ref w, pV, Reflexive);
            _ = Adjectival(ref w, pV) || RemoveGrouped(ref w, pV, Verb1, Verb2) || Remove(ref w, pV, Noun);
        }
        if (w.Length - 1 >= pV && w.EndsWith('и')) w = w[..^1];

        var derivational = Longest(w, pV, Derivational);
        if (derivational is not null && w.Length - derivational.Length >= p2) w = w[..^derivational.Length];

        TidyUpEnding(ref w, pV);
        return w;
    }

    // RV starts after the first vowel; R2 is R1 of R1, R1 starting after the first non-vowel that follows a vowel.
    private static (int PV, int P2) MarkRegions(string w)
    {
        int pV = w.Length, p2 = w.Length;
        var i = 0;
        while (i < w.Length && !IsVowel(w[i])) i++;
        if (i == w.Length) return (pV, p2);
        pV = ++i;
        // Past a non-vowel, a vowel and a non-vowel.
        i = GoPast(w, i, vowel: false);
        if (i > 0) i = GoPast(w, i, vowel: true);
        if (i > 0) i = GoPast(w, i, vowel: false);
        if (i > 0) p2 = i;
        return (pV, p2);
    }

    /// <summary>The position after the next vowel (or non-vowel) from <paramref name="i"/>, or -1 if none.</summary>
    private static int GoPast(string w, int i, bool vowel)
    {
        while (i < w.Length && IsVowel(w[i]) != vowel) i++;
        return i < w.Length ? i + 1 : -1;
    }

    private static bool PerfectiveGerund(ref string w, int pV) => RemoveGrouped(ref w, pV, PerfectiveGerund1, PerfectiveGerund2);

    private static bool Adjectival(ref string w, int pV)
    {
        if (!Remove(ref w, pV, Adjective)) return false;
        RemoveGrouped(ref w, pV, Participle1, Participle2);
        return true;
    }

    private static void TidyUpEnding(ref string w, int pV)
    {
        var suffix = Longest(w, pV, TidyUp);
        switch (suffix)
        {
            case "ейш":
            case "ейше":
                // The superlative goes, then a double н loses one letter.
                w = w[..^suffix.Length];
                if (w.Length - 2 >= pV && w.EndsWith("нн", StringComparison.Ordinal)) w = w[..^1];
                break;
            case "н":
                if (w.Length - 2 >= pV && w[^2] == 'н') w = w[..^1];
                break;
            case "ь":
                w = w[..^1];
                break;
        }
    }

    /// <summary>Removes the longest suffix of either group in RV, those of the first group only after а or я in
    /// RV.  False when the longest is a first-group suffix without one.</summary>
    private static bool RemoveGrouped(ref string w, int pV, string[] group1, string[] group2)
    {
        var first = Longest(w, pV, group1);
        var second = Longest(w, pV, group2);
        if (first is null && second is null) return false;
        if (second is null || (first is not null && first.Length > second.Length))
        {
            var start = w.Length - first!.Length;
            if (start - 1 < pV || (w[start - 1] != 'а' && w[start - 1] != 'я')) return false;
            w = w[..start];
            return true;
        }
        w = w[..^second.Length];
        return true;
    }

    private static bool Remove(ref string w, int pV, string[] suffixes)
    {
        var suffix = Longest(w, pV, suffixes);
        if (suffix is null) return false;
        w = w[..^suffix.Length];
        return true;
    }

    private static bool IsVowel(char c) => Vowels.Contains(c);

    /// <summary>The longest of the suffixes of the word that start at or after <paramref name="limit"/>, or
    /// null.</summary>
    private static string? Longest(string w, int limit, string[] suffixes)
    {
        string? best = null;
        foreach (var s in suffixes)
            if (w.Length - s.Length >= limit && w.EndsWith(s, StringComparison.Ordinal)
                && (best is null || s.Length > best.Length))
                best = s;
        return best;
    }
}
