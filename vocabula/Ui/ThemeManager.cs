using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Vocabula.Ui;

/// <summary>The theme the person chose in the menu; System follows the Windows app setting.</summary>
public enum ThemeChoice { System, Light, Dark }

/// <summary>
/// Puts the Fluent controls, the palette and the styles into the application's resources, in that order, and swaps
/// the first two when the theme changes.  Styles reach colours through DynamicResource, so open windows redraw in
/// place.  Window title bars are told separately through DWM, which knows nothing of WPF resources.  While Windows has
/// a contrast theme on, the high-contrast palette and Fluent's high-contrast controls are used whatever is chosen, and
/// a change of contrast theme is followed at once (TDD 6.4).
/// </summary>
public static class ThemeManager
{
    private const int FluentIndex = 0, PaletteIndex = 1;

    public static bool IsDark { get; private set; }

    /// <summary>True while Windows has a contrast theme on, and Vocabula uses its colours.</summary>
    public static bool IsHighContrast { get; private set; }

    public static event Action? Changed;

    /// <summary>The <c>--high-contrast</c> switch: the high-contrast palette for this run, for checking it.</summary>
    public static bool ForceHighContrast { get; set; }

    private static ThemeChoice _choice = ThemeChoice.System;
    private static bool _watching;

    public static void Apply(ThemeChoice choice)
    {
        _choice = choice;
        WatchContrast();
        var contrast = SystemParameters.HighContrast || ForceHighContrast;
        // In high contrast the title bar follows the contrast theme's window colour; otherwise the choice.
        var dark = contrast ? IsDarkColour(SystemColors.WindowColor) : choice switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            _ => SystemUsesDark(),
        };
        var name = contrast ? "HC" : dark ? "Dark" : "Light";

        var resources = Application.Current.Resources.MergedDictionaries;
        var fluent = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{name}.xaml"),
        };
        var palette = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Ui/Themes/{(contrast ? "HighContrast" : dark ? "Dark" : "Light")}.xaml") };
        IsHighContrast = contrast;

        if (resources.Count == 0)
        {
            resources.Add(fluent);
            resources.Add(palette);
            resources.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Ui/Theme.xaml") });
        }
        else
        {
            resources[FluentIndex] = fluent;
            resources[PaletteIndex] = palette;
        }

        IsDark = dark;
        foreach (Window w in Application.Current.Windows) ApplyTitleBar(w);
        Changed?.Invoke();
    }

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
