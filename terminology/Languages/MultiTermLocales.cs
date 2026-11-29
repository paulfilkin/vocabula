using System.Globalization;

namespace Vocabula.Terminology.Languages;

/// <summary>
/// Maps the language codes termbases store (<c>EN</c>, <c>EN-GB</c>, <c>DE-DE</c>…) to standard culture names and back.
/// Most codes are the culture name in capitals; the exceptions below are the codes that differ.  A code this table
/// doesn't know is kept as it is: a termbase can always be read and written, even if Vocabula can't name its language.
/// </summary>
public static class MultiTermLocales
{
    /// <summary>Codes that are not simply the culture name in capitals.  Extend as termbases show more.</summary>
    private static readonly (string Code, string Culture)[] Exceptions =
    [
        ("ES-EM", "es-ES"),      // Spanish (Spain, modern sort)
        ("ES-ES", "es-ES"),
        ("NO-NY", "nn-NO"),      // Norwegian Nynorsk
        ("NO-NO", "nb-NO"),      // Norwegian Bokmål
        ("NO", "nb"),
        ("SH-B2", "bs-Latn-BA"), // Bosnian (Latin)
        ("SH-SR", "sr-Latn-RS"), // Serbian (Latin)
        ("SR-SP", "sr-Cyrl-RS"), // Serbian (Cyrillic)
        ("ZH-CN", "zh-CN"),
        ("ZH-TW", "zh-TW"),
    ];

    private static readonly Dictionary<string, string> ToCultureMap = Exceptions.ToDictionary(e => e.Code, e => e.Culture, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> ToCodeMap = Exceptions
        .GroupBy(e => e.Culture, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.Last().Code, StringComparer.OrdinalIgnoreCase);

    /// <summary>The culture for a termbase language code, or null when it isn't one Windows knows.</summary>
    public static CultureInfo? ToCulture(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var name = ToCultureMap.TryGetValue(code.Trim(), out var mapped) ? mapped : code.Trim();
        try
        {
            var culture = CultureInfo.GetCultureInfo(name, predefinedOnly: true);
            return culture.LCID == CultureInfo.InvariantCulture.LCID && culture.Name.Length == 0 ? null : culture;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The termbase language code for a culture: the exception if there is one, otherwise the name in capitals.</summary>
    public static string ToCode(CultureInfo culture) =>
        ToCodeMap.TryGetValue(culture.Name, out var code) ? code : culture.Name.ToUpperInvariant();

    /// <summary>
    /// Every language Windows knows, with its termbase code, for choosing a termbase's languages: languages on their
    /// own (EN) and with a country or region (EN-GB).  Only codes that read back as the same culture are given, one
    /// culture for each code.  Ordered by code; the interface orders by name.
    /// </summary>
    public static IReadOnlyList<(string Code, CultureInfo Culture)> All() => AllCache.Value;

    private static readonly Lazy<IReadOnlyList<(string Code, CultureInfo Culture)>> AllCache = new(() =>
        CultureInfo.GetCultures(CultureTypes.NeutralCultures | CultureTypes.SpecificCultures)
            .Where(c => c.Name.Length > 0)
            .Select(c => (Code: ToCode(c), Culture: c))
            .Where(x => ToCulture(x.Code)?.Name == x.Culture.Name)
            .GroupBy(x => x.Code, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(x => x.Code, StringComparer.Ordinal)
            .ToList());
}
