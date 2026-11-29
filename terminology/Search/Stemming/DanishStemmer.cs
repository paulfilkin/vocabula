namespace Vocabula.Terminology.Search.Stemming;

/// <summary>The Snowball Danish stemming algorithm (snowballstem.org, 3.2.0).</summary>
internal sealed class DanishStemmer : Stemmer
{
    private const string Vowels = "aeiouyæåø";
    private const string SEnding = "abcdfghjklmnoprtvyzå'";
    private const string UndoubleConsonants = "bdfgklmnprst";

    private static readonly string[] MainSuffixes =
    [
        "hed", "ethed", "ered", "e", "erede", "ende", "erende", "ene", "erne", "ere",
        "en", "heden", "eren", "er", "heder", "erer", "heds", "es", "endes",
        "erendes", "enes", "ernes", "eres", "ens", "hedens", "erens", "ers", "ets",
        "erets", "et", "eret",
        "s",
    ];

    private static readonly string[] ConsonantPairs = ["gd", "dt", "gt", "kt"];

    private static readonly string[] OtherSuffixes = ["ig", "lig", "elig", "els", "løst"];

    public override string Stem(string word)
    {
        // Words of fewer than 3 letters are left as they are.
        if (word.Length < 3) return word;
        var p1 = MarkRegion(word);
        var w = MainSuffix(word, p1);
        w = ConsonantPair(w, p1);
        w = OtherSuffix(w, p1);
        w = Undouble(w, p1);
        return w.EndsWith('\'') ? w[..^1] : w;
    }

    // R1 starts after an apostrophe (acronyms such as "pc'en"), otherwise after the first non-vowel that follows
    // a vowel; at least 3 letters in either way.
    private static int MarkRegion(string w)
    {
        int p1;
        var apostrophe = w.IndexOf('\'');
        if (apostrophe >= 0)
        {
            p1 = apostrophe + 1;
        }
        else
        {
            p1 = w.Length;
            var i = 0;
            while (i < w.Length && !IsVowel(w[i])) i++;
            if (i < w.Length)
            {
                i++;
                while (i < w.Length && IsVowel(w[i])) i++;
                if (i < w.Length) p1 = i + 1;
            }
        }
        return Math.Max(p1, 3);
    }

    private static string MainSuffix(string w, int p1)
    {
        var suffix = Longest(w, p1, MainSuffixes);
        if (suffix is null) return w;
        var start = w.Length - suffix.Length;
        if (suffix == "s" && !(start > 0 && SEnding.Contains(w[start - 1]))) return w;
        return w[..start];
    }

    // Drops the last letter of a final gd, dt, gt or kt in R1.
    private static string ConsonantPair(string w, int p1) =>
        w.Length >= p1 && Longest(w, p1, ConsonantPairs) is not null ? w[..^1] : w;

    private static string OtherSuffix(string w, int p1)
    {
        // "igst" loses its "st" wherever it is.
        if (w.EndsWith("igst", StringComparison.Ordinal)) w = w[..^2];
        var suffix = Longest(w, p1, OtherSuffixes);
        if (suffix is null) return w;
        var start = w.Length - suffix.Length;
        if (suffix == "løst") return w[..start] + "løs";
        return ConsonantPair(w[..start], p1);
    }

    // A doubled consonant at the end loses one letter when the last one is in R1.
    private static string Undouble(string w, int p1)
    {
        var last = w.Length - 1;
        if (last < 1 || last < p1) return w;
        var c = w[last];
        return UndoubleConsonants.Contains(c) && w[last - 1] == c ? w[..last] : w;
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
