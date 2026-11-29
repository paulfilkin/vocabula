using System.Text;

namespace Vocabula.Terminology.Search.Stemming;

/// <summary>The Snowball Portuguese stemmer (snowballstem.org, 3.2.0), written from its algorithm.</summary>
internal sealed class PortugueseStemmer : Stemmer
{
    private const string V = "aeiouáéíóúâêô";

    private static readonly string[] StandardSuffixes =
    [
        "eza", "ezas", "ico", "ica", "icos", "icas", "ismo", "ismos", "ável", "ível", "ista", "istas",
        "oso", "osa", "osos", "osas", "amento", "amentos", "imento", "imentos",
        "adora", "ador", "aça~o", "adoras", "adores", "aço~es", "ante", "antes", "ância",
        "logia", "logias",
        "uça~o", "uço~es",
        "ência", "ências",
        "amente",
        "mente",
        "idade", "idades",
        "iva", "ivo", "ivas", "ivos",
        "ira", "iras",
    ];

    private static readonly string[] AfterAmente = ["iv", "os", "ic", "ad"];
    private static readonly string[] AfterMente = ["ante", "avel", "ível"];
    private static readonly string[] AfterIdade = ["abil", "ic", "iv"];

    private static readonly string[] VerbSuffixes =
    [
        "ada", "ida", "ia", "aria", "eria", "iria", "ará", "ara", "erá",
        "era", "irá", "ava", "asse", "esse", "isse", "aste", "este", "iste",
        "ei", "arei", "erei", "irei", "am", "iam", "ariam", "eriam", "iriam",
        "aram", "eram", "iram", "avam", "em", "arem", "erem", "irem", "assem",
        "essem", "issem", "ado", "ido", "ando", "endo", "indo", "ara~o",
        "era~o", "ira~o", "ar", "er", "ir", "as", "adas", "idas", "ias",
        "arias", "erias", "irias", "arás", "aras", "erás", "eras",
        "irás", "avas", "es", "ardes", "erdes", "irdes", "ares", "eres",
        "ires", "asses", "esses", "isses", "astes", "estes", "istes", "is",
        "ais", "eis", "íeis", "aríeis", "eríeis", "iríeis",
        "áreis", "areis", "éreis", "ereis", "íreis", "ireis",
        "ásseis", "ésseis", "ísseis", "áveis", "ados", "idos",
        "ámos", "amos", "íamos", "aríamos", "eríamos",
        "iríamos", "áramos", "éramos", "íramos", "ávamos",
        "emos", "aremos", "eremos", "iremos", "ássemos", "êssemos",
        "íssemos", "imos", "armos", "ermos", "irmos", "eu", "iu", "ou",
        "ira", "iras",
    ];

    private static readonly string[] ResidualSuffixes = ["os", "a", "i", "o", "á", "í", "ó"];

    private static readonly string[] ResidualForms = ["e", "é", "ê", "ç"];

    public override string Stem(string word)
    {
        // Prelude: the nasal vowels are written as a vowel and a tilde, so ã and õ count as a vowel and a consonant.
        var e = new Env(word.Replace("ã", "a~").Replace("õ", "o~"));
        MarkRegions(e);

        // Backwards from the end of the word.
        e.Lb = 0;
        e.C = e.L;
        bool removed = StandardSuffix(e);
        if (!removed) { e.C = e.L; removed = VerbSuffix(e); }
        e.C = e.L;
        if (removed)
        {
            // An i after c in RV goes too.
            e.Ket = e.C;
            if (e.EqB("i"))
            {
                e.Bra = e.C;
                int m = e.L - e.C;
                bool c = e.EqB("c");
                e.C = e.L - m;
                if (c && e.RV) e.Delete();
            }
        }
        else
        {
            ResidualSuffix(e);
        }
        e.C = e.L;
        ResidualForm(e);

        return e.S.ToString().Replace("a~", "ã").Replace("o~", "õ");
    }

    private static void MarkRegions(Env e)
    {
        e.PV = e.P1 = e.P2 = e.L;
        int c = e.C;

        // RV: after the next vowel when the second letter is a consonant, after the next consonant when the first
        // two letters are vowels, otherwise after the third letter.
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

    private static bool StandardSuffix(Env e)
    {
        e.Ket = e.C;
        string? s = e.AmongB(StandardSuffixes);
        if (s is null) return false;
        e.Bra = e.C;
        switch (s)
        {
            case "logia" or "logias":
                if (!e.R2) return false;
                e.SliceFrom("log");
                return true;

            case "uça~o" or "uço~es":
                if (!e.R2) return false;
                e.SliceFrom("u");
                return true;

            case "ência" or "ências":
                if (!e.R2) return false;
                e.SliceFrom("ente");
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

            case "mente":
                if (!e.R2) return false;
                e.Delete();
                DeleteFollowingInR2(e, AfterMente);
                return true;

            case "idade" or "idades":
                if (!e.R2) return false;
                e.Delete();
                DeleteFollowingInR2(e, AfterIdade);
                return true;

            case "iva" or "ivo" or "ivas" or "ivos":
            {
                if (!e.R2) return false;
                e.Delete();
                int m = e.L - e.C;
                e.Ket = e.C;
                if (e.EqB("at")) { e.Bra = e.C; if (e.R2) { e.Delete(); return true; } }
                e.C = e.L - m;
                return true;
            }

            case "ira" or "iras":
                // -eira and -eiras in RV become -eir; they are usually not verb endings.
                if (!e.RV || !e.EqB("e")) return false;
                e.SliceFrom("ir");
                return true;

            default: // the plain suffixes, deleted in R2
                if (!e.R2) return false;
                e.Delete();
                return true;
        }
    }

    // try ( [substring] among ( ... (R2 delete) ) )
    private static void DeleteFollowingInR2(Env e, string[] list)
    {
        int m = e.L - e.C;
        e.Ket = e.C;
        if (e.AmongB(list) is not null)
        {
            e.Bra = e.C;
            if (e.R2) { e.Delete(); return; }
        }
        e.C = e.L - m;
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

    private static void ResidualSuffix(Env e)
    {
        e.Ket = e.C;
        if (e.AmongB(ResidualSuffixes) is null) return;
        e.Bra = e.C;
        if (e.RV) e.Delete();
    }

    // A final e in RV goes, and a u after g or an i after c before it, in RV; a final ç becomes c.
    private static void ResidualForm(Env e)
    {
        e.Ket = e.C;
        string? s = e.AmongB(ResidualForms);
        if (s is null) return;
        e.Bra = e.C;
        if (s == "ç")
        {
            e.SliceFrom("c");
            return;
        }
        if (!e.RV) return;
        e.Delete();

        e.Ket = e.C;
        int m = e.L - e.C;
        bool ok = false;
        if (e.EqB("u"))
        {
            e.Bra = e.C;
            int m2 = e.L - e.C;
            ok = e.EqB("g");
            e.C = e.L - m2;
        }
        if (!ok)
        {
            e.C = e.L - m;
            if (e.EqB("i"))
            {
                e.Bra = e.C;
                int m2 = e.L - e.C;
                ok = e.EqB("c");
                e.C = e.L - m2;
            }
        }
        if (ok && e.RV) e.Delete();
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

        public bool EqB(string s)
        {
            if (C - Lb < s.Length || !Matches(C - s.Length, s)) return false;
            C -= s.Length;
            return true;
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
