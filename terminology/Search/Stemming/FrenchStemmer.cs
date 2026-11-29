using System.Text;

namespace Vocabula.Terminology.Search.Stemming;

/// <summary>The Snowball French stemmer (snowballstem.org, 3.2.0), written from its algorithm.</summary>
internal sealed class FrenchStemmer : Stemmer
{
    private const string V = "aeiouyâàëéêèïîôûù";
    private const string OuxEnding = "bhjlnp";
    private const string ElisionChar = "cdjlmnstz";
    private const string KeepWithS = "aiouès";

    private static readonly string[] Exceptions = ["par", "col", "tap", "ni"];

    private static readonly string[] PostludeMarks = ["I", "U", "Y", "He", "Hi", "H", ""];

    private static readonly string[] StandardSuffixes =
    [
        "ance", "iqUe", "isme", "able", "iste", "eux", "ances", "iqUes", "ismes", "ables", "istes",
        "atrice", "ateur", "ation", "atrices", "ateurs", "ations",
        "logie", "logies",
        "usion", "ution", "usions", "utions",
        "ence", "ences",
        "ement", "ements",
        "ité", "ités",
        "if", "ive", "ifs", "ives",
        "eaux", "aux", "oux", "euse", "euses",
        "issement", "issements",
        "amment", "emment", "ment", "ments",
    ];

    private static readonly string[] AfterEment = ["iv", "eus", "abl", "iqU", "ièr", "Ièr"];
    private static readonly string[] AfterIte = ["abil", "ic", "iv"];

    private static readonly string[] IVerbSuffixes =
    [
        "îmes", "ît", "îtes", "i", "ie", "ies", "ir", "ira", "irai",
        "iraIent", "irais", "irait", "iras", "irent", "irez", "iriez",
        "irions", "irons", "iront", "is", "issaIent", "issais", "issait",
        "issant", "issante", "issantes", "issants", "isse", "issent", "isses",
        "issez", "issiez", "issions", "issons", "it",
    ];

    private static readonly string[] VerbSuffixes =
    [
        "ions",
        "é", "ée", "ées", "és", "èrent", "er", "era", "erai",
        "eraIent", "erais", "erait", "eras", "erez", "eriez", "erions",
        "erons", "eront", "ez", "iez",
        "âmes", "ât", "âtes", "a", "ai", "aIent", "ait", "ant",
        "ante", "antes", "ants", "as", "asse", "assent", "asses", "assiez",
        "assions",
        "ais", "aise", "aises",
        "eais",
    ];

    private static readonly string[] AisExceptions = ["al", "auv", "épl"];

    private static readonly string[] ResidualSuffixes = ["ion", "ier", "ière", "Ier", "Ière", "e"];

    private static readonly string[] Doubles = ["enn", "onn", "ett", "ell", "eill"];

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
        bool removed = StandardSuffix(e);
        if (!removed) { e.C = e.L; removed = IVerbSuffix(e); }
        if (!removed) { e.C = e.L; removed = VerbSuffix(e); }
        e.C = e.L;
        if (removed)
        {
            // A final Y goes back to i, a final ç to c.
            e.Ket = e.C;
            if (e.EqB("Y")) { e.Bra = e.C; e.SliceFrom("i"); }
            else if (e.EqB("ç")) { e.Bra = e.C; e.SliceFrom("c"); }
        }
        else
        {
            ResidualSuffix(e);
        }
        e.C = e.L;
        UnDouble(e);
        e.C = e.L;
        UnAccent(e);

