using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Vocabula.Ui;

/// <summary>The theme the person chose in the menu; System follows the Windows app setting.</summary>
public enum ThemeChoice { System, Light, Dark }

/// <summary>
/// Puts the Fluent controls, the palette and the styles into the application's resources, in that order, and swaps
/// the first two when the theme changes.  Styles reach colours through DynamicResource, so open windows redraw in
/// place.  Window title bars are told separately through DWM, which knows nothing of WPF resources.  While Windows has
/// a contrast theme on, the high-contrast palette and Fluent's high-contrast controls are used whatever is chosen, and
/// a change of contrast theme is followed at once (TDD 6.4).  Light and Dark each use a theme: the built-in palette
/// of that name, or one of the person's own, which sets some colours over its base palette (TDD 5.3, #21).
/// </summary>
public static class ThemeManager
{
    private const int FluentIndex = 0, PaletteIndex = 1, TypeIndex = 3;

    public static bool IsDark { get; private set; }

    /// <summary>True while Windows has a contrast theme on, and Vocabula uses its colours.</summary>
    public static bool IsHighContrast { get; private set; }

    public static event Action? Changed;

    /// <summary>The <c>--high-contrast</c> switch: the high-contrast palette for this run, for checking it.</summary>
    public static bool ForceHighContrast { get; set; }

    /// <summary>The person's own themes (<c>%AppData%\Vocabula\Themes</c>).</summary>
    public static ThemeStore Store { get; } = new(Path.Combine(AppSettings.Folder, "Themes"));

    private static ThemeChoice _choice = ThemeChoice.System;
    private static string _light = ThemeStore.Light, _dark = ThemeStore.Dark;
    private static bool _watching;

