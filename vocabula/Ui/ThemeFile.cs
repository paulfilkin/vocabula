using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Vocabula.Ui;

/// <summary>Whether a theme is light or dark: its title bar, Windows' own controls and the palette it falls back to.</summary>
public enum ThemeBase { Light, Dark }

/// <summary>The groups the theme editor shows colours in, by what they do (#21).</summary>
public enum ThemeGroup { Brand, TopBar, Text, Backgrounds, Highlighting, Warnings }

/// <summary>
/// A theme of the person's own (TDD 5.3, #21): a name, a light or dark base, and the colours it sets, by the palette's
/// keys.  A key it doesn't set comes from the base palette.  No WPF and no interface text: the tests compile it in.
/// </summary>
public sealed class CustomTheme
{
    /// <summary>The file's name without .json, fixed when the theme is made; empty for a theme not yet saved.</summary>
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public ThemeBase Base { get; set; } = ThemeBase.Light;

    /// <summary>Colours by key, as #RRGGBB or #AARRGGBB in capitals.</summary>
    public Dictionary<string, string> Colours { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Fonts by role (<see cref="ThemeFonts.Roles"/>); a role it doesn't set, or a part of one, has the default (#105).</summary>
    public Dictionary<string, ThemeFont> Fonts { get; set; } = new(StringComparer.Ordinal);

    public CustomTheme Copy(string name) => new()
    {
        Name = name,
        Base = Base,
        Colours = new(Colours, StringComparer.Ordinal),
        Fonts = new(Fonts, StringComparer.Ordinal),
    };
}

/// <summary>A role's font: its family and its size in points, each null for the default.</summary>
public sealed record ThemeFont(string? Family, double? Size);

/// <summary>
/// The four roles a theme sets a font for (#105), each with its family key, default family and size, and the size
/// keys of its steps as they stand at the default size.  A theme sets one size per role; each step scales with it, so
/// headings stay larger than body text.  No WPF: <c>ThemeManager</c> puts the values in the resources.
/// </summary>
public static class ThemeFonts
{
    public const double MinSize = 8, MaxSize = 48;
    public const int MaxFamily = 100;

    /// <summary>Segoe UI Variable is the Windows 11 interface face; Segoe UI is there on Windows 10.  Windows' own font
    /// fallback covers the scripts terms come in (CJK, Arabic, Hebrew, Indic, Thai and so on).</summary>
    public const string TextFamily = "Segoe UI Variable Text, Segoe UI", DisplayFamily = "Segoe UI Variable Display, Segoe UI";

    public sealed record Role(string Name, string FamilyKey, string DefaultFamily, double DefaultSize, (string Key, double Size)[] Steps);

    public static readonly Role[] Roles =
    [
        new("interface", "UiFont", TextFamily, 13, [("UiFontSize", 13), ("CaptionSize", 12), ("LabelSize", 11), ("TabSize", 13.5)]),
        new("headings", "DisplayFont", DisplayFamily, 18, [("H1Size", 26), ("H2Size", 18), ("H3Size", 14)]),
        new("terms", "TermFont", TextFamily, 19, [("TermSize", 19), ("TermSizeCompact", 16)]),
        new("entry", "EntryFont", TextFamily, 13.5, [("EntrySize", 13.5), ("EntrySmallSize", 11.5), ("EntryTitleSize", 12)]),
    ];

    public static Role? Find(string name) => Roles.FirstOrDefault(r => r.Name == name);

    /// <summary>Each step's size for a role at <paramref name="size"/>, in proportion to the default, to the half point.</summary>
    public static IEnumerable<(string Key, double Size)> Sizes(Role role, double size) =>
        role.Steps.Select(s => (s.Key, Math.Round(s.Size * size / role.DefaultSize * 2) / 2));
}

/// <summary>
/// The palette's keys a theme may set, in the editor's order, with the group each is shown in.  <c>SelectedEdge</c>
/// is left out (it is drawn only in high contrast), and so are Fluent's accent keys, which are worked out from the brand
/// colours (<see cref="ThemeContrast.Accents"/>).
/// </summary>
public static class ThemeKeys
{
    public static readonly (string Key, ThemeGroup Group)[] All =
    [
        ("Brand", ThemeGroup.Brand),
        ("BrandHover", ThemeGroup.Brand),
        ("BrandPressed", ThemeGroup.Brand),
        ("OnBrand", ThemeGroup.Brand),
        ("BrandSoft", ThemeGroup.Brand),
        ("BrandAccent", ThemeGroup.Brand),
        ("TopBar", ThemeGroup.TopBar),
        ("TopBarText", ThemeGroup.TopBar),
        ("TopBarMuted", ThemeGroup.TopBar),
        ("TopBarHover", ThemeGroup.TopBar),
        ("TopBarDivider", ThemeGroup.TopBar),
        ("Ink", ThemeGroup.Text),
        ("Muted", ThemeGroup.Text),
        ("Subtle", ThemeGroup.Text),
        ("AppBackground", ThemeGroup.Backgrounds),
        ("Surface", ThemeGroup.Backgrounds),
        ("SurfaceAlt", ThemeGroup.Backgrounds),
        ("Hover", ThemeGroup.Backgrounds),
        ("Border", ThemeGroup.Backgrounds),
        ("BorderStrong", ThemeGroup.Backgrounds),
        ("Highlight", ThemeGroup.Highlighting),
        ("OnHighlight", ThemeGroup.Highlighting),
        ("Warning", ThemeGroup.Warnings),
        ("WarningSoft", ThemeGroup.Warnings),
        ("Danger", ThemeGroup.Warnings),
    ];

