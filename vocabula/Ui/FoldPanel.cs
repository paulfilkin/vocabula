using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>Which way a panel folds: towards the start or the end edge (left and right in a left-to-right interface).</summary>
public enum FoldSide { Start, End }

/// <summary>
/// A panel that can be folded to a narrow strip to make room for the others (TDD 4.1).  Open, it is a card with a header
/// row (icon, title, the panel's own controls, the remove and fold buttons) above its body; folded, it is a strip with
/// the icon and the title written downwards, which is one button that opens it again.  For assistive technology the
/// panel is a pane named with its title.  Ported from Mycelia's FoldPanel, with the text from the resources, the strip
/// reachable from the keyboard, and focus kept when the panel folds.
/// </summary>
public sealed class FoldPanel : Border
{
    public const double HeaderHeight = 48;

    /// <summary>The commands that fold or open, and close, the panel with the focus (handled by the main window; TDD 4.4).</summary>
    public const string FoldKeys = "Window.FoldPanel", CloseKeys = "Window.ClosePanel";

    /// <summary>A button's tooltip with its command's shortcut, and the shortcut for screen readers.</summary>
    private static void Keys(Button button, string text, string command)
    {
        AutomationProperties.SetName(button, text);
        Shortcuts.Show(button, command, text);
    }
    public const double StripWidth = 36;

    private bool _built;
    private bool _folded;
    private readonly ContentControl _bodyHost = new() { Focusable = false };
    private readonly Region _region = new();
    private FrameworkElement? _open;
    private Button? _strip;
    private Button? _foldButton;

    public FoldPanel()
    {
        Style = UiKit.Res<Style>("Panel");
        ClipToBounds = true;
        Child = _region;
    }

    /// <summary>The name the panel's width and state are kept under in the settings, after its layout's key.</summary>
    public string Key { get; set; } = "";

    public string Title { get; set; } = "";

    /// <summary>The icon's key without "I." (UiKit.Icon).</summary>
    public string Icon { get; set; } = "Termbase";

    public FoldSide Side { get; set; } = FoldSide.Start;

    /// <summary>The panel's own controls, at the end of its header.</summary>
    public UIElement? HeaderTools { get; set; }

    public UIElement? Body
    {
        get => _bodyHost.Content as UIElement;
        set => _bodyHost.Content = value;
    }

    /// <summary>The width when open: pixels, or "*" for the panel that takes what is left.</summary>
    public GridLength Size { get; set; } = new(1, GridUnitType.Star);

    /// <summary>The narrowest the panel may be when open.</summary>
    public double MinSize { get; set; } = 220;

    /// <summary>Whether the panel can be folded at all (the last open panel of a layout can't).</summary>
    public bool CanFold { get; set; } = true;

    /// <summary>Whether the panel has a button that removes it from its layout (<see cref="RemoveRequested"/>).</summary>
    public bool CanRemove { get; set; }

    /// <summary>
    /// A panel that holds work of the moment, such as a check's findings (#91): removed when the layout starts, and
    /// whether it is on show isn't remembered.
    /// </summary>
    public bool Transient { get; set; }

    /// <summary>Whether the remove button is offered now: not on the last panel of a layout on show.</summary>
    public bool RemoveAllowed { get; set; } = true;

    public bool IsFolded => _folded;

    /// <summary>The person folded or opened the panel (not raised for folds made to find room).</summary>
    public event Action? FoldToggled;

    /// <summary>The panel was folded or opened, by the person or to find room.</summary>
    public event Action? FoldedChanged;

    /// <summary>The person pressed the panel's remove button.</summary>
    public event Action? RemoveRequested;

    public void EnsureBuilt()
    {
        if (_built) return;
        _built = true;
        _open = BuildOpen();
        _strip = BuildStrip();
        _region.Content = _folded ? _strip : _open;
        AutomationProperties.SetName(_region, Title);
    }

    public void SetFolded(bool folded, bool byPerson = false)
    {
        EnsureBuilt();
        if (folded && !CanFold) return;
        if (_folded == folded) return;
        // Folding a panel that holds the keyboard focus moves it to the strip, so it isn't lost.
        var hadFocus = IsKeyboardFocusWithin;
        _folded = folded;
        _region.Content = folded ? _strip : _open;
        FoldedChanged?.Invoke();
        if (byPerson) FoldToggled?.Invoke();
        if (hadFocus || byPerson)
            Dispatcher.BeginInvoke(() => { if (folded) _strip?.Focus(); else if (byPerson) FocusInside(); }, DispatcherPriority.Input);
    }

