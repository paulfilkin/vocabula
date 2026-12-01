using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Vocabula.Resources;
using Vocabula.Ui;

namespace Vocabula.Tests;

/// <summary>
/// Themes of the person's own (TDD 5.3, #21): the theme file's round trip and the checks that refuse a damaged or
/// foreign file, the store on disk, the keys a theme can set against the palettes, Fluent's accents worked out from
/// the brand, the contrast flags, and a string for every code and colour.
/// </summary>
public sealed class ThemeFileTests
{
    private static CustomTheme Sample() => new()
    {
        Name = "Harbour",
        Base = ThemeBase.Dark,
        Colours = new(StringComparer.Ordinal) { ["Brand"] = "#3FA7D6", ["TopBarHover"] = "#1FFFFFFF", ["Ink"] = "#F0F4F5" },
    };

    [Fact]
    public void A_theme_round_trips_exactly()
    {
        var theme = Sample();
        var (read, problem, _) = ThemeFile.Read(ThemeFile.Write(theme));
        Assert.Equal(ThemeProblem.None, problem);
        Assert.NotNull(read);
        Assert.Equal(theme.Name, read.Name);
        Assert.Equal(theme.Base, read.Base);
        Assert.Equal(theme.Colours.OrderBy(c => c.Key), read.Colours.OrderBy(c => c.Key));
        Assert.Equal(ThemeFile.Write(theme), ThemeFile.Write(read));
    }

    [Fact]
    public void Fonts_round_trip_and_leave_unset_parts_out()
    {
        var theme = Sample();
        theme.Fonts["terms"] = new ThemeFont("Atkinson Hyperlegible", 21);
        theme.Fonts["interface"] = new ThemeFont(null, 14.5);
        theme.Fonts["headings"] = new ThemeFont("Georgia", null);
        var text = ThemeFile.Write(theme);
        var (read, problem, _) = ThemeFile.Read(text);
        Assert.Equal(ThemeProblem.None, problem);
        Assert.Equal(theme.Fonts.OrderBy(f => f.Key), read!.Fonts.OrderBy(f => f.Key));
        Assert.DoesNotContain("entry", text);
        Assert.Equal(text, ThemeFile.Write(read));
    }

    [Theory]
    [InlineData("""{ "body": { "size": 12 } }""", ThemeProblem.UnknownFont, "body")]
    [InlineData("""{ "terms": "Georgia" }""", ThemeProblem.BadFont, "terms")]
    [InlineData("""{ "terms": { "family": "" } }""", ThemeProblem.BadFont, "terms")]
    [InlineData("""{ "terms": { "family": 12 } }""", ThemeProblem.BadFont, "terms")]
    [InlineData("""{ "entry": { "size": 7.5 } }""", ThemeProblem.BadSize, "entry")]
    [InlineData("""{ "entry": { "size": 49 } }""", ThemeProblem.BadSize, "entry")]
    [InlineData("""{ "entry": { "size": "big" } }""", ThemeProblem.BadSize, "entry")]
    public void A_bad_font_is_refused_with_its_role(string fonts, ThemeProblem expected, string detail)
    {
        var (theme, problem, found) = ThemeFile.Read($$"""{ "format": "vocabula-theme", "version": 1, "name": "x", "base": "light", "fonts": {{fonts}} }""");
        Assert.Null(theme);
        Assert.Equal(expected, problem);
        Assert.Equal(detail, found);
    }

    [Fact]
    public void A_role_s_steps_scale_with_its_size()
    {
        var headings = ThemeFonts.Find("headings")!;
        Assert.Equal([("H1Size", 26.0), ("H2Size", 18.0), ("H3Size", 14.0)], ThemeFonts.Sizes(headings, headings.DefaultSize));
        Assert.Equal([("H1Size", 32.0), ("H2Size", 22.0), ("H3Size", 17.0)], ThemeFonts.Sizes(headings, 22));
        // Each role's default size is one of its steps, so a theme without fonts looks as before.
        foreach (var role in ThemeFonts.Roles)
            Assert.Contains(role.Steps, s => s.Size == role.DefaultSize);
    }

    [Fact]
    public void A_file_with_no_colours_is_its_base()
    {
        var (theme, problem, _) = ThemeFile.Read("""{ "format": "vocabula-theme", "version": 1, "name": "Plain", "base": "light" }""");
        Assert.Equal(ThemeProblem.None, problem);
        Assert.Empty(theme!.Colours);
        Assert.Equal(ThemeBase.Light, theme.Base);
    }

    [Fact]
    public void Colours_are_written_in_capitals_with_a_hash()
    {
        var (theme, _, _) = ThemeFile.Read("""{ "format": "vocabula-theme", "version": 1, "name": "x", "base": "Dark", "colours": { "Brand": "3fa7d6" } }""");
        Assert.Equal("#3FA7D6", theme!.Colours["Brand"]);
        Assert.Equal(ThemeBase.Dark, theme.Base);
        Assert.Null(ThemeFile.Normal("#12345"));
        Assert.Null(ThemeFile.Normal("#GG0000"));
        Assert.Equal("#80FFFFFF", ThemeFile.Normal(" #80ffffff "));
    }

