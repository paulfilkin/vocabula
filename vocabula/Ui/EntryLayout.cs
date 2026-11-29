using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>How much of an entry the view shows (TDD 4, #31).</summary>
public enum EntryViewKind
{
    /// <summary>Each language with its terms, nothing else.</summary>
    TermsOnly,

    /// <summary>The terms and the fields on them.</summary>
    TermFields,

    /// <summary>Everything.</summary>
    Full,
}

/// <summary>Where the entry fields go in the view and the editor (TDD 4, #31).</summary>
public enum EntryFieldsPlace
{
    Above,
    Below,

    /// <summary>A column of their own beside the languages, on the interface's trailing side.</summary>
    Beside,

    /// <summary>One folded line, opened for one entry at a time.  The editor shows them folded.</summary>
    Off,
}

/// <summary>
/// The keys folded sections are remembered by (<see cref="AppSettings.EntryFolded"/>): by kind and language name, not
/// by entry, so what is folded stays folded for the next entry.
/// </summary>
public static class FoldKeys
{
    public const string EntryFields = "Entry";

    public static string Language(string index) => "Language:" + index;

    /// <summary>The fields under the terms of one language: folding one term's fields folds them for every term.</summary>
    public static string TermFields(string index) => "TermFields:" + index;
}

/// <summary>The widths the entry's layout gives way at, in the view's own (zoomed) units (TDD 4).</summary>
public static class EntryLayoutWidths
{
    /// <summary>Below this width of the entry area, entry fields beside the languages go below them.</summary>
    public const double Beside = 560;

    /// <summary>Below this width of the languages' column, side by side languages are stacked.</summary>
    public const double SideBySide = 520;

    /// <summary>The least widths of the entry fields' column and the languages' column beside it.</summary>
    public const double FieldsColumnLeast = 200, LanguagesColumnLeast = 320;

    /// <summary>The draggable gap between the two columns.</summary>
    public const double Gap = 12;
}

/// <summary>
/// A heading that folds the section under it to one line and opens it again: a button with a chevron, by click, Enter
/// or Space.  Screen readers get it as expandable, with its state (TDD 6.4).  Without text it is the small chevron
/// beside a term, named with <paramref name="name"/>.
/// </summary>
public sealed class FoldHeading : Button
{
    private readonly System.Windows.Shapes.Path _chevron;
    private readonly TextBlock? _detail;
    private bool _folded;

    /// <param name="flag">Shown between the chevron and the text: a language's flag (#54).</param>
    public FoldHeading(string key, string text, bool folded, string? detail = null, string? name = null, FrameworkElement? flag = null)
    {
        Key = key;
        Style = UiKit.Res<Style>("FoldHeading");
        HorizontalAlignment = HorizontalAlignment.Left;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        _chevron = UiKit.Icon("ArrowDown", 12);
        row.Children.Add(_chevron);
        if (flag is not null)
        {
            flag.Margin = new Thickness(6, 0, 0, 0);
            row.Children.Add(flag);
        }
        if (text.Length > 0)
            row.Children.Add(new TextBlock { Text = text, Margin = new Thickness(6, 0, 0, 0), FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        if (detail is not null)
        {
            _detail = new TextBlock { Text = "  ·  " + detail, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            _detail.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            row.Children.Add(_detail);
        }
        Content = row;
        AutomationProperties.SetName(this, name ?? text);
        _folded = folded;
        Show();
        Click += (_, _) => Folded = !Folded;
    }

    /// <summary>The section's key in <see cref="AppSettings.EntryFolded"/>.</summary>
    public string Key { get; }

    /// <summary>Raised when the heading is folded or opened, by the person or a screen reader.</summary>
    public event Action<FoldHeading>? Toggled;

    public bool Folded
    {
        get => _folded;
        set
        {
            if (_folded == value) return;
            _folded = value;
            Show();
            (UIElementAutomationPeer.FromElement(this) as Peer)?.Raise(!value);
            Toggled?.Invoke(this);
        }
    }

    private void Show()
    {
        // Folded, the chevron points along the line (and mirrors with the interface); open, it points down.
        _chevron.Data = UiKit.Res<Geometry>(_folded ? "I.ArrowRight" : "I.ArrowDown");
        _chevron.FlowDirection = _folded ? LanguageManager.Direction : FlowDirection.LeftToRight;
        ToolTip = _folded ? Strings.Entry_UnfoldTip : Strings.Entry_FoldTip;
        if (_detail is not null) _detail.Visibility = _folded ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(FoldHeading owner) : ButtonAutomationPeer(owner), IExpandCollapseProvider
    {
        public override object GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPattern(patternInterface);

        public ExpandCollapseState ExpandCollapseState => owner.Folded ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded;

        public void Expand() => owner.Folded = false;

        public void Collapse() => owner.Folded = true;

        public void Raise(bool expanded) => RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
            expanded ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded,
            expanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
    }
}
