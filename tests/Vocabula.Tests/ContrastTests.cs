using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Vocabula.Tests;

/// <summary>
/// The palettes (vocabula/Ui/Themes/Light.xaml and Dark.xaml) against WCAG 2.2 AA (TDD 6.4, #29): every colour pair the
/// interface draws, text at 4.5:1 and non-text (icons, the keyboard focus frame, input borders, large headings) at
/// 3:1.  Read from the source files, so the tests need nothing from the application.  The pairs are
/// <see cref="Vocabula.Ui.ThemeContrast.Pairs"/>, which the theme editor flags with too (#21).
/// </summary>
public sealed class ContrastTests
{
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

    [Theory]
    [MemberData(nameof(Palettes))]
    public void Every_pair_meets_its_contrast(string palette)
    {
        var colours = Read(palette);
        var failures = new List<string>();
        foreach (var (fore, back, least, where) in Vocabula.Ui.ThemeContrast.Pairs)
        {
            Assert.True(colours.ContainsKey(fore), $"{palette} has no {fore}");
            Assert.True(colours.ContainsKey(back), $"{palette} has no {back}");
            var ratio = Vocabula.Ui.ThemeContrast.Ratio(colours[fore], colours[back]);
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