    /// <summary>
    /// Moves the keyboard focus into the panel: the strip when folded, otherwise the first control of its body, or
    /// its fold button when the body has none.
    /// </summary>
    public void FocusInside()
    {
        EnsureBuilt();
        if (_folded)
        {
            _strip?.Focus();
            return;
        }
        if (_bodyHost.Content is UIElement body && body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)) && _bodyHost.IsKeyboardFocusWithin)
            return;
        _foldButton?.Focus();
    }

    /// <summary>Shows or hides the fold and remove buttons after <see cref="CanFold"/> or <see cref="RemoveAllowed"/> changes.</summary>
    public void RefreshFoldButtons()
    {
        if (_foldButton is not null) _foldButton.Visibility = CanFold ? Visibility.Visible : Visibility.Collapsed;
        if (_removeButton is not null) _removeButton.Visibility = RemoveAllowed ? Visibility.Visible : Visibility.Collapsed;
    }

    private Button? _removeButton;

    /// <summary>An arrow pointing the way the panel moves: towards its edge to fold, away from it to open.</summary>
    private FrameworkElement Arrow(bool opening, double size = 17)
    {
        var towardsStart = (Side == FoldSide.Start) != opening;
        var icon = UiKit.Icon(towardsStart ? "ArrowLeft" : "ArrowRight", size);
        // Start and end swap sides in a right-to-left interface, and so does the arrow.
        icon.FlowDirection = LanguageManager.Direction;
        return icon;
    }

    private FrameworkElement BuildOpen()
    {
        var header = new DockPanel { Height = HeaderHeight, Margin = new Thickness(16, 0, 8, 0), LastChildFill = true };
        var end = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (HeaderTools is FrameworkElement tools)
        {
            tools.VerticalAlignment = VerticalAlignment.Center;
            end.Children.Add(tools);
        }
        if (CanRemove)
        {
            _removeButton = UiKit.IconButton("Close", string.Format(Strings.Pn_Close, Title), (_, _) => RemoveRequested?.Invoke(), 15);
            Keys(_removeButton, string.Format(Strings.Pn_Close, Title), CloseKeys);
            _removeButton.Visibility = RemoveAllowed ? Visibility.Visible : Visibility.Collapsed;
            end.Children.Add(_removeButton);
        }
        var hide = string.Format(Strings.Pn_Fold, Title);
        _foldButton = new Button { Style = UiKit.Res<Style>("IconButton"), Content = Arrow(opening: false) };
        Keys(_foldButton, hide, FoldKeys);
        _foldButton.Click += (_, _) => SetFolded(true, byPerson: true);
        _foldButton.Visibility = CanFold ? Visibility.Visible : Visibility.Collapsed;
        end.Children.Add(_foldButton);
        DockPanel.SetDock(end, Dock.Right);
        header.Children.Add(end);

        var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = UiKit.Icon(Icon, 17);
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Brand");
        title.Children.Add(icon);
        title.Children.Add(new TextBlock { Text = Title, Style = UiKit.Res<Style>("H3"), Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        header.Children.Add(title);

        var panel = new DockPanel();
        var headerBorder = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = header };
        headerBorder.SetResourceReference(BorderBrushProperty, "Border");
        DockPanel.SetDock(headerBorder, Dock.Top);
        panel.Children.Add(headerBorder);
        panel.Children.Add(_bodyHost);
        return panel;
    }

    /// <summary>The folded panel: one button, so the keyboard and screen readers reach it like any other.</summary>
    private Button BuildStrip()
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 8) };
        var arrow = Arrow(opening: true);
        arrow.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(arrow);
        var icon = UiKit.Icon(Icon, 17);
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Brand");
        icon.Margin = new Thickness(0, 12, 0, 10);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(icon);
        stack.Children.Add(new TextBlock
        {
            Text = Title,
            Style = UiKit.Res<Style>("H3"),
            HorizontalAlignment = HorizontalAlignment.Center,
            LayoutTransform = new RotateTransform(90),
        });
        var show = string.Format(Strings.Pn_Show, Title);
        var strip = new Button
        {
            Style = UiKit.Res<Style>("GhostButton"),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Content = stack,
        };
        Keys(strip, show, FoldKeys);
        strip.Click += (_, _) => SetFolded(false, byPerson: true);
        return strip;
    }

    /// <summary>The panel's content, which assistive technology sees as a pane named with the panel's title.</summary>
    private sealed class Region : ContentControl
    {
        public Region() => Focusable = false;

        protected override AutomationPeer OnCreateAutomationPeer() => new RegionPeer(this);

        private sealed class RegionPeer(Region owner) : FrameworkElementAutomationPeer(owner)
        {
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;
            protected override string GetClassNameCore() => "FoldPanel";
            protected override bool IsControlElementCore() => true;
        }
    }
}

