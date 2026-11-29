using System.Text;

namespace Vocabula.Terminology.Search.Stemming;

/// <summary>The Snowball Italian stemmer (snowballstem.org, 3.2.0), written from its algorithm.</summary>
internal sealed class ItalianStemmer : Stemmer
{
    private const string V = "aeiouàèìòù";
    private const string Aeio = "aeioàèìò";
    private const string Cg = "cg";

    private static readonly string[] Elided =
    [
        "d'", "l'", "m'", "s'", "t'", "v'", "all'", "dall'", "dell'", "gl'", "nell'", "quell'", "quest'",
        "sull'", "tutt'", "un'",
    ];

    private static readonly string[] Pronouns =
    [
        "ci", "gli", "la", "le", "li", "lo", "mi", "ne", "si", "ti", "vi",
        "sene", "gliela", "gliele", "glieli", "glielo", "gliene",
        "mela", "mele", "meli", "melo", "mene",
        "tela", "tele", "teli", "telo", "tene",
        "cela", "cele", "celi", "celo", "cene",
        "vela", "vele", "veli", "velo", "vene",
    ];

    private static readonly string[] PronounHosts = ["ando", "endo", "ar", "er", "ir"];

    private static readonly string[] StandardSuffixes =
    [
        "anza", "anze", "ico", "ici", "ica", "ice", "iche", "ichi", "ismo",
        "ismi", "abile", "abili", "ibile", "ibili", "ista", "iste", "isti",
        "istà", "istè", "istì", "oso", "osi", "osa", "ose", "mente",
        "atrice", "atrici", "ante", "anti",
        "azione", "azioni", "atore", "atori",
        "logia", "logie",
        "uzione", "uzioni", "usione", "usioni",
        "enza", "enze",
        "amento", "amenti", "imento", "imenti",
        "amente",
        "ità",
        "ivo", "ivi", "iva", "ive",
    ];

    private static readonly string[] AfterAmente = ["iv", "os", "ic", "abil"];
    private static readonly string[] AfterIta = ["abil", "ic", "iv"];

    private static readonly string[] VerbSuffixes =
    [
        "ammo", "ando", "ano", "are", "arono", "asse", "assero", "assi",
        "assimo", "ata", "ate", "ati", "ato", "ava", "avamo", "avano", "avate",
        "avi", "avo", "emmo", "enda", "ende", "endi", "endo", "erà", "erai",
        "eranno", "ere", "erebbe", "erebbero", "erei", "eremmo", "eremo",
        "ereste", "eresti", "erete", "erò", "erono", "essero", "ete",
        "eva", "evamo", "evano", "evate", "evi", "evo", "Yamo", "iamo", "immo",
        "irà", "irai", "iranno", "ire", "irebbe", "irebbero", "irei",
        "iremmo", "iremo", "ireste", "iresti", "irete", "irò", "irono",
        "isca", "iscano", "isce", "isci", "isco", "iscono", "issero", "ita",
        "ite", "iti", "ito", "iva", "ivamo", "ivano", "ivate", "ivi", "ivo",
        "ono", "uta", "ute", "uti", "uto",
        "ar", "ir",
    ];

    private static readonly string[] PreludeMarks = ["á", "é", "í", "ó", "ú", "qu", ""];

    public override string Stem(string word)
    {
        var e = new Env(word);
        Elisions(e);
        e.C = 0;
        Prelude(e);
        e.C = 0;
        MarkRegions(e);

        // Backwards from the end of the word.
        e.Lb = 0;
        e.C = e.L;
        AttachedPronoun(e);
        e.C = e.L;
        if (!StandardSuffix(e))
        {
            e.C = e.L;
            VerbSuffix(e);
        }
        e.C = e.L;
        VowelSuffix(e);

        // Postlude: the marked vowels go back to lower case.
        for (int i = 0; i < e.S.Length; i++)
        {
            if (e.S[i] == 'I') e.S[i] = 'i';
            else if (e.S[i] == 'U') e.S[i] = 'u';
        }
        return e.S.ToString();
    }

    // An elided article or pronoun at the start (l', dell') goes, unless nothing follows it.
    private static void Elisions(Env e)
    {
        e.Bra = e.C;
        if (e.Among(Elided) is null) return;
        e.Ket = e.C;
        if (e.C >= e.L) return;
        e.Delete();
    }

    // Acute accents become grave, qu becomes qU, and u and i between vowels become U and I.
    private static void Prelude(Env e)
    {
        int c = e.C;
        bool more = true;
        while (more)
        {
            e.Bra = e.C;
            string? m = e.Among(PreludeMarks);
            if (m is null) break;
            e.Ket = e.C;
            switch (m)
            {
                case "á": e.SliceFrom("à"); break;
                case "é": e.SliceFrom("è"); break;
                case "í": e.SliceFrom("ì"); break;
                case "ó": e.SliceFrom("ò"); break;
                case "ú": e.SliceFrom("ù"); break;
                case "qu": e.SliceFrom("qU"); break;
                default: more = e.Next(); break;
            }
        }
        e.C = c;
        while (e.GoTo(PreludeStep)) { }
    }

