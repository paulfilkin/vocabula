namespace Vocabula.Terminology.Search.Stemming;

/// <summary>The Snowball Swedish stemming algorithm (snowballstem.org, 3.2.0).</summary>
internal sealed class SwedishStemmer : Stemmer
{
    private const string Vowels = "aeiouyäåö";
    private const string SEnding = "bcdfghjklmnoprtvy";
    private const string OstEnding = "iklnprtuv";

    private static readonly string[] MainSuffixes =
    [
        "a", "arna", "erna", "heterna", "orna", "ad", "e", "ade", "ande", "arne",
        "are", "aste", "en", "anden", "aren", "heten", "ern", "ar", "er", "heter",
        "or", "as", "arnas", "ernas", "ornas", "es", "ades", "andes", "ens", "arens",
        "hetens", "erns", "at", "andet", "het", "ast",
        "s", "et",
    ];

    private static readonly string[] ConsonantPairs = ["dd", "gd", "nn", "dt", "gt", "kt", "tt"];

    private static readonly string[] OtherSuffixes = ["lig", "ig", "els", "öst", "fullt"];

    // Endings before "et" that keep it: frihet, societet, alfabet, komet and the like.
    private static readonly string[] EtExceptions =
    [
        "h", "iet", "uit", "fab", "cit", "dit", "alit", "ilit", "mit", "nit", "pit", "rit", "sit", "tit",
        "ivit", "kvit", "xit", "kom", "rak", "pak", "stak",
    ];

    public override string Stem(string word)
    {
        var p1 = MarkRegion(word);
        var w = MainSuffix(word, p1);
        w = ConsonantPair(w, p1);
        return OtherSuffix(w, p1);
    }

    // R1 starts after the first non-vowel that follows a vowel, but at least 3 letters in.
    private static int MarkRegion(string w)
    {
        if (w.Length < 3) return w.Length;
        var i = 0;
        while (i < w.Length && !IsVowel(w[i])) i++;
        if (i == w.Length) return w.Length;
        i++;
        while (i < w.Length && IsVowel(w[i])) i++;
        if (i == w.Length) return w.Length;
        return Math.Max(i + 1, 3);
    }

    private static string MainSuffix(string w, int p1)
    {
        var suffix = Longest(w, w.Length, p1, MainSuffixes);
        if (suffix is null) return w;
        var start = w.Length - suffix.Length;
        switch (suffix)
        {
            case "s":
                // "ets" goes whole when "et" may go, otherwise "s" after a valid s-ending.
                if (EndsWithAt(w, start, "et") && EtCondition(w, start - 2)) return w[..(start - 2)];
                return start > 0 && SEnding.Contains(w[start - 1]) ? w[..start] : w;
            case "et":
                return EtCondition(w, start) ? w[..start] : w;
            default:
                return w[..start];
        }
    }

    // Before position c: a non-vowel after a vowel that is not the first letter, and none of the exceptions.
    private static bool EtCondition(string w, int c)
    {
        if (c < 3 || IsVowel(w[c - 1]) || !IsVowel(w[c - 2])) return false;
        foreach (var e in EtExceptions)
            if (EndsWithAt(w, c, e)) return false;
        return true;
    }

    private static string ConsonantPair(string w, int p1)
    {
        if (w.Length < p1) return w;
        return Longest(w, w.Length, p1, ConsonantPairs) is null ? w : w[..^1];
    }

    private static string OtherSuffix(string w, int p1)
    {
        var suffix = Longest(w, w.Length, p1, OtherSuffixes);
        if (suffix is null) return w;
        var start = w.Length - suffix.Length;
        return suffix switch
        {
            "öst" => start > 0 && OstEnding.Contains(w[start - 1]) ? w[..start] + "ös" : w,
            "fullt" => w[..start] + "full",
            _ => w[..start],
        };
    }

    private static bool IsVowel(char c) => Vowels.Contains(c);

    /// <summary>Whether the text before position <paramref name="end"/> ends with <paramref name="s"/>.</summary>
    private static bool EndsWithAt(string w, int end, string s) =>
        end >= s.Length && string.CompareOrdinal(w, end - s.Length, s, 0, s.Length) == 0;

    /// <summary>The longest of the suffixes ending at <paramref name="end"/> and starting at or after
    /// <paramref name="limit"/>, or null.</summary>
    private static string? Longest(string w, int end, int limit, string[] suffixes)
    {
        string? best = null;
        foreach (var s in suffixes)
            if (end - s.Length >= limit && EndsWithAt(w, end, s) && (best is null || s.Length > best.Length))
                best = s;
        return best;
    }
}
