using System.Text;

namespace Vocabula.Terminology.Extraction;

/// <summary>
/// A segment's status in the file it came from (#16).  SDLXLIFF has all but <see cref="NoStatus"/>; TMX and documents
/// have no status, so their segments have <see cref="NoStatus"/>.
/// </summary>
public enum SegmentStatus
{
    NoStatus,
    NotTranslated,
    Draft,
    Translated,
    TranslationRejected,
    TranslationApproved,
    SignOffRejected,
    SignedOff,
}

/// <summary>
/// One segment of a source for term extraction (#16): the document it came from, where it is in that document, its
/// source text and, in a bilingual file, its target text (null where there is none or the segment is empty).  The
/// texts have their tags and tracked deletions removed and their white space made single spaces, so a term found in
/// them can be checked against them as they are.  <see cref="Location"/> holds no words: a number, a cell such as
/// Sheet1!B4, or a slide and paragraph such as 3.2.
/// </summary>
public sealed record SourceSegment(string Document, string Location, string Source, string? Target, SegmentStatus Status, bool Locked);

/// <summary>Why a source for term extraction can't be read (#16).  The interface words each from its code and values.</summary>
public enum SourceError
{
    /// <summary>The file isn't there.  {0} the file.</summary>
    NotFound,
    /// <summary>The file can't be read as the kind of file its name says it is.  {0} the file, {1} the reader's reason.</summary>
    Unreadable,
    /// <summary>A Studio package holds no project file.  {0} the package.</summary>
    NoProjectInPackage,
    /// <summary>The file is not one of the kinds term extraction reads.  {0} the file.</summary>
    NotASource,
}

/// <summary>A source for term extraction that can't be read: the reason as a code and the values its message needs.</summary>
public sealed class SourceException(SourceError error, string[] values, Exception? inner = null)
    : Exception(English(error, values), inner)
{
    public SourceError Error { get; } = error;
    public IReadOnlyList<string> Values { get; } = values;

    public SourceException(SourceError error, params string[] values) : this(error, values, null) { }

    /// <summary>The message in English, for the log only.</summary>
    private static string English(SourceError error, string[] v) => error switch
    {
        SourceError.NotFound => $"{v[0]} was not found.",
        SourceError.Unreadable => $"{v[0]} can't be read: {v[1]}",
        SourceError.NoProjectInPackage => $"{v[0]} holds no Studio project file.",
        SourceError.NotASource => $"{v[0]} is not a file term extraction reads.",
        _ => error.ToString(),
    };
}

/// <summary>The kinds of file term extraction reads (#16), told apart by their extension.</summary>
public enum SourceKind
{
    None,
    StudioProject,
    StudioPackage,
    Sdlxliff,
    Tmx,
    Document,
    /// <summary>A Trados Cloud project, read from its files' BCM (#72); never a file the person adds.</summary>
    CloudProject,
}

/// <summary>Helpers the readers share: telling kinds of file apart, cleaning text, and reading plain text files.</summary>
public static class SourceFiles
{
    private static readonly string[] DocumentExtensions = [".txt", ".docx", ".xlsx", ".pptx", ".htm", ".html", ".xml"];

    /// <summary>The kind of source a file is, by its extension.</summary>
    public static SourceKind KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".sdlproj" => SourceKind.StudioProject,
        ".sdlppx" or ".sdlrpx" => SourceKind.StudioPackage,
        ".sdlxliff" => SourceKind.Sdlxliff,
        ".tmx" => SourceKind.Tmx,
        var e when DocumentExtensions.Contains(e) => SourceKind.Document,
        _ => SourceKind.None,
    };

    /// <summary>
    /// Text as the readers give it: runs of white space (no-break spaces included) made one space, soft hyphens and
    /// zero-width characters taken out, and the ends trimmed.
    /// </summary>
    public static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text)
        {
            if (c is '­' or '​' or '‌' or '‍' or '⁠' or '﻿') continue;
            if (char.IsWhiteSpace(c)) { space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Throws <see cref="SourceError.NotFound"/> when the file isn't there.</summary>
    public static void MustExist(string path)
    {
        if (!File.Exists(path)) throw new SourceException(SourceError.NotFound, path);
    }

    /// <summary>
    /// A text file's text: by its byte order mark where it has one, otherwise UTF-8 when it is valid UTF-8, otherwise
    /// the computer's own ANSI code page.
    /// </summary>
    internal static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using (var probe = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            probe.Peek();
            if (probe.CurrentEncoding is not UTF8Encoding || HasUtf8Bom(bytes)) return probe.ReadToEnd();
        }
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage).GetString(bytes);
    }

    private static bool HasUtf8Bom(byte[] b) => b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF;
}