    private static bool PreludeStep(Env e)
    {
        if (!e.InG(V)) return false;
        e.Bra = e.C;
        int c = e.C;
        if (e.Eq("u")) { e.Ket = e.C; if (e.InG(V)) { e.SliceFrom("U"); return true; } }
        e.C = c;
        if (e.Eq("i")) { e.Ket = e.C; if (e.InG(V)) { e.SliceFrom("I"); return true; } }
        return false;
    }

    private static void MarkRegions(Env e)
    {
        e.PV = e.P1 = e.P2 = e.L;
        int c = e.C;

        // RV: after the next vowel when the second letter is a consonant, after the next consonant when the first
        // two letters are vowels, otherwise after the third letter.  divan is an exception.
        bool ok = false;
        if (e.InG(V))
        {
            int c1 = e.C;
            ok = e.OutG(V) && e.GoPast(V);
            if (!ok) { e.C = c1; ok = e.InG(V) && e.GoPastNon(V); }
        }
        if (!ok)
        {
            e.C = c;
            ok = e.Eq("divan");
        }
        if (!ok)
        {
            e.C = c;
            if (e.OutG(V))
            {
                int c1 = e.C;
                ok = e.OutG(V) && e.GoPast(V);
                if (!ok) { e.C = c1; ok = e.InG(V) && e.Next(); }
            }
        }
        if (ok) e.PV = e.C;

        e.C = c;
        if (e.GoPast(V) && e.GoPastNon(V))
        {
            e.P1 = e.C;
            if (e.GoPast(V) && e.GoPastNon(V)) e.P2 = e.C;
        }
        e.C = c;
    }

    // A pronoun attached to a gerund in RV goes; one attached to an infinitive in RV becomes e.
    private static void AttachedPronoun(Env e)
    {
        e.Ket = e.C;
        if (e.AmongB(Pronouns) is null) return;
        e.Bra = e.C;
        string? host = e.AmongB(PronounHosts);
        if (host is null || !e.RV) return;
        if (host is "ando" or "endo") e.Delete();
        else e.SliceFrom("e");
    }

    private static bool StandardSuffix(Env e)
    {
        e.Ket = e.C;
        string? s = e.AmongB(StandardSuffixes);
        if (s is null) return false;
        e.Bra = e.C;
        switch (s)
        {
            case "azione" or "azioni" or "atore" or "atori":
            {
                if (!e.R2) return false;
                e.Delete();
                int m = e.L - e.C;
                e.Ket = e.C;
                if (e.EqB("ic")) { e.Bra = e.C; if (e.R2) { e.Delete(); return true; } }
                e.C = e.L - m;
                return true;
            }

            case "logia" or "logie":
                if (!e.R2) return false;
                e.SliceFrom("log");
                return true;

            case "uzione" or "uzioni" or "usione" or "usioni":
                if (!e.R2) return false;
                e.SliceFrom("u");
                return true;

            case "enza" or "enze":
                if (!e.R2) return false;
                e.SliceFrom("ente");
                return true;

            case "amento" or "amenti" or "imento" or "imenti":
                if (!e.RV) return false;
                e.Delete();
                return true;

            case "amente":
            {
                if (!e.R1) return false;
                e.Delete();
                int m = e.L - e.C;
                bool ok = false;
                e.Ket = e.C;
                string? t = e.AmongB(AfterAmente);
                if (t is not null)
                {
                    e.Bra = e.C;
                    if (e.R2)
                    {
                        e.Delete();
                        ok = true;
                        if (t == "iv")
                        {
                            e.Ket = e.C;
                            ok = false;
                            if (e.EqB("at")) { e.Bra = e.C; if (e.R2) { e.Delete(); ok = true; } }
                        }
                    }
                }
                if (!ok) e.C = e.L - m;
                return true;
            }

            case "ità":
            {
                if (!e.R2) return false;
                e.Delete();
                int m = e.L - e.C;
                e.Ket = e.C;
                if (e.AmongB(AfterIta) is not null) { e.Bra = e.C; if (e.R2) { e.Delete(); return true; } }
                e.C = e.L - m;
                return true;
            }

            case "ivo" or "ivi" or "iva" or "ive":
            {
                if (!e.R2) return false;
                e.Delete();
                // try ( ['at'] R2 delete ['ic'] R2 delete ): a failure part way keeps what was deleted.
                int m = e.L - e.C;
                bool ok = false;
                e.Ket = e.C;
                if (e.EqB("at"))
                {
                    e.Bra = e.C;
                    if (e.R2)
                    {
                        e.Delete();
                        e.Ket = e.C;
                        if (e.EqB("ic")) { e.Bra = e.C; if (e.R2) { e.Delete(); ok = true; } }
                    }
                }
                if (!ok) e.C = e.L - m;
                return true;
            }

            default: // the plain suffixes, deleted in R2
                if (!e.R2) return false;
                e.Delete();
                return true;
        }
    }