    /// <summary>
    /// Uses the choice: Light, Dark, or whichever Windows uses.  <paramref name="light"/> and <paramref name="dark"/>
    /// are the themes for each (an id of the person's own, or "Light" and "Dark" for the built-in ones); null keeps the
    /// one used before.  A theme that has gone is replaced by the built-in one.
    /// </summary>
    public static void Apply(ThemeChoice choice, string? light = null, string? dark = null)
    {
        _choice = choice;
        if (light is not null) _light = light;
        if (dark is not null) _dark = dark;
        WatchContrast();
        var useDark = choice switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            _ => SystemUsesDark(),
        };
        Use(Store.Load(useDark ? _dark : _light), useDark);
    }

    /// <summary>Shows a theme at once without choosing it, while it is edited (#21); <see cref="Apply"/> puts the choice back.</summary>
    public static void Preview(CustomTheme theme) => Use(theme, theme.Base == ThemeBase.Dark);

    /// <summary>The colours a built-in palette gives the keys a theme can set, as #RRGGBB or #AARRGGBB.</summary>
    public static Dictionary<string, string> BaseColours(ThemeBase themeBase)
    {
        var palette = new ResourceDictionary { Source = PaletteUri(themeBase == ThemeBase.Dark ? "Dark" : "Light") };
        var colours = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, _) in ThemeKeys.All)
            if (palette[key] is SolidColorBrush brush) colours[key] = Hex(brush.Color);
        return colours;
    }

    /// <summary>A theme's colours with its base palette's for the keys it doesn't set.</summary>
    public static Dictionary<string, string> FullColours(CustomTheme theme)
    {
        var colours = BaseColours(theme.Base);
        foreach (var (key, hex) in theme.Colours) colours[key] = hex;
        return colours;
    }

    public static string Hex(Color c) => c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Uri PaletteUri(string name) => new($"pack://application:,,,/Ui/Themes/{name}.xaml");

    /// <summary>Puts a palette in place: the high-contrast one while Windows has a contrast theme on, else the theme's.</summary>
    private static void Use(CustomTheme? theme, bool dark)
    {
        var contrast = SystemParameters.HighContrast || ForceHighContrast;
        // A theme of the person's own says whether it is light or dark.
        if (theme is not null) dark = theme.Base == ThemeBase.Dark;
        // In high contrast the title bar follows the contrast theme's window colour; otherwise the theme.
        if (contrast) dark = IsDarkColour(SystemColors.WindowColor);
        var name = contrast ? "HC" : dark ? "Dark" : "Light";

        var resources = Application.Current.Resources.MergedDictionaries;
        var fluent = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{name}.xaml"),
        };
        var palette = new ResourceDictionary { Source = PaletteUri(contrast ? "HighContrast" : dark ? "Dark" : "Light") };
        if (!contrast && theme is not null) Override(palette, theme);
        IsHighContrast = contrast;

        // The type comes after the styles, which reach it through DynamicResource; a theme's fonts apply in high contrast
        // too, as a contrast theme changes only the colours (#105).
        var type = Type(theme);
        if (resources.Count == 0)
        {
            resources.Add(fluent);
            resources.Add(palette);
            resources.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Ui/Theme.xaml") });
            resources.Add(type);
        }
        else
        {
            resources[FluentIndex] = fluent;
            resources[PaletteIndex] = palette;
            resources[TypeIndex] = type;
        }

        IsDark = dark;
        foreach (Window w in Application.Current.Windows) ApplyTitleBar(w);
        Changed?.Invoke();
    }

    /// <summary>
    /// A theme's colours over its base palette, and Fluent's accent keys worked out from the brand colours, so Fluent's
    /// own controls (focus rings, checks, selections) follow the theme (#21).
    /// </summary>
    private static void Override(ResourceDictionary palette, CustomTheme theme)
    {
        foreach (var (key, hex) in theme.Colours)
            if (ThemeKeys.IsKnown(key) && ToColour(hex) is { } colour) palette[key] = Frozen(colour);
        var full = FullColours(theme);
        foreach (var (key, hex) in ThemeContrast.Accents(full["Brand"], full["BrandHover"], full["BrandPressed"], theme.Base))
        {
            if (ToColour(hex) is not { } colour) continue;
            palette[key] = key.EndsWith("Brush", StringComparison.Ordinal) ? Frozen(colour) : colour;
        }
    }

    /// <summary>
    /// The four roles' families and every step's size (#105): the theme's where it sets them, else the defaults.  A
    /// family not installed on this computer is passed over for the default.
    /// </summary>
    private static ResourceDictionary Type(CustomTheme? theme)
    {
        var type = new ResourceDictionary();
        foreach (var role in ThemeFonts.Roles)
        {
            var font = theme?.Fonts.GetValueOrDefault(role.Name);
            var family = font?.Family is { } f && IsInstalled(f) ? f : role.DefaultFamily;
            type[role.FamilyKey] = new FontFamily(family);
            foreach (var (key, size) in ThemeFonts.Sizes(role, font?.Size ?? role.DefaultSize))
                type[key] = size;
        }
        return type;
    }

    private static HashSet<string>? _installed;

    /// <summary>The font families installed on this computer, by name, for the editor's list.</summary>
    public static IReadOnlyCollection<string> InstalledFonts =>
        _installed ??= Fonts.SystemFontFamilies.Select(f => f.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsInstalled(string family) => InstalledFonts.Contains(family.Trim());

    private static SolidColorBrush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }

    public static Color? ToColour(string? hex) =>
        ThemeFile.Normal(hex) is { } h && ColorConverter.ConvertFromString(h) is Color c ? c : null;

    /// <summary>Gives a window a dark or light title bar to match; call it once the window has a handle.</summary>
    public static void ApplyTitleBar(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            window.SourceInitialized += (_, _) => ApplyTitleBar(window);
            return;
        }
        var value = IsDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref value, sizeof(int));
    }

    /// <summary>
    /// Follows Windows turning a contrast theme on or off, or changing it, while Vocabula runs: the colours are read
    /// again with the theme chosen before.
    /// </summary>
    private static void WatchContrast()
    {
        if (_watching) return;
        _watching = true;
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
                Application.Current?.Dispatcher.BeginInvoke(() => Apply(_choice));
        };
        // A change from one contrast theme to another changes the system colours, not HighContrast.
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.Color && SystemParameters.HighContrast)
                Application.Current?.Dispatcher.BeginInvoke(() => Apply(_choice));
        };
    }

    private static bool IsDarkColour(System.Windows.Media.Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 128;

    /// <summary>Windows' "Choose your app mode" (Settings › Personalisation › Colours).</summary>
    private static bool SystemUsesDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private const int DwmUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
