using System.Text;

namespace Vocabula.Terminology.Search.Stemming;

/// <summary>
/// The Snowball Dutch stemming algorithm, 3.2.0 (Kraaij and Pohlmann's algorithm, which replaced the Porter-style one).
/// </summary>
internal sealed class DutchStemmer : Stemmer
{
    private const string A = "aäáàâ", E = "eëéèê", I = "iïíìî", O = "oöóòô", U = "uüúùû";
    private const string AIOU = A + I + O + U;
    private const string AEIOU = A + E + I + O + U;
    private const string Vowels = AEIOU + "y";

    private static readonly string[] Step1Suffixes = ["'s", "s", "ies", "es", "és", "aus", "en", "nde"];

    private static readonly string[] Step2Suffixes =
        ["je", "ge", "lijke", "ische", "de", "te", "se", "re", "le", "ene", "ieve"];

    private static readonly string[] Step3Suffixes =
        ["atie", "iteit", "heid", "sel", "ster", "rder", "ing", "isme", "erij", "arij", "fie", "gie", "tst", "dst"];

    private static readonly string[] Step4Suffixes =
    [
        "ioneel", "atief", "baar", "naar", "laar", "raar", "tant", "lijker", "lijkst", "achtig", "achtiger", "achtigst",
        "eriger", "erigst", "erig", "end",
    ];

    private static readonly string[] Step4IgSuffixes = ["iger", "igst", "ig"];

    private static readonly string[] Step6Suffixes =
    [
        "bb", "cc", "dd", "ff", "gg", "hh", "jj", "kk", "ll", "mm", "nn", "pp", "qq", "rr", "ss", "tt", "vv", "ww",
        "xx", "zz", "v", "z",
    ];

    private static readonly string[] Step7Suffixes = ["kt", "ft", "pt"];

    private static readonly string[] LengthenSuffixes =
    [
        "a", "ä", "á", "à", "â", "o", "ö", "ó", "ò", "ô", "u", "ü", "ú", "ù", "û", "e", "é", "è", "ê", "eë",
        "ië",
    ];

    public override string Stem(string word)
    {
        var w = new Word(word);
        bool stemmed = false;
        w.Measure();

        w.Backwards();
        if (Step1(w)) stemmed = true;
        w.Backwards();
        if (Step2(w)) stemmed = true;
        w.Backwards();
        if (Step3(w)) stemmed = true;
        w.Backwards();
        if (Step4(w)) stemmed = true;

        if (LosePrefix(w))
        {
            w.Measure();
            w.Backwards();
            stemmed = true;
            Step1c(w);
        }
        if (LoseInfix(w))
        {
            w.Measure();
            w.Backwards();
            stemmed = true;
            Step1c(w);
        }

        w.Backwards();
        if (Step7(w)) stemmed = true;
        w.Backwards();
        if (stemmed) Step6(w);
        return w.S.ToString();
    }

    private static bool Step1(Word w)
    {
        int found = w.FindSuffix(Step1Suffixes);
        if (found < 0) return false;
        switch (Step1Suffixes[found])
        {
            case "'s":
                w.Delete();
                return true;
            case "s":
                if (!w.R1 || w.Test(() => w.Eq("t") && w.R1) || !w.Consonant()) return false;
                w.Delete();
                return true;
            case "ies":
                if (!w.R1) return false;
                w.Replace("ie");
                return true;
            case "es":
                if (w.Test(() => w.Eq("ar") && w.R1 && w.Consonant()))
                {
                    w.Delete();
                    LengthenVowel(w);
                    return true;
                }
                if (w.Test(() => w.Eq("er") && w.R1 && w.Consonant()))
                {
                    w.Delete();
                    return true;
                }
                if (!w.R1 || !w.Consonant()) return false;
                w.Replace("e");
                return true;
            case "és":
                if (!w.R1) return false;
                w.Replace("é");
                return true;
            case "aus":
                if (!w.R1 || !w.Vowel()) return false;
                w.Replace("au");
                return true;
            case "en":
                return Step1En(w);
            case "nde":
                w.Replace("nd");
                return true;
        }
        return false;
    }