    [Theory]
    [InlineData("not json at all", ThemeProblem.NotJson, "")]
    [InlineData("""[1, 2]""", ThemeProblem.NotATheme, "")]
    [InlineData("""{ "name": "x", "base": "light" }""", ThemeProblem.NotATheme, "")]
    [InlineData("""{ "format": "something-else", "version": 1, "name": "x", "base": "light" }""", ThemeProblem.NotATheme, "")]
    [InlineData("""{ "format": "vocabula-theme", "name": "x", "base": "light" }""", ThemeProblem.NotATheme, "")]
    [InlineData("""{ "format": "vocabula-theme", "version": "1", "name": "x", "base": "light" }""", ThemeProblem.NotATheme, "")]
    [InlineData("""{ "format": "vocabula-theme", "version": 2, "name": "x", "base": "light" }""", ThemeProblem.NewerVersion, "2")]
    [InlineData("""{ "format": "vocabula-theme", "version": 1, "name": "  ", "base": "light" }""", ThemeProblem.BadName, "")]
    [InlineData("""{ "format": "vocabula-theme", "version": 1, "base": "light" }""", ThemeProblem.BadName, "")]
    [InlineData("""{ "format": "vocabula-theme", "version": 1, "name": "x", "base": "sepia" }""", ThemeProblem.BadBase, "")]
    [InlineData("""{ "format": "vocabula-theme", "version": 1, "name": "x", "base": "light", "colours": [] }""", ThemeProblem.NotATheme, "")]
    [InlineData("""{ "format": "vocabula-theme", "version": 1, "name": "x", "base": "light", "colours": { "SelectedEdge": "#000000" } }""", ThemeProblem.UnknownKey, "SelectedEdge")]
    [InlineData("""{ "format": "vocabula-theme", "version": 1, "name": "x", "base": "light", "colours": { "SystemAccentColor": "#000000" } }""", ThemeProblem.UnknownKey, "SystemAccentColor")]
    [InlineData("""{ "format": "vocabula-theme", "version": 1, "name": "x", "base": "light", "colours": { "Ink": "red" } }""", ThemeProblem.BadColour, "Ink")]
    [InlineData("""{ "format": "vocabula-theme", "version": 1, "name": "x", "base": "light", "colours": { "Ink": 255 } }""", ThemeProblem.BadColour, "Ink")]
    public void A_damaged_or_foreign_file_is_refused_with_the_reason(string text, ThemeProblem expected, string detail)
    {
        var (theme, problem, found) = ThemeFile.Read(text);
        Assert.Null(theme);
        Assert.Equal(expected, problem);
        Assert.Equal(detail, found);
    }

    [Fact]
    public void A_name_too_long_or_a_file_too_large_is_refused()
    {
        var longName = new string('a', ThemeFile.MaxName + 1);
        Assert.Equal(ThemeProblem.BadName, ThemeFile.Read($$"""{ "format": "vocabula-theme", "version": 1, "name": "{{longName}}", "base": "light" }""").Problem);
        var large = $$"""{ "format": "vocabula-theme", "version": 1, "name": "x", "base": "light", "padding": "{{new string(' ', ThemeFile.MaxBytes)}}" }""";
        Assert.Equal(ThemeProblem.TooLarge, ThemeFile.Read(large).Problem);
    }

    [Fact]
    public void The_store_saves_lists_renames_and_deletes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "vocabula-themes-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ThemeStore(folder);
            Assert.Empty(store.List());
            var theme = Sample();
            store.Save(theme);
            Assert.Matches("^[0-9a-f]{16}$", theme.Id);
            Assert.True(File.Exists(Path.Combine(folder, theme.Id + ".json")));

            var id = theme.Id;
            theme.Name = "Harbour at night";
            store.Save(theme);
            Assert.Equal(id, theme.Id);
            var listed = Assert.Single(store.List());
            Assert.Equal("Harbour at night", listed.Name);
            Assert.Equal(id, listed.Id);

            Assert.Equal("Harbour at night (2)", store.FreeName("Harbour at night"));
            Assert.Equal("Harbour at night", store.FreeName("Harbour at night", exceptId: id));
            Assert.Equal("Other", store.FreeName("Other"));

            // A damaged file beside it is passed over, and ids that aren't ours load nothing.
            File.WriteAllText(Path.Combine(folder, "0123456789abcdef.json"), "{ damaged");
            Assert.Single(store.List());
            Assert.Null(store.Load(@"..\settings"));
            Assert.Null(store.Load(ThemeStore.Light));

