using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Vocabula.Ui;

/// <summary>Small building blocks for screens put together in code.  Colours are set as resource references, so
/// they follow a theme change.</summary>
public static class UiKit
{
    /// <summary>
    /// The window to own one opened from <paramref name="element"/> (#44): the window it is in, or vocabula's main window
    /// when it isn't in one (a workspace not on screen, such as Termbases while Extract is shown).  An owned window opens
    /// centred over its owner, on its monitor, and stays above it; one without an owner opens where Windows puts it.
    /// </summary>
    /// <summary>
    /// A secret's box with its saved value shown masked over it while it is empty (#51): <paramref name="mask"/> is drawn
    /// in the muted colour and ignores the pointer, so typing replaces the saved value; the value itself is never put in
    /// the box.  Set the mask's text to <c>SecretStore.Mask</c> of the saved value, or empty when there is none.
    /// </summary>
    public static Grid SecretBox(PasswordBox box, TextBlock mask)
    {
        mask.IsHitTestVisible = false;
        mask.VerticalAlignment = VerticalAlignment.Center;
        mask.HorizontalAlignment = HorizontalAlignment.Left;
        mask.Margin = new Thickness(11, 0, 11, 0);
        mask.FlowDirection = FlowDirection.LeftToRight;
        mask.Themed(TextBlock.ForegroundProperty, "Muted");
        box.PasswordChanged += (_, _) => mask.Visibility = box.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        return new Grid { HorizontalAlignment = HorizontalAlignment.Left, Children = { box, mask } };
    }

    public static Window? OwnerOf(DependencyObject element) =>
        Window.GetWindow(element) ?? (Application.Current?.MainWindow is { IsLoaded: true } main ? main : null);

    public static T Res<T>(string key) => (T)Application.Current.FindResource(key);

    /// <summary>
    /// A window's text in the interface font and size, following the theme while it is open (#105).  Every window sets
    /// this in its constructor.
    /// </summary>
    public static void Typeface(Window window)
    {
        window.SetResourceReference(Control.FontFamilyProperty, "UiFont");
        window.SetResourceReference(Control.FontSizeProperty, "UiFontSize");
    }

    /// <summary>Makes <paramref name="property"/> follow the theme's brush <paramref name="key"/>.</summary>
    public static T Themed<T>(this T element, DependencyProperty property, string key) where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }

    public static System.Windows.Shapes.Path Icon(string key, double size = 18)
    {
        return new System.Windows.Shapes.Path
        {
            Data = Res<Geometry>("I." + key),
            Width = size,
            Height = size,
            Style = Res<Style>("Icon"),
        };
    }

    public static StackPanel IconText(string icon, string text, double size = 16)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(Icon(icon, size));
        sp.Children.Add(new TextBlock { Text = text, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }

    public static Button Button(string style, string text, RoutedEventHandler click, string? icon = null, string? tooltip = null)
    {
        var b = new Button
        {
            Style = Res<Style>(style),
            Content = icon is null ? text : IconText(icon, text),
            ToolTip = tooltip,
        };
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        b.Click += click;
        return b;
    }

    /// <summary>
    /// Makes the icon inside <paramref name="element"/> follow the interface's direction: for icons that point a way
    /// (Back, Forward, swap), which a right-to-left interface mirrors.  Other icons never mirror (the Icon style).
    /// </summary>
    public static T Directional<T>(this T element) where T : ContentControl
    {
        if (element.Content is System.Windows.Shapes.Path path) path.FlowDirection = LanguageManager.Direction;
        return element;
    }

    public static Button IconButton(string icon, string tooltip, RoutedEventHandler click, double size = 17)
    {
        var b = new Button { Style = Res<Style>("IconButton"), Content = Icon(icon, size), ToolTip = tooltip };
        System.Windows.Automation.AutomationProperties.SetName(b, tooltip);
        b.Click += click;
        return b;
    }

    public static TextBlock Text(string text, string? style = null)
    {
        var t = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
        if (style is not null) t.Style = Res<Style>(style);
        return t;
    }

    /// <summary>A centred icon, title and text for an empty view.</summary>
    public static FrameworkElement EmptyState(string icon, string title, string text)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
        var ic = Icon(icon, 44);
        ic.HorizontalAlignment = HorizontalAlignment.Center;
        ic.Stroke = null;
        ic.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "BorderStrong");
        sp.Children.Add(ic);
        sp.Children.Add(new TextBlock { Text = title, Style = Res<Style>("H2"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 6) });
        sp.Children.Add(new TextBlock { Text = text, Style = Res<Style>("Caption"), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 380, TextTrimming = TextTrimming.None });
        return sp;
    }
}

/// <summary>
/// Content that assistive technology sees as a group with a name (such as one termbase's details), where a plain
/// panel would not be announced at all.
/// </summary>
public sealed class NamedGroup : ContentControl
{
    public NamedGroup(string name)
    {
        Focusable = false;
        System.Windows.Automation.AutomationProperties.SetName(this, name);
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(NamedGroup owner) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(owner)
    {
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() =>
            System.Windows.Automation.Peers.AutomationControlType.Group;
        protected override string GetClassNameCore() => "NamedGroup";
        protected override bool IsControlElementCore() => true;
    }
}
