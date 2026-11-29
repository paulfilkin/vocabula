namespace Vocabula.Terminology.Search;

/// <summary>
/// Vocabula's fuzzy score for two terms, 0 to 100.  Both are compared ignoring case.  The score combines edit distance
/// (Damerau-Levenshtein: a letter added, removed, changed, or two swapped) with the share of letter pairs the two have
/// in common (Dice), three parts to one, so that both a typing error and a different word order score well.  Identical
/// terms (ignoring case) score 100; any other pair scores at most 99.
/// </summary>
public static class Fuzzy
{
    /// <summary>The score below which a term is not a fuzzy hit.</summary>
    public const int DefaultMinimum = 70;

    public static int Score(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var x = a.ToLowerInvariant();
        var y = b.ToLowerInvariant();
        if (x == y) return 100;
        var longer = Math.Max(x.Length, y.Length);
        // Far apart in length can't score well; skip the work.
        if (Math.Min(x.Length, y.Length) * 2 < longer) return 0;
        var edit = 1.0 - (double)Distance(x, y) / longer;
        var score = 0.75 * edit + 0.25 * Dice(x, y);
        return Math.Clamp((int)Math.Round(score * 100), 0, 99);
    }

    /// <summary>Optimal string alignment distance (Damerau-Levenshtein without repeated edits of one substring).</summary>
    public static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                var v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    v = Math.Min(v, d[i - 2, j - 2] + 1);
                d[i, j] = v;
            }
        }
        return d[a.Length, b.Length];
    }

    /// <summary>Dice coefficient over letter pairs (bigrams); 1 for two single equal letters.</summary>
    public static double Dice(string a, string b)
    {
        if (a.Length < 2 || b.Length < 2) return a == b ? 1 : 0;
        var pairs = new Dictionary<(char, char), int>();
        for (var i = 0; i < a.Length - 1; i++)
        {
            var p = (a[i], a[i + 1]);
            pairs[p] = pairs.GetValueOrDefault(p) + 1;
        }
        var common = 0;
        for (var i = 0; i < b.Length - 1; i++)
        {
            var p = (b[i], b[i + 1]);
            if (pairs.TryGetValue(p, out var n) && n > 0)
            {
                pairs[p] = n - 1;
                common++;
            }
        }
        return 2.0 * common / (a.Length - 1 + b.Length - 1);
    }
}