    private static bool Step1En(Word w)
    {
        int c = w.C;
        if (w.Eq("hed") && w.R1)
        {
            w.Bra = w.C;
            w.Replace("heid");
            return true;
        }
        w.C = c;
        if (w.Eq("nd"))
        {
            w.Delete();
            return true;
        }
        w.C = c;
        if (w.Eq("d") && w.R1 && w.Consonant())
        {
            w.Bra = w.C;
            w.Delete();
            return true;
        }
        w.C = c;
        if ((w.Eq("i") || w.Eq("j")) && w.Vowel())
        {
            w.Delete();
            return true;
        }
        w.C = c;
        if (w.R1 && w.Consonant())
        {
            w.Delete();
            LengthenVowel(w);
            return true;
        }
        w.C = c;
        return false;
    }

    private static bool Step2(Word w)
    {
        int found = w.FindSuffix(Step2Suffixes);
        if (found < 0) return false;
        switch (Step2Suffixes[found])
        {
            case "je":
                return Step2Je(w);
            case "ge":
                if (!w.R1) return false;
                w.Replace("g");
                return true;
            case "lijke":
                if (!w.R1) return false;
                w.Replace("lijk");
                return true;
            case "ische":
                if (!w.R1) return false;
                w.Replace("isch");
                return true;
            case "de":
                if (!w.R1 || !w.Consonant()) return false;
                w.Delete();
                return true;
            case "te":
                if (!w.R1) return false;
                w.Replace("t");
                return true;
            case "se":
                if (!w.R1) return false;
                w.Replace("s");
                return true;
            case "re":
                if (!w.R1) return false;
                w.Replace("r");
                return true;
            case "le":
                if (!w.R1) return false;
                w.Delete();
                w.Attach("l");
                LengthenVowel(w);
                return true;
            case "ene":
                if (!w.R1 || !w.Consonant()) return false;
                w.Delete();
                w.Attach("en");
                LengthenVowel(w);
                return true;
            case "ieve":
                if (!w.R1 || !w.Consonant()) return false;
                w.Replace("ief");
                return true;
        }
        return false;
    }

    private static bool Step2Je(Word w)
    {
        int c = w.C;
        if (w.Eq("'t"))
        {
            w.Bra = w.C;
            w.Delete();
            return true;
        }
        w.C = c;
        if (w.Eq("et"))
        {
            w.Bra = w.C;
            if (w.R1 && w.Consonant())
            {
                w.Delete();
                return true;
            }
        }
        w.C = c;
        w.Bra = c;
        if (w.Eq("rnt"))
        {
            w.Bra = w.C;
            w.Replace("rn");
            return true;
        }
        w.C = c;
        if (w.Eq("t"))
        {
            w.Bra = w.C;
            if (w.R1 && w.VowelBeforeNext())
            {
                w.Delete();
                return true;
            }
        }
        w.C = c;
        w.Bra = c;
        if (w.Eq("ink"))
        {
            w.Bra = w.C;
            w.Replace("ing");
            return true;
        }
        w.C = c;
        if (w.Eq("mp"))
        {
            w.Bra = w.C;
            w.Replace("m");
            return true;
        }
        w.C = c;
        if (w.Eq("'"))
        {
            w.Bra = w.C;
            if (w.R1)
            {
                w.Delete();
                return true;
            }
        }
        w.C = c;
        w.Bra = c;
        if (w.R1 && w.Consonant())
        {
            w.Delete();
            return true;
        }
        return false;
    }

