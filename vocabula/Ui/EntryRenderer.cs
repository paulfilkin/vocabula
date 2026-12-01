using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Vocabula.Resources;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>Where a cross-reference leads: a term (in an index, or any), an entry number, or a web address.</summary>
public sealed record LinkTarget(LinkKind Kind, string Value, string? Index = null);

public enum LinkKind { Term, Entry, Web }

/// <summary>What to show and in which order.</summary>
public sealed record EntryRenderOptions
{
    /// <summary>Index names in the order to show them (source first, then target); others follow in entry order.</summary>
    public IReadOnlyList<string> LanguageOrder { get; init; } = [];
    public string? SourceIndex { get; init; }
    public string? TargetIndex { get; init; }
    public bool ShowHistory { get; init; }

    /// <summary>The termbase's name, shown with the entry number when entries from several termbases are listed.</summary>
    public string? TermbaseName { get; init; }

    /// <summary>How much of the entry to show (#31).</summary>
    public EntryViewKind View { get; init; } = EntryViewKind.Full;

    /// <summary>Where the entry fields go in this document; Beside leaves them out, for <see cref="EntryRenderer.RenderEntryFields"/>.</summary>
    public EntryFieldsPlace FieldsPlace { get; init; } = EntryFieldsPlace.Above;

    /// <summary>With the entry fields off: opened for the entry shown.</summary>
    public bool FieldsOpenedOnce { get; init; }

    /// <summary>The source and target languages in two columns (already checked to fit).</summary>
    public bool SideBySide { get; init; }

    public bool SourceTargetOnly { get; init; }
    public bool Compact { get; init; }

    /// <summary>
    /// "Change this everywhere…" on a term or field value's right-click menu, opening a batch change (#51): the field
    /// (null for a term), the value, and the language (null on the entry).  Null leaves the menu as it is.
    /// </summary>
    public Action<string?, string, string?>? ChangeEverywhere { get; init; }

    /// <summary>The keys of the folded sections (<see cref="FoldKeys"/>).</summary>
    public IReadOnlyCollection<string> Folded { get; init; } = [];

    /// <summary>Called when a section heading is folded or opened.</summary>
    public Action<FoldHeading>? Toggled { get; init; }
}

/// <summary>
/// Draws an entry as a document: the entry number, entry fields, then each language with its fields and terms, and
/// each term with its fields.  Text can be selected and copied; cross-references are links; stored images are shown.
/// Vocabula's own rendering: it does not use the termbase's layouts.  Colours follow the theme.
/// The options choose how much is shown and where the entry fields go (#31); each section has a heading that folds it.
/// </summary>
public static class EntryRenderer
{
    private const double ImageMaxWidth = 360;