/// <summary>
/// Panels side by side with a 12 px gap that is a drag handle between two open panels (TDD 4.1).  The panel whose
/// <see cref="FoldPanel.Size"/> is "*" takes what is left; when it is folded the nearest open panel takes its place.
/// Folded panels, removed panels and the widths dragged to are kept in the settings under <see cref="LayoutKey"/>.
/// When the space is narrower than the open panels need, panels fold from the start until they fit, so nothing is cut
/// off.  Ported from Mycelia's FoldLayout.
/// </summary>
public sealed class FoldLayout : Grid
{
    public const double Gap = 12;

    private readonly AppSettings _settings;
    private readonly List<FoldPanel> _panels = [];
    private readonly List<GridSplitter> _splitters = [];
    private readonly Dictionary<FoldPanel, double> _widths = [];
    private readonly HashSet<FoldPanel> _removed = [];
    private bool _fitting;

    public FoldLayout(AppSettings settings, string layoutKey)
    {
        _settings = settings;
        LayoutKey = layoutKey;
    }

    /// <summary>The name the layout is kept under in the settings ("Termbases").</summary>
    public string LayoutKey { get; }

    public IReadOnlyList<FoldPanel> Panels => _panels;

    /// <summary>The panels on show (not removed), in order.</summary>
    public IEnumerable<FoldPanel> Shown => _panels.Where(p => !_removed.Contains(p));

    public void SetPanels(params FoldPanel[] panels)
    {
        Children.Clear();
        ColumnDefinitions.Clear();
        _panels.Clear();
        _splitters.Clear();
        for (var i = 0; i < panels.Length; i++)
        {
            var panel = panels[i];
            panel.EnsureBuilt();
            if (i > 0)
            {
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
                var splitter = new GridSplitter { Width = Gap, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, Focusable = false };
                splitter.DragCompleted += (_, _) => SaveWidths();
                SetColumn(splitter, ColumnDefinitions.Count - 1);
                Children.Add(splitter);
                _splitters.Add(splitter);
            }
            ColumnDefinitions.Add(new ColumnDefinition());
            SetColumn(panel, ColumnDefinitions.Count - 1);
            Children.Add(panel);
            _panels.Add(panel);
            if (panel.Size.IsAbsolute) _widths[panel] = panel.Size.Value;
            panel.FoldedChanged += UpdateColumns;
            panel.FoldToggled += SaveFolds;
            panel.RemoveRequested += () => SetShown(panel, false);
        }
        ApplySaved();
    }

    private string KeyFor(FoldPanel panel) => $"{LayoutKey}.{(panel.Key.Length > 0 ? panel.Key : panel.Title)}";

    public bool IsShown(FoldPanel panel) => !_removed.Contains(panel);

    /// <summary>
    /// Removes a panel from the layout or brings it back (open), and remembers which.  A panel brought back takes the
    /// keyboard focus unless <paramref name="focus"/> is false (a shortcut that puts the focus somewhere itself).
    /// </summary>
    public void SetShown(FoldPanel panel, bool shown, bool focus = true)
    {
        if (shown == IsShown(panel)) return;
        var hadFocus = panel.IsKeyboardFocusWithin;
        if (shown)
        {
            _removed.Remove(panel);
            panel.SetFolded(false);
        }
        else
        {
            // At least one panel stays, and one of those on show stays open.
            if (Shown.Count() <= 1) return;
            _removed.Add(panel);
            if (Shown.All(p => p.IsFolded)) Shown.Last().SetFolded(false);
        }
        if (!panel.Transient)
        {
            _settings.HiddenPanels.Remove(KeyFor(panel));
            if (!shown) _settings.HiddenPanels.Add(KeyFor(panel));
            _settings.Save();
        }
        UpdateColumns();
        if (shown && focus) Dispatcher.BeginInvoke(panel.FocusInside, DispatcherPriority.Input);
        else if (hadFocus) Dispatcher.BeginInvoke(() => Shown.FirstOrDefault()?.FocusInside(), DispatcherPriority.Input);
        ShownChanged?.Invoke();
    }

