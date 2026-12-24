using System.Text;

namespace Vocabula.Terminology.Search.Stemming;

/// <summary>The Snowball German stemming algorithm, 3.2.0.</summary>
internal sealed class GermanStemmer : Stemmer
{
    private static readonly string[] Step1Suffixes =
        ["em", "ern", "er", "erin", "erinnen", "e", "en", "es", "s", "ln", "lns"];

    private static readonly string[] Step2Suffixes = ["en", "er", "est", "st", "et"];

    // Endings before -et that keep it: untergeordnet, Internet, Planet, Ticket, Vertreter.
    private static readonly string[] EtKeepers = ["geordn", "intern", "plan", "tick", "tr"];

    private static readonly string[] Step3Suffixes = ["end", "ung", "ig", "ik", "isch", "lich", "heit", "keit"];

    private static readonly string[] Step4Suffixes = ["'s", "'sch", "'"];

    public override bool OnlyLastPartInflects => true;

    public override string Stem(string word)
    {
        var s = new StringBuilder(word);

        // Prelude: u and y between vowels become U and Y, then ß becomes ss and ae, oe and ue become ä, ö and ü,
        // except for the ue in qu.
        for (int i = 1; i + 1 < s.Length; i++)
        {
            if ((s[i] == 'u' || s[i] == 'y') && IsVowel(s[i - 1]) && IsVowel(s[i + 1]))
            {
                s[i] = char.ToUpperInvariant(s[i]);
            }
        }
        for (int i = 0; i < s.Length;)
        {
            char ch = s[i];
            if (ch == 'ß')
            {
                s[i] = 's';
                s.Insert(i + 1, 's');
                i += 2;
            }
            else if (i + 1 < s.Length && s[i + 1] == 'e' && ch is 'a' or 'o' or 'u')
            {
                s[i] = ch switch { 'a' => 'ä', 'o' => 'ö', _ => 'ü' };
                s.Remove(i + 1, 1);
                i += 1;
            }
            else if (ch == 'q' && i + 1 < s.Length && s[i + 1] == 'u')
            {
                i += 2;
            }
            else
            {
                i += 1;
            }
        }

        // Regions, with R1 starting no earlier than the fourth letter.
        int p1 = s.Length, p2 = s.Length;
        if (s.Length >= 3)
        {
            int c = PastVowelAndConsonant(s, 0);
            if (c >= 0)
            {
                p1 = Math.Max(c, 3);
                c = PastVowelAndConsonant(s, c);
                if (c >= 0) p2 = c;
            }
        }

        Step1(s, p1);
        Step2(s, p1);
        Step3(s, p1, p2);
        Step4(s);

        // Postlude: back to lower case, and the umlauts lose their dots.
        for (int i = 0; i < s.Length; i++)
        {
            s[i] = s[i] switch
            {
                'Y' => 'y',
                'U' => 'u',
                'ä' => 'a',
                'ö' => 'o',
                'ü' => 'u',
                var other => other,
            };
        }
        return s.ToString();
    }

    private static void Step1(StringBuilder s, int p1)
    {
        int found = LongestSuffix(s, s.Length, Step1Suffixes);
        if (found < 0) return;
        string suffix = Step1Suffixes[found];
        int pos = s.Length - suffix.Length;
        if (pos < p1) return;
        switch (suffix)
        {
            case "em":
                if (!EndsWith(s, pos, "syst")) s.Length = pos;
                break;
            case "ern" or "er" or "erin" or "erinnen":
                s.Length = pos;
                break;
            case "e" or "en" or "es":
                s.Length = pos;
                // -nisse to -nis.
                if (EndsWith(s, pos, "niss")) s.Length = pos - 1;
                break;
            case "s":
                if (pos >= 1 && IsSEnding(s[pos - 1])) s.Length = pos;
                break;
            case "ln" or "lns":
                s.Length = pos;
                s.Append('l');
                break;
        }
    }

