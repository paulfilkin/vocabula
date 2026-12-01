using System.Globalization;

namespace Vocabula.Ui;

/// <summary>
/// The colour pairs the interface draws, against WCAG 2.2 AA (TDD 6.4, #29): text at 4.5:1 and non-text (icons, the
/// keyboard focus frame, input borders) at 3:1.  <c>ContrastTests</c> checks the built-in palettes with them and the
/// theme editor flags a theme's pairs below them (#21).  Decorative lines (dividers, panel borders) are not in the list:
/// WCAG asks nothing of them.  No WPF and no interface text: "where" is for the tests' messages.
/// </summary>
public static class ThemeContrast
{
    public const double Text = 4.5, NonText = 3.0;

    /// <summary>Foreground key, background key, the least ratio, and where the pair is drawn.</summary>
    public static readonly (string Fore, string Back, double Least, string Where)[] Pairs =
    [
        ("Ink", "Surface", Text, "text on panels"),
        ("Ink", "AppBackground", Text, "text on the window"),
        ("Ink", "SurfaceAlt", Text, "text on alternate rows"),
        ("Ink", "Hover", Text, "text under the pointer"),
        ("Ink", "BrandSoft", Text, "chips, the selected row"),
        ("Muted", "Surface", Text, "captions, secondary text"),
        ("Muted", "AppBackground", Text, "captions on the window"),
        ("Muted", "BrandSoft", Text, "chip details"),
        ("Muted", "Hover", Text, "captions under the pointer"),
        ("Subtle", "Surface", NonText, "placeholder icons, the search glass"),
        ("Brand", "Surface", Text, "links, ghost buttons, the brand's text"),
        ("Brand", "BrandSoft", NonText, "icons on chips"),
        ("OnBrand", "Brand", Text, "primary buttons"),
        ("OnBrand", "BrandHover", Text, "primary buttons under the pointer"),
        ("OnBrand", "BrandPressed", Text, "primary buttons pressed"),
        ("TopBarText", "TopBar", Text, "top bar text"),
        ("TopBarMuted", "TopBar", Text, "unselected workspace tabs"),
        ("BrandAccent", "TopBar", NonText, "the selected tab's bar"),
        ("BrandAccent", "Surface", NonText, "the keyboard focus frame on panels"),
        ("BrandAccent", "AppBackground", NonText, "the keyboard focus frame on the window"),
        ("BorderStrong", "Surface", NonText, "input and button borders"),
        ("Warning", "WarningSoft", Text, "warnings, unsaved changes"),
        ("Warning", "Surface", Text, "warning text on panels"),
        ("Danger", "Surface", Text, "errors, Delete"),
        ("OnHighlight", "Highlight", Text, "matches marked in text: search hits, context, duplicates"),
        ("Highlight", "Surface", NonText, "a marked match against the panel"),
    ];

    /// <summary>A colour's red, green and blue, or null if it isn't #RRGGBB or #AARRGGBB, or isn't opaque.</summary>
    public static (double R, double G, double B)? Opaque(string? hex)
    {
        if (ThemeFile.Normal(hex) is not { } h) return null;
        var digits = h[1..];
        if (digits.Length == 8)
        {
            if (digits[..2] != "FF") return null;
            digits = digits[2..];
        }
        var rgb = int.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (rgb >> 16 & 0xFF, rgb >> 8 & 0xFF, rgb & 0xFF);
    }