    private static readonly HashSet<string> Known = All.Select(k => k.Key).ToHashSet(StringComparer.Ordinal);

    public static bool IsKnown(string key) => Known.Contains(key);
}

/// <summary>Why a theme file was refused; the application words it from the resources (TDD 6.3).</summary>
public enum ThemeProblem
{
    None,
    /// <summary>Larger than <see cref="ThemeFile.MaxBytes"/>.</summary>
    TooLarge,
    /// <summary>Not JSON at all.</summary>
    NotJson,
    /// <summary>JSON, but not a vocabula theme (no "format": "vocabula-theme").</summary>
    NotATheme,
    /// <summary>A newer version of the format than this vocabula reads; the detail is the version.</summary>
    NewerVersion,
    /// <summary>No name, or one longer than <see cref="ThemeFile.MaxName"/>.</summary>
    BadName,
    /// <summary>"base" is neither "light" nor "dark".</summary>
    BadBase,
    /// <summary>A colour key that isn't one of <see cref="ThemeKeys"/>; the detail is the key.</summary>
    UnknownKey,
    /// <summary>A colour that isn't #RRGGBB or #AARRGGBB; the detail is the key.</summary>
    BadColour,
    /// <summary>A font for a role that isn't one of <see cref="ThemeFonts.Roles"/>; the detail is the role (#105).</summary>
    UnknownFont,
    /// <summary>A font name that is empty, too long or not text; the detail is the role.</summary>
    BadFont,
    /// <summary>A size that isn't a number from 8 to 48; the detail is the role.</summary>
    BadSize,
}

/// <summary>
/// The theme file (TDD 5.3): a small JSON document, data only.
/// <code>
/// { "format": "vocabula-theme", "version": 1, "name": "Harbour", "base": "dark",
///   "colours": { "Brand": "#3FA7D6", "Surface": "#14202A" },
///   "fonts": { "terms": { "family": "Atkinson Hyperlegible", "size": 21 } } }
/// </code>
/// Reading checks everything before a theme is used: a file that fails is refused whole, with the reason.
/// </summary>
public static class ThemeFile
{
    public const string Format = "vocabula-theme";
    public const int Version = 1;
    public const int MaxBytes = 64 * 1024;
    public const int MaxName = 60;