    private static void Step2(StringBuilder s, int p1)
    {
        int found = LongestSuffix(s, s.Length, Step2Suffixes);
        if (found < 0) return;
        string suffix = Step2Suffixes[found];
        int pos = s.Length - suffix.Length;
        if (pos < p1) return;
        switch (suffix)
        {
            case "en" or "er" or "est":
                s.Length = pos;
                break;
            case "st":
                // A consonant from the list before it, and three more letters before that.
                if (pos >= 4 && IsSEnding(s[pos - 1]) && s[pos - 1] != 'r') s.Length = pos;
                break;
            case "et":
                if (pos >= 1 && "dfgklmnrstUzä".Contains(s[pos - 1]) && LongestSuffix(s, pos, EtKeepers) < 0)
                {
                    s.Length = pos;
                }
                break;
        }
    }

    private static void Step3(StringBuilder s, int p1, int p2)
    {
        int found = LongestSuffix(s, s.Length, Step3Suffixes);
        if (found < 0) return;
        string suffix = Step3Suffixes[found];
        int pos = s.Length - suffix.Length;
        if (pos < p2) return;
        switch (suffix)
        {
            case "end" or "ung":
                s.Length = pos;
                if (EndsWith(s, pos, "ig") && !EndsWith(s, pos - 2, "e") && pos - 2 >= p2) s.Length = pos - 2;
                break;
            case "ig" or "ik" or "isch":
                if (!EndsWith(s, pos, "e")) s.Length = pos;
                break;
            case "lich" or "heit":
                s.Length = pos;
                if ((EndsWith(s, pos, "er") || EndsWith(s, pos, "en")) && pos - 2 >= p1) s.Length = pos - 2;
                break;
            case "keit":
                s.Length = pos;
                if (EndsWith(s, pos, "lich") && pos - 4 >= p2) s.Length = pos - 4;
                else if (EndsWith(s, pos, "ig") && pos - 2 >= p2) s.Length = pos - 2;
                break;
        }
    }

    private static void Step4(StringBuilder s)
    {
        // Apostrophe endings, as long as two letters remain.
        int found = LongestSuffix(s, s.Length, Step4Suffixes);
        if (found < 0) return;
        int pos = s.Length - Step4Suffixes[found].Length;
        if (pos >= 2) s.Length = pos;
    }

    private static bool IsVowel(char ch) => ch is 'a' or 'e' or 'i' or 'o' or 'u' or 'y' or 'ä' or 'ö' or 'ü';

    private static bool IsSEnding(char ch) =>
        ch is 'b' or 'd' or 'f' or 'g' or 'h' or 'k' or 'l' or 'm' or 'n' or 'r' or 't';

    /// <summary>
    /// The position after the first non-vowel that follows a vowel, from <paramref name="start"/>, or -1.
    /// </summary>
    private static int PastVowelAndConsonant(StringBuilder s, int start)
    {
        int i = start;
        while (i < s.Length && !IsVowel(s[i])) i++;
        if (i >= s.Length) return -1;
        while (i < s.Length && IsVowel(s[i])) i++;
        return i < s.Length ? i + 1 : -1;
    }

    /// <summary>Whether the text before <paramref name="end"/> ends with <paramref name="suffix"/>.</summary>
    private static bool EndsWith(StringBuilder s, int end, string suffix)
    {
        int start = end - suffix.Length;
        if (start < 0) return false;
        for (int i = 0; i < suffix.Length; i++)
        {
            if (s[start + i] != suffix[i]) return false;
        }
        return true;
    }

    /// <summary>
    /// The index of the longest suffix in the list that the text before <paramref name="end"/> ends with, or -1.
    /// </summary>
    private static int LongestSuffix(StringBuilder s, int end, string[] suffixes)
    {
        int best = -1;
        for (int i = 0; i < suffixes.Length; i++)
        {
            if ((best < 0 || suffixes[i].Length > suffixes[best].Length) && EndsWith(s, end, suffixes[i])) best = i;
        }
        return best;
    }
}