    /// <summary>WCAG relative luminance.</summary>
    private static double Luminance((double R, double G, double B) c)
    {
        static double Channel(double v)
        {
            v /= 255;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    public static double Ratio((double, double, double) a, (double, double, double) b)
    {
        var (l1, l2) = (Luminance(a), Luminance(b));
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    /// <summary>
    /// The pairs below their least ratio in a full set of colours, with the ratio found.  A pair with a colour that is
    /// missing or see-through is passed over.
    /// </summary>
    public static List<(string Fore, string Back, double Least, double Ratio)> Failures(IReadOnlyDictionary<string, string> colours)
    {
        var failures = new List<(string, string, double, double)>();
        foreach (var (fore, back, least, _) in Pairs)
        {
            if (Opaque(colours.GetValueOrDefault(fore)) is not { } f || Opaque(colours.GetValueOrDefault(back)) is not { } b) continue;
            var ratio = Ratio(f, b);
            if (ratio < least) failures.Add((fore, back, least, ratio));
        }
        return failures;
    }

    /// <summary>
    /// Colours that would pass for <paramref name="key"/> against every colour it is paired with, the others left as they
    /// are (#21): the nearest darker and the nearest lighter shade of the same hue and saturation, each null when none
    /// passes that way.  Both null for a see-through colour, or one with no pairs.
    /// </summary>
    public static (string? Darker, string? Lighter) Shades(IReadOnlyDictionary<string, string> colours, string key)
    {
        if (Opaque(colours.GetValueOrDefault(key)) is not { } own) return (null, null);
        var partners = new List<((double, double, double) Colour, double Least)>();
        foreach (var (fore, back, least, _) in Pairs)
        {
            var partner = fore == key ? back : back == key ? fore : null;
            if (partner is not null && Opaque(colours.GetValueOrDefault(partner)) is { } p) partners.Add((p, least));
        }
        if (partners.Count == 0) return (null, null);

        var (h, s, l) = ToHsl(own);
        bool Passes((double, double, double) c) => partners.All(p => Ratio(c, p.Colour) >= p.Least);
        string? Find(int direction)
        {
            // In steps of half a per cent of lightness, the first that passes is the nearest.
            for (var step = 1; step <= 200; step++)
            {
                var lightness = l + direction * step * 0.005;
                if (lightness is < 0 or > 1) break;
                var c = FromHsl(h, s, lightness);
                if (Passes(c)) return HexOf(c);
            }
            return null;
        }
        return (Find(-1), Find(1));
    }

    private static string HexOf((double R, double G, double B) c) =>
        string.Create(CultureInfo.InvariantCulture, $"#{(int)Math.Round(c.R):X2}{(int)Math.Round(c.G):X2}{(int)Math.Round(c.B):X2}");

    private static (double H, double S, double L) ToHsl((double R, double G, double B) c)
    {
        double r = c.R / 255, g = c.G / 255, b = c.B / 255;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max == min) return (0, 0, l);
        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        var h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h / 6, s, l);
    }

    private static (double R, double G, double B) FromHsl(double h, double s, double l)
    {
        if (s == 0) return (l * 255, l * 255, l * 255);
        static double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }
        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;
        return (Hue(p, q, h + 1.0 / 3) * 255, Hue(p, q, h) * 255, Hue(p, q, h - 1.0 / 3) * 255);
    }

    /// <summary>
    /// Fluent's accent keys for a theme of the person's own, worked out from its brand colours as the built-in palettes
    /// pair them (#21): the accent is the brand, its lighter steps tints of it, its darker steps the pressed colour and
    /// a shade of it.  Text in the accent colour is the brand on a light base and the brand's hover colour on a dark one.
    /// </summary>
    public static Dictionary<string, string> Accents(string brand, string hover, string pressed, ThemeBase themeBase)
    {
        static string Mix(string hex, (double R, double G, double B) with, double amount)
        {
            var c = Opaque(hex) ?? (0, 0, 0);
            int Channel(double a, double b) => (int)Math.Round(a + (b - a) * amount);
            return string.Create(CultureInfo.InvariantCulture, $"#{Channel(c.R, with.R):X2}{Channel(c.G, with.G):X2}{Channel(c.B, with.B):X2}");
        }
        var white = (255.0, 255.0, 255.0);
        var black = (0.0, 0.0, 0.0);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SystemAccentColor"] = brand,
            ["SystemAccentColorLight1"] = hover,
            ["SystemAccentColorLight2"] = Mix(brand, white, 0.25),
            ["SystemAccentColorLight3"] = Mix(brand, white, 0.5),
            ["SystemAccentColorDark1"] = brand,
            ["SystemAccentColorDark2"] = pressed,
            ["SystemAccentColorDark3"] = Mix(pressed, black, 0.25),
            ["AccentFillColorDefaultBrush"] = brand,
            ["AccentFillColorSecondaryBrush"] = hover,
            ["AccentFillColorTertiaryBrush"] = pressed,
            ["AccentTextFillColorPrimaryBrush"] = themeBase == ThemeBase.Dark ? hover : brand,
        };
    }
}
