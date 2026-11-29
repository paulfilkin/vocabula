using System.Globalization;
using System.Text;

namespace Vocabula.Terminology.Search;

/// <summary>A part of a text: where it starts and how long it is, in the text's own characters.</summary>
public readonly record struct TextSpan(int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>A text folded for matching, with each folded character's place in the text it came from.</summary>
public sealed class FoldedText
{
    private readonly int[] _start, _end;

    internal FoldedText(string text, int[] start, int[] end)
    {
        Text = text;
        _start = start;
        _end = end;
    }

    public string Text { get; }

    /// <summary>The part of the original text that folded characters <paramref name="start"/> to
    /// <paramref name="start"/> + <paramref name="length"/> came from.</summary>
    public TextSpan Original(int start, int length)
    {
        if (length <= 0 || Text.Length == 0) return new TextSpan(0, 0);
        var from = _start[start];
        return new TextSpan(from, _end[start + length - 1] - from);
    }

    /// <summary>The whole folded text's part of the original.</summary>
    public TextSpan Whole => Original(0, Text.Length);
}

/// <summary>
/// Folds terms and searched text so that the ways a term can be typed meet (#64): case by the language's rules,
/// accents (unless they are to count), <c>ß</c> and <c>ẞ</c> as <c>ss</c>, the ligatures <c>æ</c>, <c>œ</c> and those
/// Unicode decomposes (<c>ﬁ</c>, <c>ĳ</c>), full- and half-width forms (NFKC), every dash as a hyphen, every space as
/// one space and curly apostrophes as straight.  The compact form also leaves out spaces and hyphens, so
/// <c>e-mail</c>, <c>email</c> and <c>e mail</c> are the same.
/// </summary>
public static class TermKey
{
    public static FoldedText Fold(string text, CultureInfo culture, bool matchAccents, bool compact)
    {
        var sb = new StringBuilder(text.Length);
        var starts = new List<int>(text.Length);
        var ends = new List<int>(text.Length);
        var turkic = culture.TwoLetterISOLanguageName is "tr" or "az";
        // Accents are left out only after a letter of the Latin, Greek or Cyrillic scripts.
        var lastBase = '\0';

        void Emit(char c, int from, int to)
        {
            if (c == ' ')
            {
                // One space for any run, none at the start, and none at all in the compact form.
                if (compact || sb.Length == 0) return;
                if (sb[^1] == ' ') { ends[^1] = to; return; }
            }
            if (c == '-' && compact) return;
            sb.Append(c);
            starts.Add(from);
            ends.Add(to);
        }

        for (var i = 0; i < text.Length;)
        {
            var length = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
            var from = i;
            var to = i + length;
            i = to;
            var c = text[from];

            // The common case quickly: ASCII letters and digits.
            if (length == 1 && c < 0x80)
            {
                if (c is >= 'A' and <= 'Z') c = turkic && c == 'I' ? 'ı' : (char)(c + 32);
                if (char.IsWhiteSpace(c)) c = ' ';
                Emit(c, from, to);
                lastBase = c;
                continue;
            }
            if (c == '­') continue; // a soft hyphen is not part of the term
            if (length == 1 && char.IsWhiteSpace(c)) { Emit(' ', from, to); continue; }
            if (length == 1 && CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.DashPunctuation) { Emit('-', from, to); continue; }
            if (c is '‘' or '’' or 'ʼ' or '′') { Emit('\'', from, to); continue; }

            var piece = text.Substring(from, length).Normalize(NormalizationForm.FormKC);
            piece = culture.TextInfo.ToLower(piece);
            var keepBreve = piece == "й"; // a letter of its own in Russian, not и with an accent
            if (!matchAccents && !keepBreve) piece = piece.Normalize(NormalizationForm.FormD);
            foreach (var ch in piece)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark && !matchAccents && lastBase is > '\0' and < '԰')
                    continue;
                switch (ch)
                {
                    case 'ß': Emit('s', from, to); Emit('s', from, to); break;
                    case 'æ': Emit('a', from, to); Emit('e', from, to); break;
                    case 'œ': Emit('o', from, to); Emit('e', from, to); break;
                    default:
                        var e = char.IsWhiteSpace(ch) ? ' ' : CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.DashPunctuation ? '-' : ch;
                        Emit(e, from, to);
                        break;
                }
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) lastBase = ch;
            }
        }
        // No space at the end.
        if (sb.Length > 0 && sb[^1] == ' ')
        {
            sb.Length--;
            starts.RemoveAt(starts.Count - 1);
            ends.RemoveAt(ends.Count - 1);
        }
        if (matchAccents)
        {
            // With accents kept, a letter typed decomposed and one typed composed must still meet: compose, keeping
            // the map by giving each composed character the span of the characters it came from.
            var composed = sb.ToString().Normalize(NormalizationForm.FormC);
            if (composed.Length != sb.Length) return Recompose(sb.ToString(), starts, ends);
        }
        return new FoldedText(sb.ToString(), starts.ToArray(), ends.ToArray());
    }

    private static FoldedText Recompose(string text, List<int> starts, List<int> ends)
    {
        var sb = new StringBuilder(text.Length);
        var s = new List<int>();
        var e = new List<int>();
        var i = 0;
        while (i < text.Length)
        {
            // A base character and the marks after it compose as one cluster.
            var j = i + 1;
            while (j < text.Length && CharUnicodeInfo.GetUnicodeCategory(text[j]) == UnicodeCategory.NonSpacingMark) j++;
            var cluster = text[i..j].Normalize(NormalizationForm.FormC);
            foreach (var ch in cluster)
            {
                sb.Append(ch);
                s.Add(starts[i]);
                e.Add(ends[j - 1]);
            }
            i = j;
        }
        return new FoldedText(sb.ToString(), s.ToArray(), e.ToArray());
    }

    /// <summary>The words of a text: runs of letters, digits and marks, as spans of the text.</summary>
    public static List<TextSpan> Words(string text)
    {
        var words = new List<TextSpan>();
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var inWord = i < text.Length && IsWordChar(text, i);
            if (inWord && start < 0) start = i;
            else if (!inWord && start >= 0)
            {
                words.Add(new TextSpan(start, i - start));
                start = -1;
            }
        }
        return words;
    }

    private static bool IsWordChar(string text, int i)
    {
        var c = text[i];
        if (char.IsSurrogate(c)) return char.IsLetterOrDigit(text, char.IsHighSurrogate(c) || i == 0 ? i : i - 1);
        if (char.IsLetterOrDigit(c)) return true;
        var cat = CharUnicodeInfo.GetUnicodeCategory(c);
        return cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
    }

    /// <summary>Whether the text has letters written without spaces between words (Chinese, Japanese, Korean,
    /// Thai), which are then matched anywhere in a term.</summary>
    public static bool HasUnspacedScript(string text)
    {
        foreach (var c in text)
            if (c is >= '฀' and <= '໿' or >= '⺀' and <= '鿿' or >= '가' and <= '힯' or >= '豈' and <= '﫿' or >= 'ｦ' and <= 'ﾟ')
                return true;
        return false;
    }
}
