using System.Globalization;

namespace Vocabula.Terminology.Languages;

/// <summary>
/// Which flag stands beside a termbase language (#54): the flag's name in the flag set (a country's ISO 3166 code in
/// lower case, "gb", or a region of one, "es-ct"), or null where no flag fits and the language's code is shown instead.
/// The table is vocabula's own.  The interface checks the flag exists in its set.
/// </summary>
public static class LanguageFlags
{
    /// <summary>Languages with a country, whose flag is not the country's: Catalan, Basque, Galician, Welsh, Scottish Gaelic.</summary>
    private static readonly Dictionary<string, string> Regional = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ca-ES"] = "es-ct",
        ["eu-ES"] = "es-pv",
        ["gl-ES"] = "es-ga",
        ["cy-GB"] = "gb-wls",
        ["gd-GB"] = "gb-sct",
    };

    /// <summary>
    /// Languages on their own (EN, DE), where Windows' usual country for the language isn't the one people expect
    /// or there is no single one.  Others take the country Windows gives the language.
    /// </summary>
    private static readonly Dictionary<string, string?> Neutral = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "gb",
        ["de"] = "de",
        ["fr"] = "fr",
        ["es"] = "es",
        ["pt"] = "pt",
        ["it"] = "it",
        ["nl"] = "nl",
        ["sv"] = "se",
        ["da"] = "dk",
        ["nb"] = "no",
        ["nn"] = "no",
        ["no"] = "no",
        ["el"] = "gr",
        ["ja"] = "jp",
        ["ko"] = "kr",
        ["zh"] = "cn",
        ["zh-Hans"] = "cn",
        ["zh-Hant"] = "tw",
        ["ru"] = "ru",
        ["sr"] = "rs",
        ["sr-Latn"] = "rs",
        ["sr-Cyrl"] = "rs",
        ["ca"] = "es-ct",
        ["eu"] = "es-pv",
        ["gl"] = "es-ga",
        ["cy"] = "gb-wls",
        ["gd"] = "gb-sct",
        // No sensible flag: spoken in many countries, or in none.
        ["ar"] = null,
        ["eo"] = null,
        ["la"] = null,
        ["ia"] = null,
        ["ie"] = null,
        ["io"] = null,
        ["vo"] = null,
    };

    /// <summary>The flag for a termbase language code (<c>EN-GB</c>, <c>PT-BR</c>, <c>EN</c>), or null for none.</summary>
    public static string? Flag(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var culture = MultiTermLocales.ToCulture(code);
        if (culture is null) return null;
        if (Regional.TryGetValue(culture.Name, out var regional)) return regional;
        if (!culture.IsNeutralCulture) return Region(culture.Name);

        // A language on its own: the table, then the table for the language it belongs to (zh-Hans to zh), then the
        // country Windows makes it specific with.
        for (var c = culture; c.Name.Length > 0; c = c.Parent)
            if (Neutral.TryGetValue(c.Name, out var flag)) return flag;
        try
        {
            var specific = CultureInfo.CreateSpecificCulture(culture.Name);
            return specific.Name.Length == 0 || specific.IsNeutralCulture ? null : Region(specific.Name);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The country of a specific culture: Europe (150) as the European Union's flag, other groups of countries
    /// (419 Latin America, 001 the world) as none.</summary>
    private static string? Region(string cultureName)
    {
        string region;
        try
        {
            region = new RegionInfo(cultureName).Name;
        }
        catch (ArgumentException)
        {
            return null;
        }
        if (region == "150") return "eu";
        return region.Length == 2 && region.All(char.IsAsciiLetter) ? region.ToLowerInvariant() : null;
    }

    /// <summary>The short code shown where there is no flag: the language part of the code, "AR" for AR-SA.</summary>
    public static string Badge(string code)
    {
        var trimmed = code.Trim();
        var dash = trimmed.IndexOf('-');
        var language = dash > 0 ? trimmed[..dash] : trimmed;
        return (language.Length is > 0 and <= 3 ? language : trimmed).ToUpperInvariant();
    }
}