    private static bool Step3(Word w)
    {
        int found = w.FindSuffix(Step3Suffixes);
        if (found < 0) return false;
        switch (Step3Suffixes[found])
        {
            case "atie":
                if (!w.R1) return false;
                w.Replace("eer");
                return true;
            case "iteit":
                if (!w.R1) return false;
                w.Delete();
                LengthenVowel(w);
                return true;
            case "heid" or "sel" or "ster":
                if (!w.R1) return false;
                w.Delete();
                return true;
            case "rder":
                w.Replace("r");
                return true;
            case "ing" or "isme" or "erij":
                // schilderij is not schild.
                if (w.Test(() => w.Eq("ild")))
                {
                    w.Replace("er");
                    return true;
                }
                if (!w.R1) return false;
                w.Delete();
                LengthenVowel(w);
                return true;
            case "arij":
                if (!w.R1 || !w.Consonant()) return false;
                w.Replace("aar");
                return true;
            case "fie":
                if (!w.R2) return false;
                w.Delete();
                w.Attach("f");
                LengthenVowel(w);
                return true;
            case "gie":
                if (!w.R2) return false;
                w.Delete();
                w.Attach("g");
                LengthenVowel(w);
                return true;
            case "tst":
                if (!w.R1 || !w.Consonant()) return false;
                w.Replace("t");
                return true;
            case "dst":
                if (!w.R1 || !w.Consonant()) return false;
                w.Replace("d");
                return true;
        }
        return false;
    }

    private static bool Step4(Word w)
    {
        int end = w.C;
        int found = w.FindSuffix(Step4Suffixes);
        if (found >= 0)
        {
            bool done = false;
            switch (Step4Suffixes[found])
            {
                case "ioneel":
                    if (w.R1) { w.Replace("ie"); done = true; }
                    break;
                case "atief":
                    if (w.R1) { w.Replace("eer"); done = true; }
                    break;
                case "baar":
                    if (w.R1) { w.Delete(); done = true; }
                    break;
                case "naar":
                    if (w.R1 && w.Vowel()) { w.Replace("n"); done = true; }
                    break;
                case "laar":
                    if (w.R1 && w.Vowel()) { w.Replace("l"); done = true; }
                    break;
                case "raar":
                    if (w.R1 && w.Vowel()) { w.Replace("r"); done = true; }
                    break;
                case "tant":
                    if (w.R1) { w.Replace("teer"); done = true; }
                    break;
                case "lijker" or "lijkst":
                    if (w.R1) { w.Replace("lijk"); done = true; }
                    break;
                case "achtig" or "achtiger" or "achtigst":
                    if (w.R1) { w.Delete(); done = true; }
                    break;
                case "eriger" or "erigst" or "erig" or "end":
                    if (w.R1 && w.Consonant())
                    {
                        w.Delete();
                        LengthenVowel(w);
                        done = true;
                    }
                    break;
            }
            if (done) return true;
        }

        w.C = end;
        found = w.FindSuffix(Step4IgSuffixes);
        if (found < 0) return false;
        // innig is not in.
        if (!w.R1 || w.Test(() => w.Eq("inn") && w.AtLimit) || !w.Consonant()) return false;
        w.Delete();
        LengthenVowel(w);
        return true;
    }

    private static bool Step7(Word w)
    {
        int found = w.FindSuffix(Step7Suffixes);
        if (found < 0) return false;
        w.Replace(Step7Suffixes[found][..1]);
        return true;
    }

    private static void Step6(Word w)
    {
        int found = w.FindSuffix(Step6Suffixes);
        if (found < 0) return;
        string suffix = Step6Suffixes[found];
        // innen is not in.
        if (suffix == "nn" && w.Test(() => w.Eq("i") && w.AtLimit)) return;
        w.Replace(suffix switch { "v" => "f", "z" => "s", _ => suffix[..1] });
    }

    private static void Step1c(Word w)
    {
        w.Ket = w.C;
        if (!(w.Eq("d") || w.Eq("t"))) return;
        char found = w.S[w.C];
        w.Bra = w.C;
        if (!w.R1 || !w.Consonant()) return;
        if (found == 'd')
        {
            if (w.Test(() => w.Eq("n") && w.R1)) return;
            // geïnd goes with innen rather than in.
            if (w.Test(() => w.Eq("in") && w.AtLimit))
            {
                w.Replace("n");
                return;
            }
            w.Delete();
        }
        else
        {
            if (w.Test(() => w.Eq("h") && w.R1)) return;
            // geënt is not en.
            if (w.Test(() => w.Eq("en") && w.AtLimit)) return;
            w.Delete();
        }
    }

