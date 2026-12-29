using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// The interface language.  Set once at start-up, before any window is made: a change in the menu takes effect at
/// the next start.  Only the interface culture changes; dates and numbers keep following Windows' regional settings
/// (<see cref="CultureInfo.CurrentCulture"/> is left alone).  Arabic and Hebrew lay the interface out right to left.
/// </summary>
public static class LanguageManager
{
    /// <summary>The interface languages, each with its own name for itself.  English is the neutral resources.</summary>
    public static readonly (string Code, string Name)[] Languages =
    [
        ("en", "English"),
        ("de", "Deutsch"),
        ("es", "Español"),
        ("fr", "Français"),
        ("it", "Italiano"),
        ("ja", "日本語"),
        ("ko", "한국어"),
        ("ru", "Русский"),
        ("zh-CN", "中文(简体)"),
        ("ar", "العربية"),
        ("he", "עברית"),
    ];

    /// <summary>The interface culture in use.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en");

    public static bool IsRightToLeft => Culture.TextInfo.IsRightToLeft;

    /// <summary>The interface's flow direction.</summary>
    public static FlowDirection Direction => IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>Options for message boxes, which Windows draws and WPF doesn't mirror.</summary>
    public static MessageBoxOptions MessageOptions => IsRightToLeft ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : MessageBoxOptions.None;

    /// <summary>
    /// Chooses the interface language: <paramref name="choice"/> (a code from <see cref="Languages"/>), or with none
    /// the Windows display language when Vocabula has it, otherwise English.  Call once, before the first window.
    /// </summary>
    public static void Apply(string? choice)
    {
        Culture = Match(choice) ?? Match(CultureInfo.InstalledUICulture.Name) ?? CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentUICulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        Strings.Culture = Culture;
    }

    /// <summary>
    /// Gives a window the interface's direction and xml:lang (so Windows' font fallback picks the right glyphs for
    /// Japanese and Chinese).  Every window calls it in its constructor; menus and tooltips take the direction of the
    /// element they belong to.
    /// </summary>
    public static void Prepare(Window window)
    {
        window.FlowDirection = Direction;
        window.Language = XmlLanguage.GetLanguage(Culture.IetfLanguageTag);
        // Digits as Windows formats them (its regional settings), not replaced with the interface language's own.
        System.Windows.Media.NumberSubstitution.SetSubstitution(window, System.Windows.Media.NumberSubstitutionMethod.European);
    }

    /// <summary>
    /// Termbase data (a name, a term, a value) put into an interface string.  In a right-to-left interface, data that
    /// reads left to right is given a left-to-right mark at each end, so "English (EN-US)" or a Latin name inside
    /// Arabic or Hebrew text keeps its order and its brackets.  (WPF ignores the embedding controls LRE and PDF.)
    /// Unchanged otherwise.
    /// </summary>
    public static string Data(string? text)
    {
        if (string.IsNullOrEmpty(text) || !IsRightToLeft) return text ?? "";
        return DirectionOfText(text, FlowDirection.LeftToRight) == FlowDirection.LeftToRight ? '‎' + text + '‎' : text;
    }

    /// <summary>A text block showing termbase data on its own (a name, a description): it reads in its text's
    /// direction and stays at the start of its row.</summary>
    public static T OwnDirection<T>(this T block) where T : TextBlock
    {
        if (DirectionOfText(block.Text, Direction) != Direction)
        {
            block.FlowDirection = DirectionOfText(block.Text, Direction);
            block.HorizontalAlignment = HorizontalAlignment.Left;
        }
        return block;
    }

    /// <summary>The interface language for a culture name: the same language, and for Chinese only Simplified.</summary>
    public static CultureInfo? Match(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        CultureInfo culture;
        try
        {
            culture = CultureInfo.GetCultureInfo(name.Trim());
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
        foreach (var (code, _) in Languages)
        {
            var candidate = CultureInfo.GetCultureInfo(code);
            if (candidate.TwoLetterISOLanguageName != culture.TwoLetterISOLanguageName) continue;
            // Chinese: zh-CN, zh-SG and zh-Hans are Simplified; zh-TW, zh-HK and zh-Hant are not offered.
            if (code == "zh-CN" && !IsSimplified(culture)) continue;
            return candidate;
        }
        return null;
    }

    private static bool IsSimplified(CultureInfo c)
    {
        for (var x = c; !string.IsNullOrEmpty(x.Name); x = x.Parent)
            if (x.Name is "zh-Hans" or "zh-CN" or "zh-SG" or "zh-CHS") return true;
        return c.Name == "zh";
    }

    /// <summary>The direction of a termbase language, by its code (EN-GB, AR-SA…); left to right when unknown.</summary>
    public static FlowDirection DirectionOf(string locale) =>
        Terminology.Languages.MultiTermLocales.ToCulture(locale)?.TextInfo.IsRightToLeft == true ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>The xml:lang of a termbase language, so its text is drawn with that language's glyphs; null when unknown.</summary>
    public static XmlLanguage? XmlLanguageOf(string locale) =>
        Terminology.Languages.MultiTermLocales.ToCulture(locale) is { } c ? XmlLanguage.GetLanguage(c.IetfLanguageTag) : null;

    /// <summary>
    /// The direction of a piece of text by its first strongly directional letter (Hebrew, Arabic and the like right to
    /// left, other letters left to right); <paramref name="fallback"/> when it has none.
    /// </summary>
    public static FlowDirection DirectionOfText(string? text, FlowDirection fallback)
    {
        if (string.IsNullOrEmpty(text)) return fallback;
        foreach (var ch in text)
        {
            if (TextDirection.IsRightToLeft(ch)) return FlowDirection.RightToLeft;
            if (char.IsLetter(ch)) return FlowDirection.LeftToRight;
        }
        return fallback;
    }

    /// <summary>
    /// The direction of a longer text (a reply, a question) by most of its letters, as it may begin with a term in another
    /// language (<see cref="TextDirection.MostlyRightToLeft"/>, #141); left to right without letters, which keeps figures in order.
    /// </summary>
    public static FlowDirection DirectionOfMost(string? text) =>
        TextDirection.MostlyRightToLeft(text) == true ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>
    /// Text that is data in a language of its own (a term, a segment, a name): drawn in that direction, and aligned to
    /// the interface's start edge when it differs from the interface's, as the entry view does.
    /// </summary>
    public static TextBlock InDirection(this TextBlock block, FlowDirection direction)
    {
        block.FlowDirection = direction;
        if (direction != Direction) block.TextAlignment = TextAlignment.Right;
        return block;
    }

    /// <summary>
    /// A file path or web address, which reads left to right in any interface.  Placed at the start of its row
    /// (Left in a mirrored parent is the right-hand side), so it lines up with the text around it.
    /// </summary>
    public static T LeftToRight<T>(this T element) where T : FrameworkElement
    {
        element.FlowDirection = FlowDirection.LeftToRight;
        if (element is TextBlock) element.HorizontalAlignment = HorizontalAlignment.Left;
        return element;
    }
}
