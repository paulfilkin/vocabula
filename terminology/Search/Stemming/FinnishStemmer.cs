using System.Text;

namespace Vocabula.Terminology.Search.Stemming;

/// <summary>The Snowball Finnish stemming algorithm, 3.2.0.</summary>
internal sealed class FinnishStemmer : Stemmer
{
    private const string Vowels = "aeiouyäö";
    private const string Consonants = "bcdfghjklmnpqrstvwxz";
    private const string ParticleEnd = Vowels + "nt";

    private static readonly string[] Particles =
        ["kin", "kaan", "kään", "ko", "kö", "han", "hän", "pa", "pä", "sti"];

    private static readonly string[] Possessives = ["si", "ni", "nsa", "nsä", "mme", "nne", "an", "än", "en"];

    private static readonly string[] CaseEndings =
    [
        "hän", "hön", "han", "hen", "hin", "hon", "hun", "siin", "seen", "den", "tten",
        "n",
        "a", "ä",
        "tta", "ttä",
        "ta", "tä", "ssa", "ssä", "sta", "stä", "lla", "llä", "lta", "ltä", "lle", "na", "nä", "ksi", "ine",
    ];

    private static readonly string[] OtherEndings =
    [
        "mpi", "mpa", "mpä", "mmi", "mma", "mmä",
        "impi", "impa", "impä", "immi", "imma", "immä", "eja", "ejä",
    ];

    private static readonly string[] LongVowels = ["aa", "ee", "ii", "oo", "uu", "ää", "öö"];

    private static readonly string[] VowelI = ["ai", "ei", "ii", "oi", "ui", "äi", "öi", "'"];

    public override string Stem(string word)
    {
        var w = new Word(word);

        // Regions.
        int c = PastVowelAndConsonant(w.S, 0);
        if (c >= 0)
        {
            w.P1 = c;
            c = PastVowelAndConsonant(w.S, c);
            if (c >= 0) w.P2 = c;
        }

        bool endingRemoved = false;
        w.Backwards();
        ParticleEtc(w);
        w.Backwards();
        Possessive(w);
        w.Backwards();
        if (CaseEnding(w)) endingRemoved = true;
        w.Backwards();
        OtherEnding(w);
        w.Backwards();
        if (endingRemoved) IPlural(w);
        else TPlural(w);
        w.Backwards();
        Tidy(w);
        return w.S.ToString();
    }

    private static void ParticleEtc(Word w)
    {
        int found = w.FindSuffixFrom(w.P1, Particles);
        if (found < 0) return;
        if (Particles[found] == "sti")
        {
            if (!w.R2) return;
        }
        else if (!w.In(ParticleEnd))
        {
            return;
        }
        w.Delete();
    }

    private static void Possessive(Word w)
    {
        int found = w.FindSuffixFrom(w.P1, Possessives);
        if (found < 0) return;
        switch (Possessives[found])
        {
            case "si":
                // ksi is the translative case.
                if (!w.Test(() => w.Eq("k"))) w.Delete();
                break;
            case "ni":
                // kseni is ksi and ni.
                w.Delete();
                w.Ket = w.C;
                if (w.Eq("kse"))
                {
                    w.Bra = w.C;
                    w.Replace("ksi");
                }
                break;
            case "nsa" or "nsä" or "mme" or "nne":
                w.Delete();
                break;
            case "an":
                if (w.EndsWithAny("ta", "ssa", "sta", "lla", "lta", "na")) w.Delete();
                break;
            case "än":
                if (w.EndsWithAny("tä", "ssä", "stä", "llä", "ltä", "nä")) w.Delete();
                break;
            case "en":
                if (w.EndsWithAny("lle", "ine")) w.Delete();
                break;
        }
    }

    private static bool CaseEnding(Word w)
    {
        int found = w.FindSuffixFrom(w.P1, CaseEndings, CaseCondition);
        if (found < 0) return false;
        switch (CaseEndings[found])
        {
            case "n":
                // The illative after a long vowel and the genitive after ie take the vowel before the n too.
                int c = w.C;
                if (w.Test(() => w.EndsWithAny(LongVowels) || w.Eq("ie")) && w.Next()) w.Bra = w.C;
                else w.C = c;
                break;
            case "a" or "ä":
                if (!(w.In(Vowels) && w.In(Consonants))) return false;
                break;
            case "tta" or "ttä":
                if (!w.Eq("e")) return false;
                break;
        }
        w.Delete();
        return true;
    }

    /// <summary>The conditions on the illative and genitive plural endings, tested within R1.</summary>
    private static bool CaseCondition(Word w, string ending) => ending switch
    {
        "hän" => w.Eq("ä") || w.Eq("'"),
        "hön" => w.Eq("ö") || w.Eq("ø") || w.Eq("'"),
        "han" => w.Eq("a") || w.Eq("'"),
        "hen" => w.Eq("e") || w.Eq("'"),
        "hin" => w.Eq("i") || w.Eq("'"),
        "hon" => w.Eq("o") || w.Eq("'"),
        "hun" => w.Eq("u") || w.Eq("'"),
        "siin" or "den" or "tten" => w.EndsWithAny(VowelI),
        "seen" => w.EndsWithAny(LongVowels),
        _ => true,
    };

    private static void OtherEnding(Word w)
    {
        int found = w.FindSuffixFrom(w.P2, OtherEndings);
        if (found < 0) return;
        if (found < 6 && w.Test(() => w.Eq("po"))) return;
        w.Delete();
    }

