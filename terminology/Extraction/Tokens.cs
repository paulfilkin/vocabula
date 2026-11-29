using System.Globalization;

namespace Vocabula.Terminology.Extraction;

/// <summary>What a token is to candidate extraction.</summary>
internal enum TokenKind : byte
{
    /// <summary>A word, which a candidate may start or end with unless it is a stop word.</summary>
    Word,
    /// <summary>A run of hiragana in Japanese: particles and endings, allowed inside a candidate but not at its ends.</summary>
    Joiner,
}

/// <summary>A token in a segment's source text: where it is and what it is.</summary>
internal readonly record struct Token(int Start, int End, TokenKind Kind);

/// <summary>
/// Splits text into chunks of tokens for candidate extraction (#16).  A chunk is a run of tokens with nothing but
/// spaces between them, so candidates never cross punctuation or a sentence end.  A word is a run of letters, digits
/// and marks, holding a hyphen, apostrophe, full stop or slash between two such characters (<c>ink-jet</c>,
/// <c>user's</c>, <c>v2.0</c>, <c>TCP/IP</c>).  Japanese is split where the script changes: each run of kanji or of
/// katakana is a word and each run of hiragana a joiner.  In Chinese each character is a token, as Chinese text has no
/// script changes to split at.
/// </summary>
internal static class Tokens
{
    internal enum Script : byte { None, Other, Han, Hiragana, Katakana }

    public static List<List<Token>> Chunks(string text, CultureInfo culture)
    {
        var language = culture.TwoLetterISOLanguageName;
        var japanese = language == "ja";
        var chinese = language == "zh";
        var chunks = new List<List<Token>>();
        var chunk = new List<Token>();
        var i = 0;
        var gapIsSpace = true;
        while (i < text.Length)
        {
            var script = ScriptAt(text, i);
            if (script == Script.None)
            {
                if (!char.IsWhiteSpace(text[i])) gapIsSpace = false;
                i++;
                continue;
            }
            if (!gapIsSpace && chunk.Count > 0)
            {
                chunks.Add(chunk);
                chunk = [];
            }
            gapIsSpace = true;

            var start = i;
            if (script == Script.Other)
            {
                i = Step(text, i);
                while (i < text.Length)
                {
                    if (ScriptAt(text, i) == Script.Other) { i = Step(text, i); continue; }
                    // A connector between two characters of a word keeps the word whole.
                    if (text[i] is '-' or '\'' or '’' or '.' or '/' or '‐' or '‑' && i + 1 < text.Length && ScriptAt(text, i + 1) == Script.Other)
                    {
                        i = Step(text, i + 1);
                        continue;
                    }
                    break;
                }
                chunk.Add(new Token(start, i, TokenKind.Word));
            }
            else if (chinese && script == Script.Han)
            {
                i = Step(text, i);
                chunk.Add(new Token(start, i, TokenKind.Word));
            }
            else
            {
                // A run of one script.  Outside Japanese a run of kana is a word like any other.
                i = Step(text, i);
                while (i < text.Length && ScriptAt(text, i) == script) i = Step(text, i);
                chunk.Add(new Token(start, i, japanese && script == Script.Hiragana ? TokenKind.Joiner : TokenKind.Word));
            }
        }
        if (chunk.Count > 0) chunks.Add(chunk);
        return chunks;
    }

    private static int Step(string text, int i) =>
        char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? i + 2 : i + 1;

    internal static Script ScriptAt(string text, int i)
    {
        var c = text[i];
        int code = c;
        if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) code = char.ConvertToUtf32(c, text[i + 1]);
        else if (char.IsSurrogate(c)) return Script.None;

        if (code is >= 0x3040 and <= 0x309F) return Script.Hiragana;
        // Katakana, its phonetic extensions and half-width forms; the long vowel mark ー is among them.
        if (code is >= 0x30A0 and <= 0x30FF or >= 0x31F0 and <= 0x31FF or >= 0xFF66 and <= 0xFF9F)
            return code == 0x30FB ? Script.None : Script.Katakana; // ・ separates words
        if (code is >= 0x4E00 and <= 0x9FFF or >= 0x3400 and <= 0x4DBF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3134F or 0x3005)
            return Script.Han; // 々 repeats a kanji

        var category = code > 0xFFFF ? CharUnicodeInfo.GetUnicodeCategory(code) : CharUnicodeInfo.GetUnicodeCategory(c);
        return category switch
        {
            UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
                or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.DecimalDigitNumber
                or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber or UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark => Script.Other,
            _ => Script.None,
        };
    }

    /// <summary>Whether a token's text has a letter (a candidate doesn't start or end with a number alone).</summary>
    public static bool HasLetter(string token)
    {
        for (var i = 0; i < token.Length; i++)
            if (char.IsLetter(token, i)) return true;
        return false;
    }
}