        e.C = 0;
        Postlude(e);
        return e.S.ToString();
    }

    // An elided article or pronoun at the start (l', qu') goes, unless nothing follows it.
    private static void Elisions(Env e)
    {
        e.Bra = e.C;
        if (!e.InG(ElisionChar) && !e.Eq("qu")) return;
        if (!e.Eq("'")) return;
        e.Ket = e.C;
        if (e.C >= e.L) return;
        e.Delete();
    }

    // Marks u, i and y that act as consonants with capitals, and ë and ï as He and Hi.
    private static void Prelude(Env e)
    {
        while (e.GoTo(PreludeStep)) { }
    }

    private static bool PreludeStep(Env e)
    {
        int c = e.C;
        if (e.InG(V))
        {
            e.Bra = e.C;
            int c2 = e.C;
            if (e.Eq("u")) { e.Ket = e.C; if (e.InG(V)) { e.SliceFrom("U"); return true; } }
            e.C = c2;
            if (e.Eq("i")) { e.Ket = e.C; if (e.InG(V)) { e.SliceFrom("I"); return true; } }
            e.C = c2;
            if (e.Eq("y")) { e.Ket = e.C; e.SliceFrom("Y"); return true; }
        }
        e.C = c;
        e.Bra = c;
        if (e.Eq("ë")) { e.Ket = e.C; e.SliceFrom("He"); return true; }
        e.C = c;
        if (e.Eq("ï")) { e.Ket = e.C; e.SliceFrom("Hi"); return true; }
        e.C = c;
        if (e.Eq("y")) { e.Ket = e.C; if (e.InG(V)) { e.SliceFrom("Y"); return true; } }
        e.C = c;
        if (e.Eq("q")) { e.Bra = e.C; if (e.Eq("u")) { e.Ket = e.C; e.SliceFrom("U"); return true; } }
        e.C = c;
        return false;
    }

    private static void MarkRegions(Env e)
    {
        e.PV = e.P1 = e.P2 = e.L;
        int c = e.C;

        bool ok = e.InG(V) && e.InG(V) && e.Next();
        if (!ok)
        {
            e.C = c;
            string? m = e.Among(Exceptions);
            ok = m is not null && (m != "ni" || e.InG(V));
        }
        if (!ok)
        {
            e.C = c;
            ok = e.Next() && e.GoPast(V);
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

    private static void Postlude(Env e)
    {
        while (true)
        {
            e.Bra = e.C;
            string? m = e.Among(PostludeMarks);
            if (m is null) return;
            e.Ket = e.C;
            switch (m)
            {
                case "I": e.SliceFrom("i"); break;
                case "U": e.SliceFrom("u"); break;
                case "Y": e.SliceFrom("y"); break;
                case "He": e.SliceFrom("ë"); break;
                case "Hi": e.SliceFrom("ï"); break;
                case "H": e.Delete(); break;
                default:
                    if (!e.Next()) return;
                    break;
            }
        }
    }

    private static bool StandardSuffix(Env e)
    {
        e.Ket = e.C;
        string? s = e.AmongB(StandardSuffixes);
        if (s is null) return false;
        e.Bra = e.C;
        switch (s)
        {
            case "ance" or "iqUe" or "isme" or "able" or "iste" or "eux"
                or "ances" or "iqUes" or "ismes" or "ables" or "istes":
                if (!e.R2) return false;
                e.Delete();
                return true;

            case "atrice" or "ateur" or "ation" or "atrices" or "ateurs" or "ations":
            {
                if (!e.R2) return false;
                e.Delete();
                int m = e.L - e.C;
                e.Ket = e.C;
                if (e.EqB("ic"))
                {
                    e.Bra = e.C;
                    if (e.R2) e.Delete();
                    else e.SliceFrom("iqU");
                }
                else
                {
                    e.C = e.L - m;
                }
                return true;
            }

            case "logie" or "logies":
                if (!e.R2) return false;
                e.SliceFrom("log");
                return true;

            case "usion" or "ution" or "usions" or "utions":
                if (!e.R2) return false;
                e.SliceFrom("u");
                return true;

            case "ence" or "ences":
                if (!e.R2) return false;
                e.SliceFrom("ent");
                return true;

            case "ement" or "ements":
            {
                if (!e.RV) return false;
                e.Delete();
                int m = e.L - e.C;
                if (!AfterEmentStep(e)) e.C = e.L - m;
                return true;
            }

            case "ité" or "ités":
            {
                if (!e.R2) return false;
                e.Delete();
                int m = e.L - e.C;
                e.Ket = e.C;
                string? t = e.AmongB(AfterIte);
                bool ok = false;
                if (t is not null)
                {
                    e.Bra = e.C;
                    switch (t)
                    {
                        case "abil":
                            if (e.R2) e.Delete(); else e.SliceFrom("abl");
                            ok = true;
                            break;
                        case "ic":
                            if (e.R2) e.Delete(); else e.SliceFrom("iqU");
                            ok = true;
                            break;
                        default:
                            if (e.R2) { e.Delete(); ok = true; }
                            break;
                    }
                }
                if (!ok) e.C = e.L - m;
                return true;
            }

            case "if" or "ive" or "ifs" or "ives":
            {
                if (!e.R2) return false;
                e.Delete();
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
                        if (e.EqB("ic"))
                        {
                            e.Bra = e.C;
                            if (e.R2) e.Delete(); else e.SliceFrom("iqU");
                            ok = true;
                        }
                    }
                }
                if (!ok) e.C = e.L - m;
                return true;
            }

            case "eaux":
                e.SliceFrom("eau");
                return true;

            case "aux":
                if (!e.R1) return false;
                e.SliceFrom("al");
                return true;

            case "oux":
                if (!e.InGB(OuxEnding)) return false;
                e.SliceFrom("ou");
                return true;

            case "euse" or "euses":
                if (e.R2) { e.Delete(); return true; }
                if (!e.R1) return false;
                e.SliceFrom("eux");
                return true;

            case "issement" or "issements":
                if (!e.R1 || !e.OutGB(V)) return false;
                e.Delete();
                return true;

            // These change the word and then fail on purpose, so that the verb suffixes are tried next.
            case "amment":
                if (e.RV) e.SliceFrom("ant");
                return false;

            case "emment":
                if (e.RV) e.SliceFrom("ent");
                return false;

            default: // ment, ments
            {
                int m = e.L - e.C;
                bool vowelInRv = e.InGB(V) && e.RV;
                e.C = e.L - m;
                if (vowelInRv) e.Delete();
                return false;
            }
        }
    }

    // The try after -ement: true when it succeeded, so the caller knows whether to put the cursor back.
    private static bool AfterEmentStep(Env e)
    {
        e.Ket = e.C;
        string? t = e.AmongB(AfterEment);
        if (t is null) return false;
        e.Bra = e.C;
        switch (t)
        {
            case "iv":
                if (!e.R2) return false;
                e.Delete();
                e.Ket = e.C;
                if (!e.EqB("at")) return false;
                e.Bra = e.C;
                if (!e.R2) return false;
                e.Delete();
                return true;
            case "eus":
                if (e.R2) { e.Delete(); return true; }
                if (!e.R1) return false;
                e.SliceFrom("eux");
                return true;
            case "abl" or "iqU":
                if (!e.R2) return false;
                e.Delete();
                return true;
            default: // ièr, Ièr
                if (!e.RV) return false;
                e.SliceFrom("i");
                return true;
        }
    }

    private static bool IVerbSuffix(Env e)
    {
        if (e.C < e.PV) return false;
        int lb = e.Lb;
        e.Lb = e.PV;
        bool ok = false;
        e.Ket = e.C;
        if (e.AmongB(IVerbSuffixes) is not null)
        {
            e.Bra = e.C;
            int m = e.L - e.C;
            if (!e.EqB("H"))
            {
                e.C = e.L - m;
                if (e.OutGB(V)) { e.Delete(); ok = true; }
            }
        }
        e.Lb = lb;
        return ok;
    }

    private static bool VerbSuffix(Env e)
    {
        if (e.C < e.PV) return false;
        int lb = e.Lb;
        e.Lb = e.PV;
        e.Ket = e.C;
        string? s = e.AmongB(VerbSuffixes);
        if (s is not null) e.Bra = e.C;
        e.Lb = lb;
        if (s is null) return false;

        switch (s)
        {
            case "ions":
                if (!e.R2) return false;
                e.Delete();
                return true;

            case "âmes" or "ât" or "âtes" or "a" or "ai" or "aIent" or "ait" or "ant"
                or "ante" or "antes" or "ants" or "as" or "asse" or "assent" or "asses" or "assiez"
                or "assions":
            {
                // A preceding e in RV goes too.
                int m = e.L - e.C;
                if (e.EqB("e") && e.RV) e.Bra = e.C;
                else e.C = e.L - m;
                e.Delete();
                return true;
            }

            case "ais" or "aise" or "aises":
            {
                int m = e.L - e.C;
                string? t = e.AmongB(AisExceptions);
                bool exception = t switch
                {
                    null => false,
                    "al" => e.PrevB() && e.C == e.Lb,
                    _ => true,
                };
                e.C = e.L - m;
                if (exception) return false;
                e.Delete();
                return true;
            }

            default:
                e.Delete();
                return true;
        }
    }

    private static void ResidualSuffix(Env e)
    {
        int m = e.L - e.C;
        e.Ket = e.C;
        bool ok = false;
        if (e.EqB("s"))
        {
            e.Bra = e.C;
            int m2 = e.L - e.C;
            bool t = e.EqB("Hi");
            if (!t) { e.C = e.L - m2; t = e.OutGB(KeepWithS); }
            e.C = e.L - m2;
            if (t) { e.Delete(); ok = true; }
        }
        if (!ok) e.C = e.L - m;

        if (e.C < e.PV) return;
        int lb = e.Lb;
        e.Lb = e.PV;
        e.Ket = e.C;
        string? s = e.AmongB(ResidualSuffixes);
        if (s is not null)
        {
            e.Bra = e.C;
            switch (s)
            {
                case "ion":
                    if (e.R2 && (e.EqB("s") || e.EqB("t"))) e.Delete();
                    break;
                case "e":
                    e.Delete();
                    break;
                default: // ier, ière, Ier, Ière
                    e.SliceFrom("i");
                    break;
            }
        }
        e.Lb = lb;
    }

    // -enn, -onn, -ett, -ell and -eill lose their last letter.
    private static void UnDouble(Env e)
    {
        int m = e.L - e.C;
        if (e.AmongB(Doubles) is null) return;
        e.C = e.L - m;
        e.Ket = e.C;
        if (!e.PrevB()) return;
        e.Bra = e.C;
        e.Delete();
    }

    // é or è before one or more final non-vowels becomes e.
    private static void UnAccent(Env e)
    {
        int n = 0;
        while (e.OutGB(V)) n++;
        if (n < 1) return;
        e.Ket = e.C;
        if (e.EqB("é") || e.EqB("è"))
        {
            e.Bra = e.C;
            e.SliceFrom("e");
        }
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

        public bool PrevB()
        {
            if (C <= Lb) return false;
            C--;
            return true;
        }

        public bool InG(string g)
        {
            if (C >= L || g.IndexOf(S[C]) < 0) return false;
            C++;
            return true;
        }

        public bool InGB(string g)
        {
            if (C <= Lb || g.IndexOf(S[C - 1]) < 0) return false;
            C--;
            return true;
        }

        public bool OutGB(string g)
        {
            if (C <= Lb || g.IndexOf(S[C - 1]) >= 0) return false;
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