    /// <summary>A panel was removed or brought back.</summary>
    public event Action? ShownChanged;

    private void ApplySaved()
    {
        foreach (var panel in _panels)
        {
            if (_settings.PanelWidths.TryGetValue(KeyFor(panel), out var width) && panel.Size.IsAbsolute)
                _widths[panel] = Math.Max(panel.MinSize, width);
            panel.SetFolded(_settings.FoldedPanels.Contains(KeyFor(panel)));
            if (panel.Transient || _settings.HiddenPanels.Contains(KeyFor(panel))) _removed.Add(panel);
        }
        if (_panels.Count > 0 && !Shown.Any()) _removed.RemoveWhere(p => !p.Transient);
        // At least one panel stays open.
        if (Shown.Any() && Shown.All(p => p.IsFolded)) Shown.Last().SetFolded(false);
        UpdateColumns();
    }

    private IEnumerable<FoldPanel> OpenPanels => Shown.Where(p => !p.IsFolded);

    /// <summary>The panel that takes the space left over: the "*" panel, or the nearest open one when it is folded.</summary>
    private FoldPanel? Fill()
    {
        var shown = Shown.ToList();
        if (!OpenPanels.Any()) return null;
        var star = shown.FirstOrDefault(p => !p.Size.IsAbsolute) ?? shown[^1];
        if (!star.IsFolded) return star;
        var at = shown.IndexOf(star);
        return shown.Skip(at + 1).FirstOrDefault(p => !p.IsFolded) ?? shown.Take(at).LastOrDefault(p => !p.IsFolded);
    }

    /// <summary>The width last offered to the layout; panels give up width down to their least to fit it.</summary>
    private double _available = double.PositiveInfinity;

    /// <summary>
    /// The width each open panel other than the fill gets: the width it was given or dragged to, less a share of what
    /// doesn't fit, never below its least.  Shares follow how much each can give.
    /// </summary>
    private Dictionary<FoldPanel, double> FittedWidths(FoldPanel? fill)
    {
        var widths = OpenPanels.Where(p => p != fill)
            .ToDictionary(p => p, p => Math.Max(p.MinSize, _widths.TryGetValue(p, out var w) ? w : p.MinSize));
        if (double.IsInfinity(_available)) return widths;
        var shown = Shown.ToList();
        var need = widths.Values.Sum() + (fill?.MinSize ?? 0)
                   + shown.Count(p => p.IsFolded) * FoldPanel.StripWidth + Gap * Math.Max(0, shown.Count - 1);
        var excess = need - _available;
        var slack = widths.Sum(p => p.Value - p.Key.MinSize);
        if (excess <= 0 || slack <= 0) return widths;
        var share = Math.Min(1, excess / slack);
        foreach (var panel in widths.Keys.ToList())
            widths[panel] -= (widths[panel] - panel.MinSize) * share;
        return widths;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (!double.IsInfinity(constraint.Width) && Math.Abs(constraint.Width - _available) > 0.5)
        {
            _available = constraint.Width;
            UpdateColumns();
        }
        // Too narrow for the open panels even at their least: fold some after this pass rather than cut the last one
        // off.  Checked here, because arrange is handed at least the desired width and never sees the shortfall.
        if (!_fitting && IsVisible && !double.IsInfinity(_available) && MinimumWidth > _available + 0.5)
        {
            _fitting = true;
            Dispatcher.BeginInvoke(() => { FoldToFit(_available); _fitting = false; }, DispatcherPriority.Render);
        }
        return base.MeasureOverride(constraint);
    }