    private static void IPlural(Word w)
    {
        if (w.FindSuffixFrom(w.P1, ["i", "j"]) >= 0) w.Delete();
    }

    private static void TPlural(Word w)
    {
        // A t after a vowel, both within R1.
        if (w.C < w.P1) return;
        w.Limit = w.P1;
        w.Ket = w.C;
        bool t = w.Eq("t") && w.Test(() => w.In(Vowels));
        w.Bra = w.C;
        w.Limit = 0;
        if (!t) return;
        w.Delete();

        int found = w.FindSuffixFrom(w.P2, ["mma", "imma"]);
        if (found < 0) return;
        if (found == 0 && w.Test(() => w.Eq("po"))) return;
        w.Delete();
    }

    private static void Tidy(Word w)
    {
        if (w.C < w.P1) return;
        w.Limit = w.P1;

        // Undouble a long vowel.
        if (w.Test(() => w.EndsWithAny(LongVowels)))
        {
            w.Ket = w.C;
            if (w.Next())
            {
                w.Bra = w.C;
                w.Delete();
            }
        }
        w.Backwards();

        // A final a, ä, e or i after a consonant.
        w.Ket = w.C;
        if (w.In("aäei"))
        {
            w.Bra = w.C;
            if (w.In(Consonants)) w.Delete();
        }
        w.Backwards();

        // A final j after o or u.
        w.Ket = w.C;
        if (w.Eq("j"))
        {
            w.Bra = w.C;
            if (w.Eq("o") || w.Eq("u")) w.Delete();
        }
        w.Backwards();

        // A final o after j.
        w.Ket = w.C;
        if (w.Eq("o"))
        {
            w.Bra = w.C;
            if (w.Eq("j")) w.Delete();
        }
        w.Backwards();
        w.Limit = 0;

        // Undouble the last consonant.
        while (!w.Test(() => w.NotIn(Vowels)))
        {
            if (!w.Next()) break;
        }
        if (w.Test(() => w.NotIn(Vowels)))
        {
            w.Ket = w.C;
            if (w.In(Consonants))
            {
                w.Bra = w.C;
                string x = w.S.ToString(w.Bra, 1);
                if (w.Eq(x)) w.Delete();
            }
        }
        w.Backwards();

        w.Ket = w.C;
        if (w.Eq("'"))
        {
            w.Bra = w.C;
            w.Delete();
        }
    }

    /// <summary>
    /// The position after the first non-vowel that follows a vowel, from <paramref name="start"/>, or -1.
    /// </summary>
    private static int PastVowelAndConsonant(StringBuilder s, int start)
    {
        int i = start;
        while (i < s.Length && !Vowels.Contains(s[i])) i++;
        if (i >= s.Length) return -1;
        while (i < s.Length && Vowels.Contains(s[i])) i++;
        return i < s.Length ? i + 1 : -1;
    }

    /// <summary>
    /// The word being stemmed, with Snowball's cursor, backward limit, slice and regions; one per call.
    /// </summary>
    private sealed class Word(string word)
    {
        public StringBuilder S { get; } = new(word);
        public int C { get; set; }
        public int Limit { get; set; }
        public int Bra { get; set; }
        public int Ket { get; set; }
        public int P1 { get; set; } = word.Length;
        public int P2 { get; set; } = word.Length;

        public bool R2 => P2 <= C;

        /// <summary>Puts the cursor at the end, to work backwards.</summary>
        public void Backwards() => C = S.Length;

        /// <summary>
        /// Matches the longest suffix in the list that starts no earlier than <paramref name="limit"/> and meets the
        /// condition (tested within the same limit), which becomes the slice; -1 for none.
        /// </summary>
        public int FindSuffixFrom(int limit, string[] suffixes, Func<Word, string, bool>? condition = null)
        {
            if (C < limit) return -1;
            int saved = Limit;
            Limit = limit;
            int end = C;
            int result = -1;
            var tried = new bool[suffixes.Length];
            while (true)
            {
                int best = -1;
                for (int i = 0; i < suffixes.Length; i++)
                {
                    if (!tried[i] && (best < 0 || suffixes[i].Length > suffixes[best].Length) && EndsAt(suffixes[i]))
                    {
                        best = i;
                    }
                }
                if (best < 0) break;
                tried[best] = true;
                C = end - suffixes[best].Length;
                bool ok = condition is null || condition(this, suffixes[best]);
                C = end - suffixes[best].Length;
                if (ok)
                {
                    result = best;
                    break;
                }
                C = end;
            }
            Limit = saved;
            if (result < 0)
            {
                C = end;
                return -1;
            }
            Ket = end;
            Bra = C;
            return result;
        }

        private bool EndsAt(string text)
        {
            int start = C - text.Length;
            if (start < Limit) return false;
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

        /// <summary>Whether the text before the cursor ends with any of these, moving past the longest.</summary>
        public bool EndsWithAny(params string[] texts)
        {
            int best = -1;
            for (int i = 0; i < texts.Length; i++)
            {
                if ((best < 0 || texts[i].Length > texts[best].Length) && EndsAt(texts[i])) best = i;
            }
            if (best < 0) return false;
            C -= texts[best].Length;
            return true;
        }

        public bool Next()
        {
            if (C <= Limit) return false;
            C--;
            return true;
        }

        public bool In(string group)
        {
            if (C <= Limit || !group.Contains(S[C - 1])) return false;
            C--;
            return true;
        }

        public bool NotIn(string group)
        {
            if (C <= Limit || group.Contains(S[C - 1])) return false;
            C--;
            return true;
        }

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
    }
}