    /// <summary>Reads a theme from a file's text, or says why it can't be used.  The id is left empty.</summary>
    public static (CustomTheme? Theme, ThemeProblem Problem, string Detail) Read(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes) return (null, ThemeProblem.TooLarge, "");
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            return (null, ThemeProblem.NotJson, "");
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var format)
                || format.ValueKind != JsonValueKind.String || format.GetString() != Format)
                return (null, ThemeProblem.NotATheme, "");
            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var v) || v < 1)
                return (null, ThemeProblem.NotATheme, "");
            if (v > Version) return (null, ThemeProblem.NewerVersion, v.ToString(CultureInfo.InvariantCulture));

            var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()!.Trim() : "";
            if (name.Length is 0 or > MaxName) return (null, ThemeProblem.BadName, "");

            var baseName = root.TryGetProperty("base", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
            ThemeBase themeBase;
            if (string.Equals(baseName, "light", StringComparison.OrdinalIgnoreCase)) themeBase = ThemeBase.Light;
            else if (string.Equals(baseName, "dark", StringComparison.OrdinalIgnoreCase)) themeBase = ThemeBase.Dark;
            else return (null, ThemeProblem.BadBase, "");

            var theme = new CustomTheme { Name = name, Base = themeBase };
            if (root.TryGetProperty("colours", out var colours))
            {
                if (colours.ValueKind != JsonValueKind.Object) return (null, ThemeProblem.NotATheme, "");
                foreach (var colour in colours.EnumerateObject())
                {
                    if (!ThemeKeys.IsKnown(colour.Name)) return (null, ThemeProblem.UnknownKey, colour.Name);
                    if (colour.Value.ValueKind != JsonValueKind.String || Normal(colour.Value.GetString()) is not { } hex)
                        return (null, ThemeProblem.BadColour, colour.Name);
                    theme.Colours[colour.Name] = hex;
                }
            }
            if (root.TryGetProperty("fonts", out var fonts))
            {
                if (fonts.ValueKind != JsonValueKind.Object) return (null, ThemeProblem.NotATheme, "");
                foreach (var font in fonts.EnumerateObject())
                {
                    if (ThemeFonts.Find(font.Name) is null) return (null, ThemeProblem.UnknownFont, font.Name);
                    if (font.Value.ValueKind != JsonValueKind.Object) return (null, ThemeProblem.BadFont, font.Name);
                    string? family = null;
                    double? size = null;
                    if (font.Value.TryGetProperty("family", out var f))
                    {
                        family = f.ValueKind == JsonValueKind.String ? f.GetString()!.Trim() : null;
                        if (family is not { Length: > 0 and <= ThemeFonts.MaxFamily }) return (null, ThemeProblem.BadFont, font.Name);
                    }
                    if (font.Value.TryGetProperty("size", out var s))
                    {
                        if (s.ValueKind != JsonValueKind.Number || !s.TryGetDouble(out var points) || points is < ThemeFonts.MinSize or > ThemeFonts.MaxSize)
                            return (null, ThemeProblem.BadSize, font.Name);
                        size = points;
                    }
                    if (family is not null || size is not null) theme.Fonts[font.Name] = new ThemeFont(family, size);
                }
            }
            return (theme, ThemeProblem.None, "");
        }
    }

    /// <summary>The file's text for a theme: its colours in the editor's order.  The id isn't written.</summary>
    public static string Write(CustomTheme theme)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("format", Format);
            writer.WriteNumber("version", Version);
            writer.WriteString("name", theme.Name);
            writer.WriteString("base", theme.Base == ThemeBase.Dark ? "dark" : "light");
            writer.WriteStartObject("colours");
            foreach (var (key, _) in ThemeKeys.All)
                if (theme.Colours.TryGetValue(key, out var hex)) writer.WriteString(key, hex);
            writer.WriteEndObject();
            if (theme.Fonts.Count > 0)
            {
                writer.WriteStartObject("fonts");
                foreach (var role in ThemeFonts.Roles)
                {
                    if (!theme.Fonts.TryGetValue(role.Name, out var font) || (font.Family is null && font.Size is null)) continue;
                    writer.WriteStartObject(role.Name);
                    if (font.Family is { } family) writer.WriteString("family", family);
                    if (font.Size is { } size) writer.WriteNumber("size", size);
                    writer.WriteEndObject();
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>A colour as #RRGGBB or #AARRGGBB in capitals, or null if it is neither.  A missing # is allowed.</summary>
    public static string? Normal(string? text)
    {
        if (text is null) return null;
        var t = text.Trim();
        if (t.StartsWith('#')) t = t[1..];
        if (t.Length is not (6 or 8) || !t.All(Uri.IsHexDigit)) return null;
        return "#" + t.ToUpperInvariant();
    }
}

/// <summary>
/// The person's themes on disk: one <c>&lt;id&gt;.json</c> each in a folder (<c>%AppData%\Vocabula\Themes</c>).  A
/// file that can't be read is passed over.  Changes are written at once (#21).
/// </summary>
public sealed class ThemeStore(string folder)
{
    public string Folder { get; } = folder;

    /// <summary>The ids the built-in themes are known by in settings.</summary>
    public const string Light = "Light", Dark = "Dark";

    public static bool IsBuiltIn(string? id) => id is Light or Dark;

    /// <summary>Every theme that reads, by name.</summary>
    public List<CustomTheme> List()
    {
        var themes = new List<CustomTheme>();
        if (!Directory.Exists(Folder)) return themes;
        foreach (var path in Directory.EnumerateFiles(Folder, "*.json"))
            if (Load(Path.GetFileNameWithoutExtension(path)) is { } theme) themes.Add(theme);
        return [.. themes.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>A theme by its id, or null when it is missing, damaged or the id isn't one of ours.</summary>
    public CustomTheme? Load(string? id)
    {
        if (id is null || !IsId(id)) return null;
        try
        {
            var path = Path.Combine(Folder, id + ".json");
            if (!File.Exists(path) || new FileInfo(path).Length > ThemeFile.MaxBytes) return null;
            var (theme, _, _) = ThemeFile.Read(File.ReadAllText(path));
            if (theme is not null) theme.Id = id;
            return theme;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes a theme, giving it an id first if it has none.</summary>
    public void Save(CustomTheme theme)
    {
        if (!IsId(theme.Id)) theme.Id = NewId();
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, theme.Id + ".json"), ThemeFile.Write(theme));
    }

    public void Delete(string id)
    {
        if (!IsId(id)) return;
        var path = Path.Combine(Folder, id + ".json");
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>A name not yet used: the name itself, or "name (2)", "name (3)"…</summary>
    public string FreeName(string name, string? exceptId = null)
    {
        var used = List().Where(t => t.Id != exceptId).Select(t => t.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (!used.Contains(name)) return name;
        for (var i = 2; ; i++)
        {
            var suffix = string.Create(CultureInfo.InvariantCulture, $" ({i})");
            var candidate = (name.Length + suffix.Length > ThemeFile.MaxName ? name[..(ThemeFile.MaxName - suffix.Length)] : name) + suffix;
            if (!used.Contains(candidate)) return candidate;
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N")[..16];

    /// <summary>Ids are sixteen lower-case hex digits, so a file name made from one stays in the folder.</summary>
    private static bool IsId(string id) => id.Length == 16 && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