    private void UpdateColumns()
    {
        var fill = Fill();
        var fitted = FittedWidths(fill);
        var open = OpenPanels.Count();
        for (var i = 0; i < _panels.Count; i++)
        {
            var panel = _panels[i];
            var column = ColumnDefinitions[i * 2];
            if (_removed.Contains(panel))
            {
                panel.Visibility = Visibility.Collapsed;
                column.MinWidth = 0;
                SetWidth(column, new GridLength(0));
                continue;
            }
            panel.Visibility = Visibility.Visible;
            if (panel.IsFolded)
            {
                column.MinWidth = 0;
                SetWidth(column, new GridLength(FoldPanel.StripWidth));
            }
            else if (panel == fill)
            {
                column.MinWidth = panel.MinSize;
                SetWidth(column, new GridLength(1, GridUnitType.Star));
            }
            else
            {
                column.MinWidth = panel.MinSize;
                SetWidth(column, new GridLength(Math.Round(fitted[panel])));
            }
            // The last open panel can't be folded, nor the last panel removed: something must stay on show.
            panel.CanFold = panel.IsFolded || open > 1;
            panel.RemoveAllowed = Shown.Count() > 1;
        }
        // A gap follows each panel but the last shown one; a drag handle only between two open panels.
        var shown = Shown.ToList();
        for (var i = 0; i < _splitters.Count; i++)
        {
            var gapColumn = ColumnDefinitions[i * 2 + 1];
            var before = _panels.Take(i + 1).LastOrDefault(IsShown);
            var after = _panels.Skip(i + 1).FirstOrDefault(IsShown);
            var needed = before is not null && after is not null && IsShown(_panels[i + 1]);
            SetWidth(gapColumn, new GridLength(needed ? Gap : 0));
            var both = needed && !before!.IsFolded && !after!.IsFolded;
            _splitters[i].IsEnabled = both;
            // Hidden rather than collapsed: the gap stays, without a grip that does nothing.
            _splitters[i].Visibility = both ? Visibility.Visible : Visibility.Hidden;
            _splitters[i].Cursor = both ? Cursors.SizeWE : null;
        }
        foreach (var panel in _panels) panel.RefreshFoldButtons();
    }

    /// <summary>Sets a column's width only when it changes, so fitting during measure settles at once.</summary>
    private static void SetWidth(ColumnDefinition column, GridLength width)
    {
        if (!column.Width.Equals(width)) column.Width = width;
    }

    /// <summary>The width the panels need as they are: open panels at their least, folded ones as strips, and the gaps.</summary>
    public double MinimumWidth
    {
        get
        {
            var shown = Shown.ToList();
            return shown.Sum(p => p.IsFolded ? FoldPanel.StripWidth : p.MinSize) + Gap * Math.Max(0, shown.Count - 1);
        }
    }

    /// <summary>
    /// Folds panels until the open ones fit the width, never the one that fills and never the last open one: first
    /// those that fold towards the end (from the end), then those that fold towards the start (from the start).  In
    /// the Termbases workspace the details go before the list of termbases.
    /// </summary>
    public void FoldToFit(double width)
    {
        while (MinimumWidth > width + 0.5)
        {
            var fill = Fill();
            var candidate = OpenPanels.LastOrDefault(p => p != fill && p.Side == FoldSide.End)
                            ?? OpenPanels.FirstOrDefault(p => p != fill);
            if (candidate is null || OpenPanels.Count() <= 1) break;
            candidate.SetFolded(true);
        }
    }

    private void SaveWidths()
    {
        var fill = Fill();
        for (var i = 0; i < _panels.Count; i++)
        {
            var panel = _panels[i];
            if (_removed.Contains(panel) || panel.IsFolded || panel == fill) continue;
            var width = ColumnDefinitions[i * 2].ActualWidth;
            _widths[panel] = width;
            _settings.PanelWidths[KeyFor(panel)] = Math.Round(width);
        }
        // The fill panel's width follows the others; keep the columns as they are rather than the drag's star values.
        UpdateColumns();
        _settings.Save();
    }

    private void SaveFolds()
    {
        foreach (var panel in _panels)
        {
            _settings.FoldedPanels.Remove(KeyFor(panel));
            if (panel.IsFolded) _settings.FoldedPanels.Add(KeyFor(panel));
        }
        _settings.Save();
    }
}