    /// <summary>Doubles the vowel of a final closed syllable that has lost its ending (maken, mak, maak).</summary>
    private static void LengthenVowel(Word w)
    {
        int fromEnd = w.S.Length - w.C;
        if (w.NonVowel("wx"))
        {
            w.Ket = w.C;
            int found = w.FindSuffix(LengthenSuffixes);
            if (found >= 0)
            {
                string suffix = LengthenSuffixes[found];
                int c = w.C;
                switch (suffix)
                {
                    case "eë":
                        w.Replace("eëe");
                        break;
                    case "ië":
                        w.Replace("iee");
                        break;
                    case "e" or "é" or "è" or "ê":
                        if (LengthensE(w)) w.Insert(suffix);
                        break;
                    default:
                        if (w.Test(() => w.NotIn(AEIOU) || w.AtLimit)) w.Insert(suffix);
                        break;
                }
                w.C = c;
            }
        }
        w.C = w.S.Length - fromEnd;
    }

    private static bool LengthensE(Word w)
    {
        int c = w.C;
        try
        {
            if (!w.NotIn(AEIOU) && !w.AtLimit) return false;
            int c1 = w.C;
            if (w.In(AIOU) || (w.In(E) && w.AtLimit)) return false;
            w.C = c1;
            if (w.Next() && w.In(AIOU) && w.NotIn(AEIOU)) return false;
            return true;
        }
        finally
        {
            w.C = c;
        }
    }

    private static bool LosePrefix(Word w)
    {
        var s = w.S;
        if (s.Length < 2 || s[0] != 'g' || s[1] != 'e') return false;
        int c = 2;
        if (s.Length - c < 3 || !VowelsThenMore(s, c)) return false;
        // Not geeft, geval or gevaar, but gevalideerd.
        if (StartsAt(s, c, "vali")) c += 4;
        else if (StartsAt(s, c, "eft") || StartsAt(s, c, "val") || StartsAt(s, c, "vaa") || StartsAt(s, c, "vare"))
        {
            return false;
        }
        s.Remove(0, 2);
        c -= 2;
        Undiaeresis(s, c);
        return true;
    }

    private static bool LoseInfix(Word w)
    {
        var s = w.S;
        if (s.Length < 1) return false;
        int pos = -1;
        for (int i = 1; i + 1 < s.Length; i++)
        {
            if (s[i] == 'g' && s[i + 1] == 'e')
            {
                pos = i;
                break;
            }
        }
        if (pos < 0) return false;
        int c = pos + 2;
        if (s.Length - c < 3 || !VowelsThenMore(s, c)) return false;
        s.Remove(pos, 2);
        Undiaeresis(s, pos);
        return true;
    }

    /// <summary>Whether a run of vowels comes after <paramref name="start"/> and something follows it.</summary>
    private static bool VowelsThenMore(StringBuilder s, int start)
    {
        int t = start;
        while (true)
        {
            if (t >= s.Length) return false;
            if (StartsAt(s, t, "ij"))
            {
                t += 2;
                break;
            }
            if (IsVowel(s[t]))
            {
                t++;
                break;
            }
            t++;
        }
        while (t < s.Length)
        {
            if (StartsAt(s, t, "ij")) t += 2;
            else if (IsVowel(s[t])) t++;
            else break;
        }
        return t < s.Length;
    }

    private static void Undiaeresis(StringBuilder s, int c)
    {
        if (c < s.Length && s[c] == 'ë') s[c] = 'e';
        else if (c < s.Length && s[c] == 'ï') s[c] = 'i';
    }

    private static bool StartsAt(StringBuilder s, int start, string text)
    {
        if (start + text.Length > s.Length) return false;
        for (int i = 0; i < text.Length; i++)
        {
            if (s[start + i] != text[i]) return false;
        }
        return true;
    }

    private static bool IsVowel(char ch) => Vowels.Contains(ch);

    /// <summary>The word being stemmed, with Snowball's cursor, slice and regions; one per call.</summary>
    private sealed class Word(string word)
    {
        public StringBuilder S { get; } = new(word);
        public int C { get; set; }
        public int Bra { get; set; }
        public int Ket { get; set; }
        public int P1 { get; private set; }
        public int P2 { get; private set; }