            store.Delete(id);
            Assert.Null(store.Load(id));
            Assert.Empty(store.List());
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private static string ThemeFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "vocabula", "Ui", "Themes"));

    private static Dictionary<string, string> Palette(string name)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return XDocument.Load(Path.Combine(ThemeFolder(), name + ".xaml")).Root!.Elements()
            .Where(e => e.Attribute(x + "Key") is not null)
            .ToDictionary(e => (string)e.Attribute(x + "Key")!, e => (string?)e.Attribute("Color") ?? e.Value.Trim());
    }

    /// <summary>A theme can set every key of the palettes except the high-contrast edge and Fluent's accents.</summary>
    [Fact]
    public void A_theme_can_set_every_palette_colour_but_the_accents()
    {
        var palette = Palette("Light");
        var accents = ThemeContrast.Accents("#000000", "#000000", "#000000", ThemeBase.Light).Keys;
        var expected = palette.Keys.Except(accents).Except(["SelectedEdge"]).Order();
        Assert.Equal(expected, ThemeKeys.All.Select(k => k.Key).Order());
        Assert.Empty(accents.Except(palette.Keys));
    }

    /// <summary>The accents worked out from a built-in palette's brand match the ones it has where they are the brand colours.</summary>
    [Theory]
    [InlineData("Light", ThemeBase.Light)]
    [InlineData("Dark", ThemeBase.Dark)]
    public void Accents_follow_the_brand_as_the_built_in_palettes_do(string name, ThemeBase themeBase)
    {
        var p = Palette(name);
        var accents = ThemeContrast.Accents(p["Brand"], p["BrandHover"], p["BrandPressed"], themeBase);
        foreach (var key in new[] { "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorDark1", "SystemAccentColorDark2",
            "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush", "AccentTextFillColorPrimaryBrush" })
            Assert.Equal(p[key], accents[key]);
    }

    [Fact]
    public void Contrast_failures_name_the_pairs_below_AA()
    {
        var light = Palette("Light").Where(p => ThemeKeys.IsKnown(p.Key)).ToDictionary();
        Assert.Empty(ThemeContrast.Failures(light));

        light["Muted"] = "#A0A0A0";
        var failures = ThemeContrast.Failures(light);
        Assert.Contains(failures, f => f.Fore == "Muted" && f.Back == "Surface" && f.Ratio < ThemeContrast.Text);
        Assert.DoesNotContain(failures, f => f.Fore == "Ink");

        // A see-through colour isn't judged.
        light["Ink"] = "#80000000";
        Assert.DoesNotContain(ThemeContrast.Failures(light), f => f.Fore == "Ink");
    }

    /// <summary>The shades offered for a flagged colour pass against all its partners and keep its hue (decision 15 on #21).</summary>
    [Fact]
    public void Shades_offered_pass_against_every_partner()
    {
        var colours = Palette("Light").Where(p => ThemeKeys.IsKnown(p.Key)).ToDictionary();
        // A pink top bar: its text and dimmed text no longer stand out.
        colours["TopBar"] = "#FF80C0";
        Assert.Contains(ThemeContrast.Failures(colours), f => f.Back == "TopBar");

        var (darker, lighter) = ThemeContrast.Shades(colours, "TopBar");
        Assert.NotNull(darker);
        colours["TopBar"] = darker;
        Assert.DoesNotContain(ThemeContrast.Failures(colours), f => f.Fore == "TopBar" || f.Back == "TopBar");
        // Still a pink: red the largest channel, blue above green.
        var c = ThemeContrast.Opaque(darker)!.Value;
        Assert.True(c.R > c.B && c.B > c.G, darker);
        // Lighter than a pink that bright there is nothing that keeps the near-white text readable.
        Assert.Null(lighter);
    }

    [Fact]
    public void No_shade_is_offered_when_none_passes_or_the_colour_is_see_through()
    {
        var colours = Palette("Light").Where(p => ThemeKeys.IsKnown(p.Key)).ToDictionary();
        // Text between a white panel and a dark grey window can't reach 4.5:1 against both.
        colours["Surface"] = "#FFFFFF";
        colours["AppBackground"] = "#333333";
        colours["Ink"] = "#808080";
        Assert.Equal((null, null), ThemeContrast.Shades(colours, "Ink"));
        colours["Ink"] = "#80000000";
        Assert.Equal((null, null), ThemeContrast.Shades(colours, "Ink"));
    }

    [Fact]
    public void Every_code_group_and_colour_has_its_strings()
    {
        var missing = new List<string>();
        void Need(string key)
        {
            if (string.IsNullOrEmpty(Strings.ResourceManager.GetString(key, System.Globalization.CultureInfo.InvariantCulture))) missing.Add(key);
        }
        foreach (var problem in Enum.GetValues<ThemeProblem>().Where(p => p != ThemeProblem.None))
            Need("Theme_Problem" + problem);
        foreach (var group in Enum.GetValues<ThemeGroup>())
            Need("Theme_Group_" + group);
        Need("Theme_Group_Fonts");
        foreach (var role in ThemeFonts.Roles)
        {
            Need("Theme_FontName_" + role.Name);
            Need("Theme_FontDesc_" + role.Name);
        }
        foreach (var (key, _) in ThemeKeys.All)
        {
            Need("Theme_Key_" + key);
            Need("Theme_Desc_" + key);
        }
        Assert.Empty(missing);
    }
}