    /// <summary>The entry, without its entry fields when they are beside the languages (<see cref="RenderEntryFields"/>).</summary>
    public static FlowDocument Render(Entry entry, EntryRenderOptions options, Func<int, StoredFile?> files, Action<LinkTarget> follow)
    {
        var doc = Document(options, new Thickness(28, 22, 28, 28));

        var title = new Paragraph { Margin = new Thickness(0, 0, 0, 2) };
        title.SetResourceReference(TextElement.FontSizeProperty, "EntryTitleSize");
        title.Inlines.Add(Muted(string.Format(CultureInfo.CurrentCulture, Strings.Entry_Number, entry.Id), semiBold: true));
        if (options.TermbaseName is { } tbName)
            title.Inlines.Add(Muted("  ·  " + LanguageManager.Data(tbName)));
        if (entry.EntryClass is { } cls && cls != "1")
            title.Inlines.Add(Muted("  ·  " + string.Format(CultureInfo.CurrentCulture, Strings.Entry_Class, cls)));
        doc.Blocks.Add(title);
        if (options.ShowHistory) AddHistory(doc.Blocks, entry.Transactions, 0);

        var fields = HasEntryFields(entry, options);
        if (fields && options.FieldsPlace == EntryFieldsPlace.Above) AddEntryFields(doc.Blocks, entry, options, files, follow, FoldKeys.EntryFields);
        // Off: one folded line in their place, opened for this entry only.
        if (fields && options.FieldsPlace == EntryFieldsPlace.Off) AddEntryFields(doc.Blocks, entry, options, files, follow, EntryFieldsOffKey);

        var languages = Shown(entry, options).ToList();
        var source = languages.FirstOrDefault(l => l.IndexName.Equals(options.SourceIndex, StringComparison.OrdinalIgnoreCase));
        var target = languages.FirstOrDefault(l => l.IndexName.Equals(options.TargetIndex, StringComparison.OrdinalIgnoreCase));
        if (options.SideBySide && source is not null && target is not null)
        {
            // Source and target in two columns, mirrored with the interface; the other languages stacked below them.
            var table = new Table { CellSpacing = 0, Margin = new Thickness(0) };
            table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            var row = new TableRow();
            var first = new TableCell { Padding = new Thickness(0, 0, 10, 0) };
            first.Blocks.Add(LanguageSection(source, options, files, follow));
            var second = new TableCell { Padding = new Thickness(10, 0, 0, 0) };
            second.Blocks.Add(LanguageSection(target, options, files, follow));
            row.Cells.Add(first);
            row.Cells.Add(second);
            var group = new TableRowGroup();
            group.Rows.Add(row);
            table.RowGroups.Add(group);
            doc.Blocks.Add(table);
            languages.Remove(source);
            languages.Remove(target);
        }
        foreach (var lg in languages) doc.Blocks.Add(LanguageSection(lg, options, files, follow));

        if (fields && options.FieldsPlace == EntryFieldsPlace.Below) AddEntryFields(doc.Blocks, entry, options, files, follow, FoldKeys.EntryFields);
        return doc;
    }

    /// <summary>The entry fields alone, for their column beside the languages; null when there are none to show.</summary>
    public static FlowDocument? RenderEntryFields(Entry entry, EntryRenderOptions options, Func<int, StoredFile?> files, Action<LinkTarget> follow)
    {
        if (!HasEntryFields(entry, options)) return null;
        var doc = Document(options, new Thickness(18, 22, 22, 28));
        AddEntryFields(doc.Blocks, entry, options, files, follow, FoldKeys.EntryFields, top: 0);
        return doc;
    }

    /// <summary>The key of the entry fields' line while they are off: opened for one entry, never remembered.</summary>
    public const string EntryFieldsOffKey = "Entry.Off";

    /// <summary>Whether the entry has entry fields and the view shows them.</summary>
    public static bool HasEntryFields(Entry entry, EntryRenderOptions options) => options.View == EntryViewKind.Full && entry.Fields.Any();

