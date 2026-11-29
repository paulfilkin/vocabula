using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Vocabula.Terminology.Languages;

namespace Vocabula.Ui;

/// <summary>
/// The flag beside a language (#54): a flag from the open flag-icons set (Docs/Design/Flags, MIT licence), drawn from
/// the WPF drawings tools/FlagConvert makes of it (Ui/Flags, embedded as "Flags.&lt;name&gt;"), or a small badge with the
/// language's code where no flag fits (<see cref="LanguageFlags"/>).  Never the only cue: the language's name and code
/// always show beside it, so screen readers pass over it.
/// </summary>
public static class LanguageFlag
{
    private static readonly Dictionary<string, DrawingImage?> Cache = new(StringComparer.Ordinal);
    private static bool _show = true;

    /// <summary>Whether flags are shown (Settings › Entry view, <see cref="AppSettings.ShowFlags"/>).</summary>
    public static bool Show
    {
        get => _show;
        set
        {
            if (_show == value) return;
            _show = value;
            Changed?.Invoke();
        }
    }

    /// <summary>Raised when flags are turned on or off, so lists showing languages draw them again.</summary>
    public static event Action? Changed;

    /// <summary>The flag or badge for a termbase language code, or null when flags are turned off.</summary>
    public static FrameworkElement? For(string locale, double height = 12)
    {
        if (!Show) return null;
        FrameworkElement element = Image(locale) is { } image ? Flag(image, height) : Badge(locale, height);
        // Pictures read left to right in every interface.
        element.FlowDirection = FlowDirection.LeftToRight;
        element.VerticalAlignment = VerticalAlignment.Center;
        element.SnapsToDevicePixels = true;
        return element;
    }

    /// <summary>A language's name with its flag before it (or just the name when flags are off), for lists.</summary>
    public static FrameworkElement WithName(string locale, string name)
    {
        var text = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
        if (For(locale) is not { } flag) return text;
        flag.Margin = new Thickness(0, 0, 6, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(flag);
        row.Children.Add(text);
        return row;
    }

    /// <summary>
    /// For a list item holding a <see cref="LanguageChoice"/>: its flag and name, made afresh wherever it is shown, so
    /// a drop-down's closed box draws its own copy rather than borrowing the item's.
    /// </summary>
    public static readonly DataTemplate ChoiceTemplate = MakeChoiceTemplate();

    private static DataTemplate MakeChoiceTemplate()
    {
        var template = new DataTemplate(typeof(LanguageChoice)) { VisualTree = new FrameworkElementFactory(typeof(LanguageLabel)) };
        template.Seal();
        return template;
    }

    private static FrameworkElement Flag(ImageSource image, double height)
    {
        // A thin edge, so white flags show on light panels; inside it the flag in its 4:3 box.
        var edge = new Unread
        {
            BorderThickness = new Thickness(0.5),
            Child = new Image { Source = image, Width = height * 4 / 3, Height = height, Stretch = Stretch.Fill },
        };
        edge.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");
        return edge;
    }

    private static FrameworkElement Badge(string locale, double height)
    {
        var text = new TextBlock
        {
            Text = LanguageFlags.Badge(locale),
            FontSize = height * 0.72,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var badge = new Unread
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            MinWidth = height * 4 / 3 + 1,
            Height = height + 1,
            Padding = new Thickness(2, 0, 2, 0),
            Child = text,
        };
        badge.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");
        return badge;
    }

    /// <summary>A border screen readers pass over, with all it holds: the name and code beside it say the same.</summary>
    private sealed class Unread : Border
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer(Unread owner) : FrameworkElementAutomationPeer(owner)
        {
            protected override List<AutomationPeer>? GetChildrenCore() => null;

            protected override bool IsControlElementCore() => false;

            protected override bool IsContentElementCore() => false;
        }
    }

    /// <summary>The flag's drawing, read once and kept; null when there is none for the language or the set lacks it.</summary>
    private static DrawingImage? Image(string locale)
    {
        if (LanguageFlags.Flag(locale) is not { } name) return null;
        if (Cache.TryGetValue(name, out var cached)) return cached;
        DrawingImage? image = null;
        using (var stream = typeof(LanguageFlag).Assembly.GetManifestResourceStream("Flags." + name))
        {
            if (stream is not null)
            {
                try
                {
                    image = new DrawingImage((Drawing)XamlReader.Load(stream));
                    image.Freeze();
                }
                catch (Exception e) when (e is XamlParseException or InvalidCastException)
                {
                    Core.Log.Error($"Flag {name} could not be read", e);
                }
            }
        }
        Cache[name] = image;
        return image;
    }
}

/// <summary>A language in a list: its name (which screen readers and type-ahead read, through ToString) and code.</summary>
public sealed record LanguageChoice(string Name, string Locale)
{
    public override string ToString() => Name;
}

/// <summary>The flag and name of the <see cref="LanguageChoice"/> it is given as data, drawn again when flags are turned on or off.</summary>
public sealed class LanguageLabel : ContentControl
{
    public LanguageLabel()
    {
        Focusable = false;
        IsTabStop = false;
        DataContextChanged += (_, _) => Draw();
        // Followed only while shown, so lists thrown away aren't kept alive by the static event.
        Loaded += (_, _) => { LanguageFlag.Changed += Draw; Draw(); };
        Unloaded += (_, _) => LanguageFlag.Changed -= Draw;
    }

    private void Draw() =>
        Content = DataContext is LanguageChoice c ? LanguageFlag.WithName(c.Locale, c.Name) : null;
}
