using System.Text.RegularExpressions;

namespace Vocabula.Ui;

/// <summary>
/// Which way a piece of text reads, from the letters in it (TDD 6.2).  No WPF, so the tests compile it in;
/// <see cref="LanguageManager"/> turns the answers into flow directions.
/// </summary>
public static class TextDirection
{
    /// <summary>Code and web addresses, which are in Latin letters whatever language the text is in.</summary>
    private static readonly Regex NotProse = new(@"```.*?(?:```|\z)|`[^`\n]+`|https?://[^\s<>()\[\]]+", RegexOptions.Compiled | RegexOptions.Singleline);

    /// <summary>A character of Hebrew, Arabic and the like, which are written from right to left.</summary>
    public static bool IsRightToLeft(char ch) =>
        ch is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF';

    /// <summary>
    /// Whether most of the letters in a text of some length (a reply, a question) are written from right to left, leaving
    /// out code and web addresses; null when it has no letters.  By its first letter, an Arabic reply that begins with an
    /// English term would read from left to right (#141).
    /// </summary>
    public static bool? MostlyRightToLeft(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        int right = 0, left = 0;
        foreach (var ch in NotProse.Replace(text, " "))
        {
            if (!char.IsLetter(ch)) continue;
            if (IsRightToLeft(ch)) right++;
            else left++;
        }
        return right + left == 0 ? null : right > left;
    }
}
