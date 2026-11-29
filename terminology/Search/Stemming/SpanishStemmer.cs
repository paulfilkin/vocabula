using System.Text;

namespace Vocabula.Terminology.Search.Stemming;

/// <summary>The Snowball Spanish stemmer (snowballstem.org, 3.2.0), written from its algorithm.</summary>
internal sealed class SpanishStemmer : Stemmer
{
    private const string V = "aeiouáéíóúü";

    private static readonly string[] Pronouns =
        ["me", "se", "sela", "selo", "selas", "selos", "la", "le", "lo", "las", "les", "los", "nos"];

    private static readonly string[] PronounHosts =
        ["iéndo", "ándo", "ár", "ér", "ír", "ando", "iendo", "ar", "er", "ir", "yendo"];

    private static readonly string[] StandardSuffixes =
    [
        "anza", "anzas", "ico", "ica", "icos", "icas", "ismo", "ismos", "able", "ables", "ible", "ibles",
        "ista", "istas", "oso", "osa", "osos", "osas", "amiento", "amientos", "imiento", "imientos",
        "adora", "ador", "ación", "adoras", "adores", "aciones", "ante", "antes", "ancia", "ancias", "acion",
        "logía", "logías",
        "ución", "uciones", "ucion",
        "encia", "encias",
        "amente",
        "mente",
        "idad", "idades",
        "iva", "ivo", "ivas", "ivos",
    ];

    private static readonly string[] AfterAmente = ["iv", "os", "ic", "ad"];
    private static readonly string[] AfterMente = ["ante", "able", "ible"];
    private static readonly string[] AfterIdad = ["abil", "ic", "iv"];

    private static readonly string[] YVerbSuffixes =
        ["ya", "ye", "yan", "yen", "yeron", "yendo", "yo", "yó", "yas", "yes", "yais", "yamos"];

    private static readonly string[] VerbSuffixes =
    [
        "en", "es", "éis", "emos",

        "arían", "arías", "arán", "arás", "aríais", "aría", "aréis", "aríamos", "aremos", "ará", "aré",
        "erían", "erías", "erán", "erás", "eríais", "ería", "eréis", "eríamos", "eremos", "erá", "eré",
        "irían", "irías", "irán", "irás", "iríais", "iría", "iréis", "iríamos", "iremos", "irá", "iré",
        "aba", "ada", "ida", "ía", "ara", "iera", "ad", "ed",
        "id", "ase", "iese", "aste", "iste", "an", "aban", "ían",
        "aran", "ieran", "asen", "iesen", "aron", "ieron", "ado",
        "ido", "ando", "iendo", "ió", "ar", "er", "ir", "as",
        "abas", "adas", "idas", "ías", "aras", "ieras", "ases",
        "ieses", "ís", "áis", "abais", "íais", "arais",
        "ierais", "aseis", "ieseis", "asteis", "isteis", "ados",
        "idos", "amos", "ábamos", "íamos", "imos",
        "áramos", "iéramos", "iésemos", "ásemos",
    ];

    private static readonly string[] ResidualSuffixes = ["os", "a", "o", "á", "í", "ó", "e", "é"];

    public override string Stem(string word)
    {
        var e = new Env(word);
        MarkRegions(e);

        // Backwards from the end of the word.
        e.Lb = 0;
        e.C = e.L;
        AttachedPronoun(e);
        e.C = e.L;
        if (!StandardSuffix(e))
        {
            e.C = e.L;
            if (!YVerbSuffix(e))
            {
                e.C = e.L;
                VerbSuffix(e);
            }
        }
        e.C = e.L;
        ResidualSuffix(e);

        // Postlude: the acute accents go.
        for (int i = 0; i < e.S.Length; i++)
        {
            e.S[i] = e.S[i] switch
            {
                'á' => 'a',
                'é' => 'e',
                'í' => 'i',
                'ó' => 'o',
                'ú' => 'u',
                char c => c,
            };
        }
        return e.S.ToString();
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

    // A pronoun attached to a gerund or infinitive in RV goes, and the verb's accent with it.
    private static void AttachedPronoun(Env e)
    {
        e.Ket = e.C;
        if (e.AmongB(Pronouns) is null) return;
        e.Bra = e.C;
        string? host = e.AmongB(PronounHosts);
        if (host is null || !e.RV) return;
        switch (host)
        {
            case "iéndo": e.Bra = e.C; e.SliceFrom("iendo"); break;
            case "ándo": e.Bra = e.C; e.SliceFrom("ando"); break;
            case "ár": e.Bra = e.C; e.SliceFrom("ar"); break;
            case "ér": e.Bra = e.C; e.SliceFrom("er"); break;
            case "ír": e.Bra = e.C; e.SliceFrom("ir"); break;
            case "yendo":
                if (e.EqB("u")) e.Delete();
                break;
            default: // ando, iendo, ar, er, ir
                e.Delete();
                break;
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
            case "adora" or "ador" or "ación" or "adoras" or "adores" or "aciones"
                or "ante" or "antes" or "ancia" or "ancias" or "acion":
            {
                if (!e.R2) return false;
                e.Delete();
                int m = e.L - e.C;
                e.Ket = e.C;
                if (e.EqB("ic")) { e.Bra = e.C; if (e.R2) { e.Delete(); return true; } }
                e.C = e.L - m;
                return true;
            }

            case "logía" or "logías":
                if (!e.R2) return false;
                e.SliceFrom("log");
                return true;

            case "ución" or "uciones" or "ucion":
                if (!e.R2) return false;
                e.SliceFrom("u");
                return true;

            case "encia" or "encias":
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

            case "idad" or "idades":
                if (!e.R2) return false;
                e.Delete();
                DeleteFollowingInR2(e, AfterIdad);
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

    private static bool YVerbSuffix(Env e)
    {
        if (e.C < e.PV) return false;
        int lb = e.Lb;
        e.Lb = e.PV;
        e.Ket = e.C;
        string? s = e.AmongB(YVerbSuffixes);
        if (s is not null) e.Bra = e.C;
        e.Lb = lb;
        if (s is null || !e.EqB("u")) return false;
        e.Delete();
        return true;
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

        if (s is "en" or "es" or "éis" or "emos")
        {
            // A u after g goes too (the u is only there to keep the g hard).
            int m = e.L - e.C;
            bool gu = false;
            if (e.EqB("u"))
            {
                int m2 = e.L - e.C;
                gu = e.EqB("g");
                e.C = e.L - m2;
            }
            if (!gu) e.C = e.L - m;
            e.Bra = e.C;
        }
        e.Delete();
        return true;
    }

    private static void ResidualSuffix(Env e)
    {
        e.Ket = e.C;
        string? s = e.AmongB(ResidualSuffixes);
        if (s is null) return;
        e.Bra = e.C;
        if (!e.RV) return;
        e.Delete();
        if (s is not ("e" or "é")) return;

        int m = e.L - e.C;
        e.Ket = e.C;
        if (e.EqB("u"))
        {
            e.Bra = e.C;
            int m2 = e.L - e.C;
            if (e.EqB("g"))
            {
                e.C = e.L - m2;
                if (e.RV) { e.Delete(); return; }
            }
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
