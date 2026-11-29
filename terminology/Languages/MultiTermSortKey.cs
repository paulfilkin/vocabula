using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Vocabula.Terminology.Languages;

/// <summary>
/// The sort key .sdltb files keep for each term (<c>I_&lt;index&gt;.sortterm</c>): Windows' sort key for the term in its
/// language, plus one 0 byte.  Case is ignored unless the termbase is case-sensitive, and spaces and symbols count unless
/// it ignores non-letters (the definition's two sort options).  Research: SDLTB_Mechanics_TermDesk.md, "Index keys".  Keys
/// depend on Windows' sorting tables, so keys made on another Windows version can differ: those for Chinese and Japanese,
/// and the weights of apostrophes and hyphens, have changed since MultiTerm's sample termbases were made.
/// </summary>
public static class MultiTermSortKey
{
    private const uint LCMAP_SORTKEY = 0x400, NORM_IGNORECASE = 0x1, NORM_IGNORESYMBOLS = 0x4;

    /// <summary>The sort key for a term in a termbase language (its code, such as <c>EN-GB</c>).</summary>
    public static byte[] For(string term, string languageCode, bool caseSensitive = false, bool ignoreNonAlpha = false)
    {
        var locale = MultiTermLocales.ToCulture(languageCode)?.Name ?? "";
        var flags = LCMAP_SORTKEY | (caseSensitive ? 0 : NORM_IGNORECASE) | (ignoreNonAlpha ? NORM_IGNORESYMBOLS : 0);
        var size = LCMapStringEx(locale, flags, term, term.Length, null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (size == 0 && term.Length > 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        // The key ends in Windows' own 0 byte; termbases add one more.
        var key = new byte[size + 1];
        if (term.Length > 0 && LCMapStringEx(locale, flags, term, term.Length, key, size, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return key;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern int LCMapStringEx(string lpLocaleName, uint dwMapFlags, string lpSrcStr, int cchSrc,
        [Out] byte[]? lpDestStr, int cchDest, IntPtr lpVersionInformation, IntPtr lpReserved, IntPtr sortHandle);
}