    private static FlowDocument Document(EntryRenderOptions options, Thickness padding)
    {
        var doc = new FlowDocument
        {
            PagePadding = options.Compact ? new Thickness(padding.Left * 0.7, padding.Top * 0.6, padding.Right * 0.7, padding.Bottom * 0.6) : padding,
            TextAlignment = TextAlignment.Left,
            IsOptimalParagraphEnabled = false,
            ColumnWidth = 10_000,
        };
        // The theme's entry text font and size; terms, labels and the title follow their own keys (#105).
        doc.SetResourceReference(FlowDocument.FontFamilyProperty, "EntryFont");
        doc.SetResourceReference(FlowDocument.FontSizeProperty, "EntrySize");
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "Ink");
        doc.SetResourceReference(FlowDocument.BackgroundProperty, "Surface");
        return doc;
    }

    /// <summary>The languages to show, in order: with "source and target only", those two (or all, if the entry has neither).</summary>
    private static IEnumerable<LanguageGroup> Shown(Entry entry, EntryRenderOptions options)
    {
        var all = Ordered(entry.Languages, options.LanguageOrder).ToList();
        if (!options.SourceTargetOnly) return all;
        var two = all.Where(l => l.IndexName.Equals(options.SourceIndex, StringComparison.OrdinalIgnoreCase)
            || l.IndexName.Equals(options.TargetIndex, StringComparison.OrdinalIgnoreCase)).ToList();
        return two.Count > 0 ? two : all;
    }

    /// <summary>A heading that folds a section, in a block of its own.</summary>
    private static Block Heading(string key, string text, string name, string detail, EntryRenderOptions options, double top, FrameworkElement? flag = null)
    {
        // Shown in capitals, named in ordinary case for screen readers.
        var heading = new FoldHeading(key, text, IsFolded(key, options), detail, name, flag);
        heading.Margin = new Thickness(-4, 0, 0, 0);
        if (options.Toggled is { } toggled) heading.Toggled += toggled;
        return new BlockUIContainer(heading) { Margin = new Thickness(0, top, 0, 2) };
    }

    private static bool IsFolded(string key, EntryRenderOptions options) =>
        key == EntryFieldsOffKey ? !options.FieldsOpenedOnce : options.Folded.Contains(key);

    private static void AddEntryFields(BlockCollection blocks, Entry entry, EntryRenderOptions options, Func<int, StoredFile?> files, Action<LinkTarget> follow, string key, double? top = null)
    {
        var count = entry.Fields.Count();
        blocks.Add(Heading(key, Strings.Entry_Fields.ToUpper(CultureInfo.CurrentCulture), Strings.Entry_Fields,
            string.Format(CultureInfo.CurrentCulture, Strings.Entry_FieldCount, count), options, top ?? (options.Compact ? 8 : 14)));
        if (IsFolded(key, options)) return;
        foreach (var field in entry.Fields) AddField(blocks, field, 0, files, follow, locale: null, options.Compact, options.ShowHistory, index: null, options.ChangeEverywhere);
    }

    /// <summary>One language: its heading (which folds it), history, fields and terms, each term with its fields.</summary>
    private static Section LanguageSection(LanguageGroup lg, EntryRenderOptions options, Func<int, StoredFile?> files, Action<LinkTarget> follow)
    {
        var compact = options.Compact;
        var section = new Section { Margin = new Thickness(0, compact ? 10 : 16, 0, 0), Padding = new Thickness(compact ? 10 : 14, 2, 0, 2), BorderThickness = new Thickness(3, 0, 0, 0) };
        var key = lg.IndexName.Equals(options.SourceIndex, StringComparison.OrdinalIgnoreCase) ? "Brand"
            : lg.IndexName.Equals(options.TargetIndex, StringComparison.OrdinalIgnoreCase) ? "BrandAccent" : "BorderStrong";
        section.SetResourceReference(Block.BorderBrushProperty, key);

        var terms = lg.Terms.ToList();
        var foldKey = FoldKeys.Language(lg.IndexName);
        section.Blocks.Add(Heading(foldKey, $"{lg.IndexName.ToUpper(CultureInfo.CurrentCulture)}  {lg.Locale}", $"{lg.IndexName} {lg.Locale}",
            string.Format(CultureInfo.CurrentCulture, Strings.Entry_TermCount, terms.Count), options, 0, LanguageFlag.For(lg.Locale)));
        if (options.Folded.Contains(foldKey)) return section;

        if (options.ShowHistory) AddHistory(section.Blocks, lg.Transactions, 0);
        if (options.View == EntryViewKind.Full)
            foreach (var field in lg.Fields) AddField(section.Blocks, field, 0, files, follow, lg.Locale, compact, options.ShowHistory, lg.IndexName, options.ChangeEverywhere);

        var termFieldsKey = FoldKeys.TermFields(lg.IndexName);
        var termFieldsFolded = options.Folded.Contains(termFieldsKey);
        foreach (var tg in terms)
        {
            var term = new Paragraph(new Run(tg.Text)) { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, compact ? 4 : 8, 0, compact ? 1 : 2) };
            term.SetResourceReference(TextElement.FontFamilyProperty, "TermFont");
            term.SetResourceReference(TextElement.FontSizeProperty, compact ? "TermSizeCompact" : "TermSize");
            // A term reads in its own language's direction, whatever the interface's.
            term.FlowDirection = LanguageManager.DirectionOf(lg.Locale);
            if (LanguageManager.XmlLanguageOf(lg.Locale) is { } xmlLang) term.Language = xmlLang;
            AlignToInterface(term);
            if (options.ChangeEverywhere is { } everywhere && tg.Text.Length > 0)
            {
                var text = tg.Text;
                var index = lg.IndexName;
                term.ContextMenu = EverywhereMenu(() => everywhere(null, text, index));
            }
            var showFields = options.View != EntryViewKind.TermsOnly && tg.Fields.Any();
            if (showFields)
            {
                // The chevron after the term folds the fields of every term in this language.
                var chevron = new FoldHeading(termFieldsKey, "", termFieldsFolded,
                    name: string.Format(CultureInfo.CurrentCulture, Strings.Entry_TermFields, LanguageManager.Data(tg.Text)))
                {
                    FlowDirection = LanguageManager.Direction,
                    Margin = new Thickness(6, 0, 6, 0),
                };
                if (options.Toggled is { } toggled) chevron.Toggled += toggled;
                term.Inlines.Add(new InlineUIContainer(chevron) { BaselineAlignment = BaselineAlignment.Center });
            }
            section.Blocks.Add(term);
            if (options.ShowHistory) AddHistory(section.Blocks, tg.Transactions, 0);
            if (showFields && !termFieldsFolded)
                foreach (var field in tg.Fields) AddField(section.Blocks, field, 0, files, follow, lg.Locale, compact, options.ShowHistory, lg.IndexName, options.ChangeEverywhere);
        }
        return section;
    }

    /// <summary>Languages in the given order first, then the rest as they come in the entry.</summary>
    private static IEnumerable<LanguageGroup> Ordered(IEnumerable<LanguageGroup> languages, IReadOnlyList<string> order)
    {
        var list = languages.ToList();
        int Rank(LanguageGroup l)
        {
            var i = order.ToList().FindIndex(o => o.Equals(l.IndexName, StringComparison.OrdinalIgnoreCase));
            return i < 0 ? order.Count : i;
        }
        return list.Select((l, i) => (l, i)).OrderBy(x => Rank(x.l)).ThenBy(x => x.i).Select(x => x.l);
    }

    /// <summary>A field and its sub-fields.  The value reads in the direction of <paramref name="locale"/>, the language
    /// the field belongs to; an entry field (no language) takes the direction of its own text.</summary>
    private static void AddField(BlockCollection blocks, Field field, int depth, Func<int, StoredFile?> files, Action<LinkTarget> follow, string? locale, bool compact, bool history,
        string? index, Action<string?, string, string?>? everywhere)
    {
        var margin = new Thickness(depth * 18, compact ? 3 : 6, 0, 0);
        var label = new Paragraph { Margin = margin };
        label.SetResourceReference(TextElement.FontSizeProperty, "EntrySmallSize");
        label.Inlines.Add(Muted(field.Type, semiBold: true));
        blocks.Add(label);

        var file = field.MultimediaId is int id ? files(id) : null;
        if (file is { IsImage: true } && Picture(file) is { } image)
        {
            blocks.Add(new BlockUIContainer(image) { Margin = new Thickness(depth * 18, 2, 0, 0) });
            var caption = new Paragraph { Margin = new Thickness(depth * 18, 2, 0, 0) };
            caption.SetResourceReference(TextElement.FontSizeProperty, "EntrySmallSize");
            caption.Inlines.Add(Muted(field.Value));
            blocks.Add(caption);
        }
        else
        {
            var value = new Paragraph
            {
                Margin = new Thickness(depth * 18, 1, 0, 0),
                FlowDirection = locale is null ? LanguageManager.DirectionOfText(field.Value, LanguageManager.Direction) : LanguageManager.DirectionOf(locale),
            };
            if (locale is not null && LanguageManager.XmlLanguageOf(locale) is { } xmlLang) value.Language = xmlLang;
            AlignToInterface(value);
            var descrip = field.Xml.Element("descrip");
            if (descrip is not null)
            {
                foreach (var node in descrip.Nodes())
                {
                    switch (node)
                    {
                        case XText text: value.Inlines.Add(new Run(text.Value)); break;
                        case XElement { Name.LocalName: "xref" } xref: value.Inlines.Add(Link(xref, follow)); break;
                        case XElement other: value.Inlines.Add(new Run(other.Value)); break;
                    }
                }
            }
            if (everywhere is not null && field.Value.Length > 0) value.ContextMenu = EverywhereMenu(() => everywhere(field.Type, field.Value, index));
            blocks.Add(value);
        }

        // A field that keeps its history (#12) shows it under its value.
        if (history) AddHistory(blocks, field.Transactions, depth);
        foreach (var sub in field.SubFields) AddField(blocks, sub, depth + 1, files, follow, locale, compact, history, index, everywhere);
    }

    /// <summary>A cross-reference as a link: Tlink "Index:term" (or just a term), Clink an entry number, Ulink an address.</summary>
    private static Inline Link(XElement xref, Action<LinkTarget> follow)
    {
        LinkTarget? target = null;
        if ((string?)xref.Attribute("Ulink") is { Length: > 0 } url && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" or "mailto")
            target = new LinkTarget(LinkKind.Web, uri.AbsoluteUri);
        else if ((string?)xref.Attribute("Clink") is { Length: > 0 } clink)
            target = new LinkTarget(LinkKind.Entry, clink);
        else if ((string?)xref.Attribute("Tlink") is { Length: > 0 } tlink)
        {
            var colon = tlink.IndexOf(':');
            target = colon > 0 ? new LinkTarget(LinkKind.Term, tlink[(colon + 1)..], tlink[..colon]) : new LinkTarget(LinkKind.Term, tlink);
        }

        var text = xref.Value.Length > 0 ? xref.Value : target?.Value ?? "";
        if (target is null) return new Run(text);
        var link = new Hyperlink(new Run(text)) { ToolTip = target.Kind == LinkKind.Web ? target.Value : string.Format(CultureInfo.CurrentCulture, Strings.Entry_LinkTip, LanguageManager.Data(target.Value)) };
        link.SetResourceReference(TextElement.ForegroundProperty, "Brand");
        link.Click += (_, _) => follow(target);
        return link;
    }

    /// <summary>A value's right-click menu: Copy, and Change this everywhere… (#51).</summary>
    private static ContextMenu EverywhereMenu(Action open)
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = Strings.Ev_Copy, Command = ApplicationCommands.Copy });
        var change = new MenuItem { Header = Strings.Ev_ChangeEverywhere };
        change.Click += (_, _) => open();
        menu.Items.Add(change);
        return menu;
    }

    private static void AddHistory(BlockCollection blocks, IEnumerable<Transaction> history, int depth)
    {
        var items = history.ToList();
        if (items.Count == 0) return;
        var p = new Paragraph { Margin = new Thickness(depth * 18, 2, 0, 0) };
        p.SetResourceReference(TextElement.FontSizeProperty, "EntrySmallSize");
        var parts = items.Select(t =>
        {
            var when = t.Date?.ToString("g", CultureInfo.CurrentCulture) ?? t.DateText;
            var format = t.Type == "origination" ? Strings.Entry_Created : t.Type == "modification" ? Strings.Entry_Modified : t.Type + " {0} {1}";
            return string.Format(CultureInfo.CurrentCulture, format, LanguageManager.Data(t.User), when);
        });
        p.Inlines.Add(Muted(string.Join("  ·  ", parts)));
        blocks.Add(p);
    }

    /// <summary>
    /// A paragraph in the other direction from the interface (an English term in an Arabic interface) still starts at
    /// the interface's edge, beside its language's bar: it reads in its own direction, aligned to its far side.
    /// </summary>
    private static void AlignToInterface(Paragraph p)
    {
        if (p.FlowDirection != LanguageManager.Direction) p.TextAlignment = TextAlignment.Right;
    }

    private static Run Muted(string text, bool semiBold = false)
    {
        var run = new Run(text);
        if (semiBold) run.FontWeight = FontWeights.SemiBold;
        run.SetResourceReference(TextElement.ForegroundProperty, "Muted");
        return run;
    }

    private static Image? Picture(StoredFile file)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(file.Data);
            bmp.EndInit();
            bmp.Freeze();
            // Sized by its pixels, not the DPI written in the file, which is often 300 and would show it a third the size.
            return new Image { Source = bmp, Width = Math.Min(ImageMaxWidth, bmp.PixelWidth), HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform };
        }
        catch (Exception)
        {
            return null;
        }
    }
}
