namespace Vocabula.Terminology.Search.Stemming;

/// <summary>The Snowball Norwegian stemming algorithm (snowballstem.org, 3.2.0), for Bokmål and Nynorsk.</summary>
internal sealed class NorwegianStemmer : Stemmer
{
    private const string Vowels = "aeêioòóôuyæåø";
    private const string SEnding = "bcdfghjlmnoptvyz";

    private static readonly string[] MainSuffixes =
    [
        "a", "e", "ede", "ande", "ende", "ane", "ene", "hetene", "en", "heten", "ar",
        "er", "heter", "as", "es", "edes", "endes", "enes", "hetenes", "ens",
        "hetens", "ets", "et", "het", "ast",
        "ers", "s", "erte", "ert",
    ];

    // What comes before "ers": these keep it, the rest (including giv, hav and skap) lose it.
    private static readonly string[] ErsKeep = ["amm", "ast", "ind", "kap", "kk", "lt", "nk", "omm", "pp", "v", "øst"];
    private static readonly string[] ErsDelete = ["giv", "hav", "skap", ""];

    private static readonly string[] ConsonantPairs = ["dt", "vt"];

    private static readonly string[] OtherSuffixes =
        ["leg", "eleg", "ig", "eig", "lig", "elig", "els", "lov", "elov", "slov", "hetslov"];

    public override string Stem(string word)
    {
        // Words of fewer than 3 letters are left as they are.
        if (word.Length < 3) return word;
        var p1 = MarkRegion(word);
        var w = MainSuffix(word, p1);
        w = ConsonantPair(w, p1);
        w = OtherSuffix(w, p1);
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
        var suffix = Longest(w, w.Length, p1, MainSuffixes);
        if (suffix is null) return w;
        var start = w.Length - suffix.Length;
        switch (suffix)
        {
            case "ers":
            {
                // The longest of both lists decides; the empty string makes deletion the default.
                var keep = Longest(w, start, 0, ErsKeep);
                var delete = Longest(w, start, 0, ErsDelete)!;
                return keep is not null && keep.Length > delete.Length ? w : w[..start];
            }
            case "s":
            {
                if (start == 0) return w;
                var before = w[start - 1];
                var ok = SEnding.Contains(before)
                    || (before == 'r' && !(start > 1 && w[start - 2] == 'e'))
                    || (before == 'k' && start > 1 && !IsVowel(w[start - 2]));
                return ok ? w[..start] : w;
            }
            case "erte":
            case "ert":
                return w[..start] + "er";
            default:
                return w[..start];
        }
    }

    // Drops the last letter of a final dt or vt in R1.
    private static string ConsonantPair(string w, int p1) =>
        Longest(w, w.Length, p1, ConsonantPairs) is not null ? w[..^1] : w;

    private static string OtherSuffix(string w, int p1)
    {
        var suffix = Longest(w, w.Length, p1, OtherSuffixes);
        return suffix is null ? w : w[..^suffix.Length];
    }

    private static bool IsVowel(char c) => Vowels.Contains(c);

    /// <summary>The longest of the suffixes ending at <paramref name="end"/> and starting at or after
    /// <paramref name="limit"/>, or null.</summary>
    private static string? Longest(string w, int end, int limit, string[] suffixes)
    {
        string? best = null;
        foreach (var s in suffixes)
            if (end - s.Length >= limit && w.AsSpan(0, end).EndsWith(s, StringComparison.Ordinal)
                && (best is null || s.Length > best.Length))
                best = s;
        return best;
    }
}
