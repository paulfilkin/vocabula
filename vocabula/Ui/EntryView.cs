using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Vocabula.Resources;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// The entry in the Terms panel (TDD 4, #31): drawn by <see cref="EntryRenderer"/> with the layout chosen in the entry
/// toolbar or Settings.  With the entry fields beside the languages it is two columns, each scrolling on its own, with
/// a gap between them that is dragged to resize the fields' column.  When the area is too narrow, side by side
/// languages are stacked first, then the entry fields go below.  Folding a section is remembered in the settings, and
/// the entry is drawn again where it was, with the focus kept on the heading.
/// </summary>
public sealed class EntryView : Grid
{
    private readonly AppSettings _settings;
    private readonly FlowDocumentScrollViewer _main = Viewer();
    private readonly FlowDocumentScrollViewer _side = Viewer();
    private readonly Border _sideBorder;
    private readonly GridSplitter _splitter;

    private Entry? _entry;
    private EntryRenderOptions _options = new();
    private Func<int, StoredFile?> _files = _ => null;
    private Action<LinkTarget> _follow = _ => { };
    private object? _identity;
    private string _name = "";

    /// <summary>With the entry fields off: opened for the entry shown, until another is shown.</summary>
    private bool _offOpened;

    /// <summary>The layout the entry was last drawn with: entry fields beside, languages side by side.</summary>
    private (bool Beside, bool SideBySide)? _drawn;

    public EntryView(AppSettings settings)
    {
        _settings = settings;
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        Children.Add(_main);

        // The gap: a thin rule down its middle, and over it the drag handle (a child of this grid, whose columns it sizes).
        _sideBorder = new Border { Width = 1, Margin = new Thickness((EntryLayoutWidths.Gap - 1) / 2, 0, (EntryLayoutWidths.Gap - 1) / 2, 0) };
        _sideBorder.SetResourceReference(Border.BackgroundProperty, "Border");
        SetColumn(_sideBorder, 1);
        Children.Add(_sideBorder);
        _splitter = new GridSplitter { Width = EntryLayoutWidths.Gap, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Focusable = false, Cursor = Cursors.SizeWE };
        _splitter.DragCompleted += (_, _) =>
        {
            _settings.EntryFieldsWidth = ColumnDefinitions[2].ActualWidth;
            Fit();
        };
        SetColumn(_splitter, 1);
        Children.Add(_splitter);
        SetColumn(_side, 2);
        Children.Add(_side);
        System.Windows.Automation.AutomationProperties.SetName(_side, Strings.Entry_Fields);
        SizeChanged += (_, _) => Fit();
    }