        public bool R1 => P1 <= C;
        public bool R2 => P2 <= C;
        public bool AtLimit => C == 0;

        /// <summary>
        /// Sets the regions: each ends after a vowel run (ij counting as a vowel) and the consonant after it.
        /// </summary>
        public void Measure()
        {
            P1 = P2 = S.Length;
            int c = 0;
            if (!MeasureOne(ref c)) return;
            P1 = c;
            if (!MeasureOne(ref c)) return;
            P2 = c;
        }

        private bool MeasureOne(ref int c)
        {
            while (c < S.Length && !IsVowel(S[c])) c++;
            int count = 0;
            while (c < S.Length)
            {
                if (StartsAt(S, c, "ij")) c += 2;
                else if (IsVowel(S[c])) c++;
                else break;
                count++;
            }
            if (count == 0 || c >= S.Length) return false;
            c++;
            return true;
        }

        /// <summary>Puts the cursor at the end, to work backwards.</summary>
        public void Backwards() => C = S.Length;

        /// <summary>
        /// Matches the longest suffix in the list before the cursor, which becomes the slice; -1 for none.
        /// </summary>
        public int FindSuffix(string[] suffixes)
        {
            int best = -1;
            for (int i = 0; i < suffixes.Length; i++)
            {
                if ((best < 0 || suffixes[i].Length > suffixes[best].Length) && EndsAt(suffixes[i])) best = i;
            }
            if (best < 0) return -1;
            Ket = C;
            C -= suffixes[best].Length;
            Bra = C;
            return best;
        }

        private bool EndsAt(string text)
        {
            int start = C - text.Length;
            if (start < 0) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (S[start + i] != text[i]) return false;
            }
            return true;
        }

        public bool Eq(string text)
        {
            if (!EndsAt(text)) return false;
            C -= text.Length;
            return true;
        }

        public bool Next()
        {
            if (C <= 0) return false;
            C--;
            return true;
        }

        public bool In(string group)
        {
            if (C <= 0 || !group.Contains(S[C - 1])) return false;
            C--;
            return true;
        }

        public bool NotIn(string group)
        {
            if (C <= 0 || group.Contains(S[C - 1])) return false;
            C--;
            return true;
        }

        /// <summary>A letter before the cursor that is not a vowel and not one of <paramref name="also"/>.</summary>
        public bool NonVowel(string also = "")
        {
            if (C <= 0 || IsVowel(S[C - 1]) || also.Contains(S[C - 1])) return false;
            C--;
            return true;
        }

        /// <summary>Snowball's V: a vowel or ij before the cursor, which stays put.</summary>
        public bool Vowel() => Test(() => InVowel() || Eq("ij"));

        private bool InVowel()
        {
            if (C <= 0 || !IsVowel(S[C - 1])) return false;
            C--;
            return true;
        }

        /// <summary>Snowball's VX: a vowel or ij before the letter before the cursor, which stays put.</summary>
        public bool VowelBeforeNext() => Test(() => Next() && (InVowel() || Eq("ij")));

        /// <summary>Snowball's C: a consonant before the cursor that isn't the j of ij; the cursor stays put.</summary>
        public bool Consonant() => Test(() => !Test(() => Eq("ij")) && NonVowel());

        /// <summary>Runs a condition and puts the cursor back, whatever it found.</summary>
        public bool Test(Func<bool> condition)
        {
            int c = C;
            bool result = condition();
            C = c;
            return result;
        }

        public void Replace(string text)
        {
            int delta = text.Length - (Ket - Bra);
            S.Remove(Bra, Ket - Bra);
            S.Insert(Bra, text);
            if (C >= Ket) C += delta;
            else if (C > Bra) C = Bra;
            Ket = Bra + text.Length;
        }

        public void Delete() => Replace("");

        /// <summary>Inserts text at the cursor, which stays before it (Snowball's insert, working backwards).</summary>
        public void Insert(string text) => S.Insert(C, text);

        /// <summary>Inserts text at the cursor, which moves after it (Snowball's attach, working backwards).</summary>
        public void Attach(string text)
        {
            S.Insert(C, text);
            C += text.Length;
        }
    }
}
