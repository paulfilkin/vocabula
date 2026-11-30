using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Vocabula.Tests;

/// <summary>
/// The palettes (vocabula/Ui/Themes/Light.xaml and Dark.xaml) against WCAG 2.2 AA (TDD 6.4, #29): every colour pair the
/// interface draws, text at 4.5:1 and non-text (icons, the keyboard focus frame, input borders, large headings) at
/// 3:1.  Read from the source files, so the tests need nothing from the application.  Decorative lines (dividers,
/// panel borders) are not in the list: WCAG asks nothing of them.
/// </summary>
public sealed class ContrastTests
{
    private const double Text = 4.5, NonText = 3.0;

    /// <summary>Foreground key, background key, the least ratio, and where the pair is drawn.</summary>
    private static readonly (string Fore, string Back, double Least, string Where)[] Pairs =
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

    public static TheoryData<string> Palettes => new() { "Light", "Dark" };

    private static string ThemeFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "vocabula", "Ui", "Themes"));

    private static Dictionary<string, (double R, double G, double B)> Read(string palette)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var colours = new Dictionary<string, (double, double, double)>();
        foreach (var brush in XDocument.Load(Path.Combine(ThemeFolder(), palette + ".xaml")).Root!.Elements())
        {
            var key = (string?)brush.Attribute(x + "Key");
            var colour = (string?)brush.Attribute("Color");
            // Only plain six-digit colours: those with an alpha channel are overlays (hover tints), not surfaces.
            if (key is null || colour is not { Length: 7 } || colour[0] != '#') continue;
            var rgb = int.Parse(colour[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            colours[key] = (rgb >> 16 & 0xFF, rgb >> 8 & 0xFF, rgb & 0xFF);
        }
        return colours;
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

    [Theory]
    [MemberData(nameof(Palettes))]
    public void Every_pair_meets_its_contrast(string palette)
    {
        var colours = Read(palette);
        var failures = new List<string>();
        foreach (var (fore, back, least, where) in Pairs)
        {
            Assert.True(colours.ContainsKey(fore), $"{palette} has no {fore}");
            Assert.True(colours.ContainsKey(back), $"{palette} has no {back}");
            var ratio = Ratio(colours[fore], colours[back]);
            if (ratio < least) failures.Add($"{fore} on {back} ({where}): {ratio:0.00}:1, needs {least}:1");
        }
        Assert.Empty(failures);
    }

    /// <summary>Every colour key is in all three palettes, so no style finds a key missing in one of them.</summary>
    [Fact]
    public void The_palettes_have_the_same_keys()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        HashSet<string> Keys(string palette) => XDocument.Load(Path.Combine(ThemeFolder(), palette + ".xaml")).Root!.Elements()
            .Select(e => (string?)e.Attribute(x + "Key")).OfType<string>().ToHashSet();
        var light = Keys("Light");
        foreach (var other in new[] { "Dark", "HighContrast" })
        {
            var keys = Keys(other);
            Assert.Empty(light.Except(keys).Select(k => $"{k} is not in {other}"));
            Assert.Empty(keys.Except(light).Select(k => $"{k} is only in {other}"));
        }
    }
}