    private static FlowDocumentScrollViewer Viewer() =>
        new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsToolBarVisible = false };

    /// <summary>
    /// Shows an entry.  <paramref name="identity"/> tells one entry from another, so entry fields opened while off stay
    /// open while the same entry is drawn again (a language changed, history switched on).
    /// </summary>
    public void Show(Entry entry, EntryRenderOptions options, Func<int, StoredFile?> files, Action<LinkTarget> follow, object identity, string name)
    {
        if (!Equals(identity, _identity)) _offOpened = false;
        _entry = entry;
        _options = options;
        _files = files;
        _follow = follow;
        _identity = identity;
        _name = name;
        Draw(keepPlace: false);
    }

    /// <summary>What fits in the width there is: entry fields beside the languages, languages side by side.</summary>
    private (bool Beside, bool SideBySide, double FieldsWidth) Resolve()
    {
        var width = ActualWidth;
        var known = width > 0;
        var hasFields = _entry is not null && EntryRenderer.HasEntryFields(_entry, _options with { View = _settings.EntryView });
        var beside = _settings.EntryFieldsPlace == EntryFieldsPlace.Beside && hasFields && (!known || width >= EntryLayoutWidths.Beside);
        var fieldsWidth = 0.0;
        if (beside)
        {
            var most = known ? Math.Max(EntryLayoutWidths.FieldsColumnLeast, width - EntryLayoutWidths.Gap - EntryLayoutWidths.LanguagesColumnLeast) : double.MaxValue;
            fieldsWidth = Math.Clamp(_settings.EntryFieldsWidth, EntryLayoutWidths.FieldsColumnLeast, most);
        }
        var languages = known ? width - (beside ? fieldsWidth + EntryLayoutWidths.Gap : 0) : double.MaxValue;
        var sideBySide = _settings.EntryLanguagesSideBySide && languages >= EntryLayoutWidths.SideBySide;
        return (beside, sideBySide, fieldsWidth);
    }

    /// <summary>After a change of width: drawn again if the layout no longer fits, the fields' column kept within bounds.</summary>
    private void Fit()
    {
        if (_entry is null) return;
        var (beside, sideBySide, fieldsWidth) = Resolve();
        if (_drawn != (beside, sideBySide)) Draw(keepPlace: true);
        else if (beside && Math.Abs(ColumnDefinitions[2].ActualWidth - fieldsWidth) > 0.5 && ColumnDefinitions[2].ActualWidth > fieldsWidth)
            ColumnDefinitions[2].Width = new GridLength(fieldsWidth);
    }

    private void Draw(bool keepPlace)
    {
        if (_entry is not { } entry) return;
        var (beside, sideBySide, fieldsWidth) = Resolve();
        _drawn = (beside, sideBySide);
        var place = _settings.EntryFieldsPlace;
        var options = _options with
        {
            View = _settings.EntryView,
            // Beside, but without room for them: below the languages.
            FieldsPlace = beside ? EntryFieldsPlace.Beside : place == EntryFieldsPlace.Beside ? EntryFieldsPlace.Below : place,
            FieldsOpenedOnce = _offOpened,
            SideBySide = sideBySide,
            SourceTargetOnly = _settings.EntrySourceTargetOnly,
            Compact = _settings.EntryCompact,
            Folded = _settings.EntryFolded.ToHashSet(StringComparer.OrdinalIgnoreCase),
            Toggled = Toggled,
        };
        var mainOffset = keepPlace ? Offset(_main) : 0;
        var sideOffset = keepPlace ? Offset(_side) : 0;

        _main.Document = EntryRenderer.Render(entry, options, _files, _follow);
        System.Windows.Automation.AutomationProperties.SetName(_main, _name);
        // The document inside the viewer is a second element to screen readers: it carries the same name (#29).
        System.Windows.Automation.AutomationProperties.SetName(_main.Document, _name);

        var fields = beside ? EntryRenderer.RenderEntryFields(entry, options, _files, _follow) : null;
        _side.Document = fields;
        if (fields is not null) System.Windows.Automation.AutomationProperties.SetName(fields, Strings.Entry_Fields);
        _side.Visibility = _sideBorder.Visibility = _splitter.Visibility = fields is null ? Visibility.Collapsed : Visibility.Visible;
        ColumnDefinitions[2].MinWidth = fields is null ? 0 : EntryLayoutWidths.FieldsColumnLeast;
        ColumnDefinitions[2].Width = new GridLength(fields is null ? 0 : fieldsWidth);
        ColumnDefinitions[0].MinWidth = fields is null ? 0 : EntryLayoutWidths.LanguagesColumnLeast;

        if (keepPlace)
            Dispatcher.BeginInvoke(() =>
            {
                ScrollerOf(_main)?.ScrollToVerticalOffset(mainOffset);
                ScrollerOf(_side)?.ScrollToVerticalOffset(sideOffset);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>A heading was folded or opened: remembered (except the line of entry fields that are off) and drawn again.</summary>
    private void Toggled(FoldHeading heading)
    {
        if (heading.Key == EntryRenderer.EntryFieldsOffKey) _offOpened = !heading.Folded;
        else
        {
            _settings.EntryFolded.RemoveAll(k => k.Equals(heading.Key, StringComparison.OrdinalIgnoreCase));
            if (heading.Folded) _settings.EntryFolded.Add(heading.Key);
        }
        var key = heading.Key;
        var name = System.Windows.Automation.AutomationProperties.GetName(heading);
        var hadFocus = heading.IsKeyboardFocused;
        // After the click has finished with the heading, which drawing again replaces.
        Dispatcher.BeginInvoke(() =>
        {
            Draw(keepPlace: true);
            if (hadFocus)
                Dispatcher.BeginInvoke(() => Headings().FirstOrDefault(h => h.Key == key && System.Windows.Automation.AutomationProperties.GetName(h) == name)?.Focus(),
                    System.Windows.Threading.DispatcherPriority.Loaded);
        });
    }

    /// <summary>Every heading in both columns.</summary>
    private IEnumerable<FoldHeading> Headings()
    {
        foreach (var doc in new[] { _main.Document, _side.Document })
            if (doc is not null)
                foreach (var h in Descendants(doc)) yield return h;
    }

    private static IEnumerable<FoldHeading> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is FoldHeading h) yield return h;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    private static double Offset(FlowDocumentScrollViewer viewer) => ScrollerOf(viewer)?.VerticalOffset ?? 0;

    private static ScrollViewer? ScrollerOf(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer s) return s;
            if (ScrollerOf(child) is { } found) return found;
        }
        return null;
    }

    /// <summary>The entry's number, for screen readers.</summary>
    public static string NameOf(Entry entry) => string.Format(CultureInfo.CurrentCulture, Strings.Entry_Number, entry.Id);
}