    private static bool VerbSuffix(Env e)
    {
        if (e.C < e.PV) return false;
        int lb = e.Lb;
        e.Lb = e.PV;
        bool ok = false;
        e.Ket = e.C;
        if (e.AmongB(VerbSuffixes) is not null)
        {
            e.Bra = e.C;
            e.Delete();
            ok = true;
        }
        e.Lb = lb;
        return ok;
    }

    // A final a, e, i or o in RV goes, then an i before it in RV; ch and gh lose the h in RV.
    private static void VowelSuffix(Env e)
    {
        int m = e.L - e.C;
        bool ok = false;
        e.Ket = e.C;
        if (e.InGB(Aeio))
        {
            e.Bra = e.C;
            if (e.RV)
            {
                e.Delete();
                e.Ket = e.C;
                if (e.EqB("i")) { e.Bra = e.C; if (e.RV) { e.Delete(); ok = true; } }
            }
        }
        if (!ok) e.C = e.L - m;

        m = e.L - e.C;
        e.Ket = e.C;
        if (e.EqB("h"))
        {
            e.Bra = e.C;
            if (e.InGB(Cg) && e.RV) e.Delete();
        }
        e.C = e.L - m;
    }

    /// <summary>The working state of one call: the word, the cursor, the limits, the slice and the regions.</summary>
    private sealed class Env(string word)
    {
        public readonly StringBuilder S = new(word);
        public int C;
        public int L = word.Length;
        public int Lb;
        public int Bra;
        public int Ket;
        public int PV;
        public int P1;
        public int P2;

        public bool RV => PV <= C;
        public bool R1 => P1 <= C;
        public bool R2 => P2 <= C;

        public bool Next()
        {
            if (C >= L) return false;
            C++;
            return true;
        }

        public bool InG(string g)
        {
            if (C >= L || g.IndexOf(S[C]) < 0) return false;
            C++;
            return true;
        }

        public bool OutG(string g)
        {
            if (C >= L || g.IndexOf(S[C]) >= 0) return false;
            C++;
            return true;
        }

        public bool InGB(string g)
        {
            if (C <= Lb || g.IndexOf(S[C - 1]) < 0) return false;
            C--;
            return true;
        }

        public bool GoPast(string g)
        {
            while (C < L)
            {
                if (g.IndexOf(S[C++]) >= 0) return true;
            }
            return false;
        }

        public bool GoPastNon(string g)
        {
            while (C < L)
            {
                if (g.IndexOf(S[C++]) < 0) return true;
            }
            return false;
        }

        // Moves forward until the step succeeds, leaving the cursor where it was tried.
        public bool GoTo(Func<Env, bool> step)
        {
            while (true)
            {
                int c = C;
                if (step(this)) { C = c; return true; }
                C = c;
                if (C >= L) return false;
                C++;
            }
        }

        public bool Eq(string s)
        {
            if (L - C < s.Length || !Matches(C, s)) return false;
            C += s.Length;
            return true;
        }

        public bool EqB(string s)
        {
            if (C - Lb < s.Length || !Matches(C - s.Length, s)) return false;
            C -= s.Length;
            return true;
        }

        // The longest string in the list starting at the cursor, which moves past it.
        public string? Among(string[] list)
        {
            string? best = null;
            foreach (string s in list)
            {
                if ((best is null || s.Length > best.Length) && L - C >= s.Length && Matches(C, s)) best = s;
            }
            if (best is not null) C += best.Length;
            return best;
        }

        // The longest string in the list ending at the cursor, which moves before it.
        public string? AmongB(string[] list)
        {
            string? best = null;
            foreach (string s in list)
            {
                if ((best is null || s.Length > best.Length) && C - Lb >= s.Length && Matches(C - s.Length, s)) best = s;
            }
            if (best is not null) C -= best.Length;
            return best;
        }

        public void SliceFrom(string s)
        {
            int adjustment = s.Length - (Ket - Bra);
            S.Remove(Bra, Ket - Bra).Insert(Bra, s);
            L += adjustment;
            if (C >= Ket) C += adjustment;
            else if (C > Bra) C = Bra;
            Ket = Bra + s.Length;
        }

        public void Delete() => SliceFrom("");

        private bool Matches(int at, string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (S[at + i] != s[i]) return false;
            }
            return true;
        }
    }
}
