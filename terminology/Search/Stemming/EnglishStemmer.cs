using System.Collections.Frozen;
using System.Text;

namespace Vocabula.Terminology.Search.Stemming;

/// <summary>The Snowball English (Porter2) stemming algorithm, 3.2.0.</summary>
internal sealed class EnglishStemmer : Stemmer
{
    // Whole words with a fixed stem, checked before anything else; a word that maps to itself is left alone.
    private static readonly FrozenDictionary<string, string> Exceptions = new Dictionary<string, string>
    {
        ["skis"] = "ski",
        ["skies"] = "sky",
        ["idly"] = "idl",
        ["gently"] = "gentl",
        ["ugly"] = "ugli",
        ["early"] = "earli",
        ["only"] = "onli",
        ["singly"] = "singl",
        ["sky"] = "sky",
        ["news"] = "news",
        ["howe"] = "howe",
        ["atlas"] = "atlas",
        ["cosmos"] = "cosmos",
        ["bias"] = "bias",
        ["andes"] = "andes",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    // Prefixes that end R1 where they end, whatever the vowels say.
    private static readonly string[] RegionPrefixes =
        ["gener", "commun", "arsen", "past", "univers", "later", "emerg", "organ", "inter"];

    private static readonly string[] Step1bSuffixes = ["eed", "eedly", "ed", "edly", "ingly", "ing"];

    private static readonly string[] Step2Suffixes =
    [
        "tional", "enci", "anci", "abli", "entli", "izer", "ization", "ational", "ation", "ator", "alism", "aliti",
        "alli", "fulness", "ousli", "ousness", "iveness", "iviti", "biliti", "bli", "ogist", "ogi", "fulli", "lessli",
        "li",
    ];

    private static readonly string[] Step2Replacements =
    [
        "tion", "ence", "ance", "able", "ent", "ize", "ize", "ate", "ate", "ate", "al", "al",
        "al", "ful", "ous", "ous", "ive", "ive", "ble", "ble", "og", "og", "ful", "less",
        "",
    ];

    private static readonly string[] Step3Suffixes =
        ["tional", "ational", "alize", "icate", "iciti", "ical", "ful", "ness", "ative"];

    private static readonly string[] Step3Replacements = ["tion", "ate", "al", "ic", "ic", "ic", "", "", ""];

    private static readonly string[] Step4Suffixes =
    [
        "al", "ance", "ence", "er", "ic", "able", "ible", "ant", "ement", "ment", "ent", "ism", "ate", "iti", "ous",
        "ive", "ize", "ion",
    ];

    public override string Stem(string word)
    {
        if (Exceptions.TryGetValue(word, out var exception)) return exception;
        if (word.Length < 3) return word;

        var s = new StringBuilder(word);

        // Prelude: drop a leading apostrophe, and mark a y that acts as a consonant as Y.
        bool yFound = false;
        if (s.Length > 0 && s[0] == '\'') s.Remove(0, 1);
        if (s.Length > 0 && s[0] == 'y')
        {
            s[0] = 'Y';
            yFound = true;
        }
        for (int i = 1; i < s.Length; i++)
        {
            if (s[i] == 'y' && IsVowel(s[i - 1]))
            {
                s[i] = 'Y';
                yFound = true;
            }
        }

        // Regions.
        int p1 = s.Length, p2 = s.Length;
        int c = -1;
        foreach (var prefix in RegionPrefixes)
        {
            if (StartsWith(s, prefix))
            {
                c = prefix.Length;
                break;
            }
        }
        if (c < 0) c = PastVowelAndConsonant(s, 0);
        if (c >= 0)
        {
            p1 = c;
            c = PastVowelAndConsonant(s, c);
            if (c >= 0) p2 = c;
        }

        Step1a(s);
        Step1b(s, p1);
        Step1c(s);
        Step2(s, p1);
        Step3(s, p1, p2);
        Step4(s, p2);
        Step5(s, p1, p2);

        if (yFound) s.Replace('Y', 'y');
        return s.ToString();
    }

    private static void Step1a(StringBuilder s)
    {
        if (EndsWith(s, s.Length, "'s'")) s.Length -= 3;
        else if (EndsWith(s, s.Length, "'s")) s.Length -= 2;
        else if (EndsWith(s, s.Length, "'")) s.Length -= 1;

        int n = s.Length;
        if (EndsWith(s, n, "sses"))
        {
            s.Length -= 2;
        }
        else if (EndsWith(s, n, "ied") || EndsWith(s, n, "ies"))
        {
            // ties to tie, cries to cri.
            int pos = n - 3;
            s.Length = pos;
            s.Append(pos >= 2 ? "i" : "ie");
        }
        else if (EndsWith(s, n, "us") || EndsWith(s, n, "ss"))
        {
        }
        else if (EndsWith(s, n, "s"))
        {
            // Only with a vowel earlier than the letter just before the s.
            if (HasVowel(s, n - 2)) s.Length -= 1;
        }
    }

    private static void Step1b(StringBuilder s, int p1)
    {
        int n = s.Length;
        int found = LongestSuffix(s, n, Step1bSuffixes);
        if (found < 0) return;
        string suffix = Step1bSuffixes[found];
        int pos = n - suffix.Length;

        if (suffix is "eed" or "eedly")
        {
            if (pos < p1) return;
            if (IsExactly(s, pos, "proc") || IsExactly(s, pos, "exc") || IsExactly(s, pos, "succ")) return;
            s.Length = pos;
            s.Append("ee");
            return;
        }

        if (suffix == "ing")
        {
            // dying to die, and inning, outing and the like left alone.
            if (EndsWith(s, pos, "y"))
            {
                if (pos == 2 && !IsVowel(s[0]))
                {
                    s.Length = pos - 1;
                    s.Append("ie");
                    return;
                }
            }
            else if (IsExactly(s, pos, "inn") || IsExactly(s, pos, "out") || IsExactly(s, pos, "cann")
                || IsExactly(s, pos, "herr") || IsExactly(s, pos, "earr") || IsExactly(s, pos, "even"))
            {
                return;
            }
        }

        // ed, edly, ing and ingly go when there is a vowel before them.
        if (!HasVowel(s, pos)) return;
        s.Length = pos;
        n = pos;

        if (EndsWith(s, n, "at") || EndsWith(s, n, "bl") || EndsWith(s, n, "iz"))
        {
            s.Append('e');
        }
        else if (n >= 2 && s[n - 1] == s[n - 2] && "bdfgmnprt".Contains(s[n - 1]))
        {
            // Undouble, except in add, egg, odd and the like.
            if (!(n == 3 && "aeo".Contains(s[0]))) s.Length -= 1;
        }
        else if (n == p1 && IsShort(s, n))
        {
            s.Append('e');
        }
    }

    private static void Step1c(StringBuilder s)
    {
        int n = s.Length;
        if (n >= 3 && (s[n - 1] == 'y' || s[n - 1] == 'Y') && !IsVowel(s[n - 2])) s[n - 1] = 'i';
    }

    private static void Step2(StringBuilder s, int p1)
    {
        int n = s.Length;
        int found = LongestSuffix(s, n, Step2Suffixes);
        if (found < 0) return;
        int pos = n - Step2Suffixes[found].Length;
        if (pos < p1) return;
        switch (Step2Suffixes[found])
        {
            case "ogi":
                if (pos < 1 || s[pos - 1] != 'l') return;
                break;
            case "li":
                if (pos < 1 || !"cdeghkmnrt".Contains(s[pos - 1])) return;
                break;
        }
        s.Length = pos;
        s.Append(Step2Replacements[found]);
    }

    private static void Step3(StringBuilder s, int p1, int p2)
    {
        int n = s.Length;
        int found = LongestSuffix(s, n, Step3Suffixes);
        if (found < 0) return;
        int pos = n - Step3Suffixes[found].Length;
        if (pos < p1) return;
        if (Step3Suffixes[found] == "ative" && pos < p2) return;
        s.Length = pos;
        s.Append(Step3Replacements[found]);
    }

    private static void Step4(StringBuilder s, int p2)
    {
        int n = s.Length;
        int found = LongestSuffix(s, n, Step4Suffixes);
        if (found < 0) return;
        int pos = n - Step4Suffixes[found].Length;
        if (pos < p2) return;
        if (Step4Suffixes[found] == "ion" && (pos < 1 || (s[pos - 1] != 's' && s[pos - 1] != 't'))) return;
        s.Length = pos;
    }

    private static void Step5(StringBuilder s, int p1, int p2)
    {
        int n = s.Length;
        if (n == 0) return;
        int pos = n - 1;
        if (s[pos] == 'e')
        {
            if (pos >= p2 || (pos >= p1 && !IsShort(s, pos))) s.Length = pos;
        }
        else if (s[pos] == 'l')
        {
            if (pos >= p2 && pos >= 1 && s[pos - 1] == 'l') s.Length = pos;
        }
    }

    /// <summary>Whether the text before <paramref name="end"/> ends in a short syllable.</summary>
    private static bool IsShort(StringBuilder s, int end)
    {
        if (end >= 3 && !IsVowelWxy(s[end - 1]) && IsVowel(s[end - 2]) && !IsVowel(s[end - 3])) return true;
        if (end == 2 && !IsVowel(s[1]) && IsVowel(s[0])) return true;
        return EndsWith(s, end, "past");
    }

    private static bool IsVowel(char ch) => ch is 'a' or 'e' or 'i' or 'o' or 'u' or 'y';

    private static bool IsVowelWxy(char ch) => IsVowel(ch) || ch is 'w' or 'x' or 'Y';

    /// <summary>Whether any letter before <paramref name="end"/> is a vowel.</summary>
    private static bool HasVowel(StringBuilder s, int end)
    {
        for (int i = 0; i < end; i++)
        {
            if (IsVowel(s[i])) return true;
        }
        return false;
    }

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

    private static bool StartsWith(StringBuilder s, string prefix) =>
        s.Length >= prefix.Length && IsExactly(s, prefix.Length, prefix);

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

    /// <summary>Whether the text before <paramref name="end"/> is exactly <paramref name="text"/>.</summary>
    private static bool IsExactly(StringBuilder s, int end, string text) =>
        end == text.Length && EndsWith(s, end, text);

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
