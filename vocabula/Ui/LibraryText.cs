using System.Globalization;
using Vocabula.Resources;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// The terminology library's errors and warnings in the interface's language (TDD 6.3).  The library gives a code and
/// values; the sentence is TbErr_&lt;code&gt; or TbWarn_&lt;code&gt; in Resources/Strings.resx.  Inserted values (file
/// and table names, entry numbers, language codes, SQLite's and the XML reader's own reasons) keep their own direction.
/// </summary>
public static class LibraryText
{
    public static string Describe(TermbaseException ex) => Format("TbErr_" + ex.Error, ex.Values, ex.Message);

    public static string Describe(TermbaseWarning warning) => Format("TbWarn_" + warning.Kind, warning.Values, warning.Kind.ToString());

    private static string Format(string key, IReadOnlyList<string> values, string fallback)
    {
        var text = Strings.ResourceManager.GetString(key, Strings.Culture);
        if (text is null) return fallback;
        return string.Format(CultureInfo.CurrentCulture, text, values.Select(v => (object)LanguageManager.Data(v)).ToArray());
    }
}
