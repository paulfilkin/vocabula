using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// Edits one entry, laid out like the entry view: entry fields, then each language with its fields and terms, and
/// each term with its fields.  What can be added at each level comes from the termbase's structure, and each field
/// gets the control its type needs.  The entry is a copy: nothing reaches the termbase until Save, which first checks
/// the entry against the definition.  Ctrl+S saves and Esc cancels.  The entry fields and each language fold as in the
/// view, and the entry fields go above, below or beside the languages as the view's layout says (#31).  With an input
/// model chosen (#65), new entries, languages and terms start with its fields and values, its required fields are
/// checked on Save, and its read-only fields with a value can't be changed.
/// </summary>
public sealed class EntryEditor : DockPanel
{
    private readonly OpenTermbase _termbase;
    private readonly Entry _entry;
    private readonly bool _isNew;
    private readonly string _user;
    private readonly IReadOnlyList<string> _languageOrder;
    private readonly Action<int> _saved;
    private readonly Action _cancelled;

    /// <summary>The input model chosen in the Terms panel (#65), or null.</summary>
    private readonly TermbaseInputModel? _model;

    /// <summary>The entry as stored when editing began, to tell at Save whether another program changed it since.</summary>
    private readonly string? _storedAtStart;
    private readonly StackPanel _body = new() { Margin = new Thickness(28, 8, 28, 28) };
    private readonly StackPanel _problems = new() { Margin = new Thickness(28, 8, 28, 0) };
    private readonly ScrollViewer _scroll;

    /// <summary>The entry fields' column, when they are beside the languages (#31).</summary>
    private readonly StackPanel _sideBody = new() { Margin = new Thickness(16, 8, 24, 28) };
    private readonly ScrollViewer _sideScroll;
    private readonly Grid _columns = new();
    private readonly Border _rule;
    private readonly GridSplitter _splitter;

    /// <summary>The settings, for the folded sections and where the entry fields go, shared with the view (#31).</summary>
    private readonly AppSettings _settings;

    /// <summary>The entry fields with their heading, placed by <see cref="Place"/>; null when there are none to show.</summary>
    private FrameworkElement? _entryFields;

    /// <summary>With the entry fields off: opened while this entry is edited.</summary>
    private bool _offOpened;

    /// <summary>Whether the entry fields were last placed beside the languages.</summary>
    private bool? _placedBeside;

    public EntryEditor(OpenTermbase termbase, Entry entry, bool isNew, string user, IReadOnlyList<string> languageOrder, AppSettings settings, Action<int> saved, Action cancelled, TermbaseInputModel? model = null)
    {
        _termbase = termbase;
        _model = model;
        _entry = entry;
        _isNew = isNew;
        _user = user;
        _languageOrder = languageOrder;
        _settings = settings;
        _saved = saved;
        _cancelled = cancelled;
        _storedAtStart = isNew ? null : termbase.Termbase.GetStoredText(entry.Id);

        var bar = new DockPanel { Margin = new Thickness(28, 14, 28, 6), LastChildFill = false };
        var title = UiKit.Text(isNew ? Strings.Ed_NewTitle : string.Format(CultureInfo.CurrentCulture, Strings.Ed_EditTitle, entry.Id), "H2");
        bar.Children.Add(title);
        var save = Shortcuts.Show(UiKit.Button("PrimaryButton", Strings.Ed_Save, (_, _) => Save(), icon: "Check"), "Editor.Save", Strings.Ed_SaveTip);
        var cancel = Shortcuts.Show(UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => Cancel()), "Editor.Cancel", Strings.Ed_CancelTip);
        save.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(save, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        bar.Children.Add(save);
        bar.Children.Add(cancel);
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        SetDock(_problems, Dock.Top);
        Children.Add(_problems);
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _body };
        _sideScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _sideBody };
        // The languages, and beside them (when chosen and there is room) the entry fields, as in the view.
        _columns.ColumnDefinitions.Add(new ColumnDefinition());
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        _columns.Children.Add(_scroll);
        _rule = new Border { Width = 1, Margin = new Thickness((EntryLayoutWidths.Gap - 1) / 2, 0, (EntryLayoutWidths.Gap - 1) / 2, 0) };
        _rule.SetResourceReference(Border.BackgroundProperty, "Border");
        Grid.SetColumn(_rule, 1);
        _columns.Children.Add(_rule);
        _splitter = new GridSplitter { Width = EntryLayoutWidths.Gap, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Focusable = false, Cursor = Cursors.SizeWE };
        _splitter.DragCompleted += (_, _) => _settings.EntryFieldsWidth = _columns.ColumnDefinitions[2].ActualWidth;
        Grid.SetColumn(_splitter, 1);
        _columns.Children.Add(_splitter);
        Grid.SetColumn(_sideScroll, 2);
        _columns.Children.Add(_sideScroll);
        Children.Add(_columns);
        _columns.SizeChanged += (_, _) => { if (Beside != _placedBeside) Place(); };

        // Save and Cancel by their shortcuts from the table (TDD 4.4), after the focused control has had the key.
        KeyDown += (_, e) => Shortcuts.Run(e, [("Editor.Save", Save), ("Editor.Cancel", Cancel)]);
        Build();
        Loaded += (_, _) => FocusFirstEmpty();
    }

    /// <summary>True once anything has been changed.</summary>
    public bool Dirty { get; private set; }

    private TermbaseDefinition Def => _termbase.Termbase.Definition;

    private StructureNode EntryLevel => Def.Structure;
    private StructureNode? IndexLevel => Def.Structure.Children.FirstOrDefault(c => c.Level == StructureLevel.Index);
    private StructureNode? TermLevel => IndexLevel?.Children.FirstOrDefault(c => c.Level == StructureLevel.Term);

    // ---- building the form ----

    /// <summary>Draws the form from the entry; called again after anything is added or removed.</summary>
    private void Build()
    {
        _body.Children.Clear();
        _sideBody.Children.Clear();
        _entryFields = EntryFieldsSection();

        var present = _entry.Languages.ToList();
        foreach (var lg in present.OrderBy(l => Rank(l.IndexName)))
            _body.Children.Add(LanguageSection(lg));

        var missing = Def.Languages.Where(l => !present.Any(p => p.IndexName.Equals(l.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (missing.Count > 0)
        {
            var add = AddMenuButton(Strings.Ed_AddLanguage, missing.Select(l => (l.Name, (Action)(() =>
            {
                var lg = _entry.AddLanguage(l.Name, l.Locale);
                StartFields(Def, IndexLevel, DefinitionUsage.Place.Language, _model, lg.Fields, (t, v) => lg.AddField(t, v));
                var tg = lg.AddTerm("");
                StartFields(Def, TermLevel, DefinitionUsage.Place.Term, _model, tg.Fields, (t, v) => tg.AddField(t, v));
                Changed(rebuild: true);
            }))));
            add.Margin = new Thickness(0, 18, 0, 0);
            _body.Children.Add(add);
        }
        _placedBeside = null;
        Place();
    }

    /// <summary>Beside the languages: chosen, and the editor wide enough for two columns.</summary>
    private bool Beside => _entryFields is not null && _settings.EntryFieldsPlace == EntryFieldsPlace.Beside
        && (_columns.ActualWidth == 0 || _columns.ActualWidth >= EntryLayoutWidths.Beside);

    /// <summary>
    /// Puts the entry fields where the layout says (#31): above the languages (also when off, folded), below them, or
    /// in their own column beside them, which goes below when the editor is too narrow.
    /// </summary>
    private void Place()
    {
        var beside = Beside;
        _placedBeside = beside;
        if (_entryFields is { } fields)
        {
            (fields.Parent as Panel)?.Children.Remove(fields);
            if (beside) _sideBody.Children.Add(fields);
            else if (_settings.EntryFieldsPlace == EntryFieldsPlace.Below) _body.Children.Add(fields);
            else _body.Children.Insert(0, fields);
            fields.Margin = new Thickness(0, beside || _settings.EntryFieldsPlace != EntryFieldsPlace.Below ? 0 : 18, 0, 0);
        }
        var columns = _columns.ColumnDefinitions;
        var width = _columns.ActualWidth > 0
            ? Math.Clamp(_settings.EntryFieldsWidth, EntryLayoutWidths.FieldsColumnLeast, Math.Max(EntryLayoutWidths.FieldsColumnLeast, _columns.ActualWidth - EntryLayoutWidths.Gap - EntryLayoutWidths.LanguagesColumnLeast))
            : _settings.EntryFieldsWidth;
        columns[2].MinWidth = beside ? EntryLayoutWidths.FieldsColumnLeast : 0;
        columns[2].Width = new GridLength(beside ? width : 0);
        columns[0].MinWidth = beside ? EntryLayoutWidths.LanguagesColumnLeast : 0;
        _sideScroll.Visibility = _rule.Visibility = _splitter.Visibility = beside ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// The entry fields under a heading that folds them, as in the view; null when there are none and none can be
    /// added.  Off, they start folded and open for this entry only.
    /// </summary>
    private FrameworkElement? EntryFieldsSection()
    {
        var body = new StackPanel();
        AddFields(body, _entry.Fields, EntryLevel, (type, value) => _entry.AddField(type, value), depth: 0);
        if (body.Children.Count == 0) return null;
        var off = _settings.EntryFieldsPlace == EntryFieldsPlace.Off;
        var heading = new FoldHeading(off ? EntryRenderer.EntryFieldsOffKey : FoldKeys.EntryFields, Strings.Entry_Fields.ToUpper(CultureInfo.CurrentCulture),
            off ? !_offOpened : IsFolded(FoldKeys.EntryFields),
            string.Format(CultureInfo.CurrentCulture, Strings.Entry_FieldCount, _entry.Fields.Count()), Strings.Entry_Fields);
        heading.Margin = new Thickness(-4, 0, 0, 2);
        var section = new StackPanel();
        section.Children.Add(heading);
        section.Children.Add(body);
        Foldable(heading, body);
        return section;
    }

    private bool IsFolded(string key) => _settings.EntryFolded.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Shows or hides <paramref name="body"/> with its heading, remembering the state as the view does.</summary>
    private void Foldable(FoldHeading heading, UIElement body)
    {
        body.Visibility = heading.Folded ? Visibility.Collapsed : Visibility.Visible;
        heading.Toggled += h =>
        {
            body.Visibility = h.Folded ? Visibility.Collapsed : Visibility.Visible;
            if (h.Key == EntryRenderer.EntryFieldsOffKey) _offOpened = !h.Folded;
            else
            {
                _settings.EntryFolded.RemoveAll(k => k.Equals(h.Key, StringComparison.OrdinalIgnoreCase));
                if (h.Folded) _settings.EntryFolded.Add(h.Key);
            }
        };
    }

    private int Rank(string index)
    {
        var i = _languageOrder.ToList().FindIndex(o => o.Equals(index, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? _languageOrder.Count + Def.Languages.FindIndex(l => l.Name.Equals(index, StringComparison.OrdinalIgnoreCase)) : i;
    }

    private FrameworkElement LanguageSection(LanguageGroup lg)
    {
        var section = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        var border = new Border { BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(14, 2, 0, 4), Child = section };
        border.SetResourceReference(Border.BorderBrushProperty, Rank(lg.IndexName) == 0 ? "Brand" : Rank(lg.IndexName) == 1 ? "BrandAccent" : "BorderStrong");

        var head = new DockPanel();
        var remove = UiKit.IconButton("Close", string.Format(CultureInfo.CurrentCulture, Strings.Ed_RemoveLanguage, LanguageManager.Data(lg.IndexName)), (_, _) => { lg.Remove(); Changed(rebuild: true); }, size: 13);
        DockPanel.SetDock(remove, Dock.Right);
        head.Children.Add(remove);
        // The heading folds the language, as in the view, and shares its remembered state (#31).
        var key = FoldKeys.Language(lg.IndexName);
        var heading = new FoldHeading(key, $"{lg.IndexName.ToUpper(CultureInfo.CurrentCulture)}  {lg.Locale}", IsFolded(key),
            string.Format(CultureInfo.CurrentCulture, Strings.Entry_TermCount, lg.Terms.Count()), $"{lg.IndexName} {lg.Locale}", LanguageFlag.For(lg.Locale));
        heading.Margin = new Thickness(-4, 0, 0, 0);
        head.Children.Add(heading);
        var outer = section;
        outer.Children.Add(head);
        section = new StackPanel();
        outer.Children.Add(section);
        Foldable(heading, section);

        if (IndexLevel is { } index) AddFields(section, lg.Fields, index, (t, v) => lg.AddField(t, v), depth: 0);

        foreach (var tg in lg.Terms)
        {
            var row = new DockPanel { Margin = new Thickness(0, 10, 0, 2) };
            var removeTerm = UiKit.IconButton("Close", Strings.Ed_RemoveTerm, (_, _) => { tg.Remove(); Changed(rebuild: true); }, size: 13);
            DockPanel.SetDock(removeTerm, Dock.Right);
            row.Children.Add(removeTerm);
            var box = new TextBox { Text = tg.Text, FontSize = 17, FontWeight = FontWeights.SemiBold, Tag = "term" };
            System.Windows.Automation.AutomationProperties.SetName(box, string.Format(CultureInfo.CurrentCulture, Strings.Ed_TermName, LanguageManager.Data(lg.IndexName)));
            // A term is typed in its own language's direction, whatever the interface's.
            box.FlowDirection = LanguageManager.DirectionOf(lg.Locale);
            if (LanguageManager.XmlLanguageOf(lg.Locale) is { } xmlLang) box.Language = xmlLang;
            box.TextChanged += (_, _) => { tg.Text = box.Text; Changed(); };
            row.Children.Add(box);
            section.Children.Add(row);
            if (TermLevel is { } term)
            {
                var fields = new StackPanel { Margin = new Thickness(18, 0, 0, 0) };
                AddFields(fields, tg.Fields, term, (t, v) => tg.AddField(t, v), depth: 0);
                section.Children.Add(fields);
            }
        }
        var addTerm = UiKit.Button("GhostButton", Strings.Ed_AddTerm, (_, _) =>
        {
            var tg = lg.AddTerm("");
            StartFields(Def, TermLevel, DefinitionUsage.Place.Term, _model, tg.Fields, (t, v) => tg.AddField(t, v));
            Changed(rebuild: true);
            FocusFirstEmpty();
        }, icon: "Plus");
        addTerm.HorizontalAlignment = HorizontalAlignment.Left;
        addTerm.Margin = new Thickness(0, 6, 0, 0);
        section.Children.Add(addTerm);
        return border;
    }

    /// <summary>The fields at one level, each with its control and a remove button, then a button to add another.</summary>
    private void AddFields(Panel panel, IEnumerable<Field> fields, StructureNode? level, Func<string, string, Field> add, int depth)
    {
        var list = fields.ToList();
        var place = PlaceOf(level);
        foreach (var field in list) panel.Children.Add(FieldRow(field, depth, Locked(field, place)));
        if (level is null) return;

        // Offer the fields this level allows, except those that may occur once and are already there.  A field the
        // input model has starts with its value (#65).
        var offer = EntryValidator.FieldsAt(level)
            .Where(n => n.Multiple || !list.Any(f => f.Type == n.Name))
            .Select(n => (n.Name, (Action)(() =>
            {
                add(n.Name, place is { } p && _model?.Field(n.Name, p) is { Value.Length: > 0 } mf ? mf.Value : InitialValue(Def.Field(n.Name)));
                Changed(rebuild: true);
            })))
            .ToList();
        if (offer.Count == 0) return;
        var button = AddMenuButton(Strings.Ed_AddField, offer);
        button.Margin = new Thickness(depth * 18, 4, 0, 0);
        panel.Children.Add(button);
    }

    /// <summary>The place of a level of the structure, for the input model; null for anything else.</summary>
    private DefinitionUsage.Place? PlaceOf(StructureNode? level) =>
        level is null ? null
        : ReferenceEquals(level, EntryLevel) ? DefinitionUsage.Place.Entry
        : ReferenceEquals(level, IndexLevel) ? DefinitionUsage.Place.Language
        : ReferenceEquals(level, TermLevel) ? DefinitionUsage.Place.Term
        : null;

    /// <summary>A field the input model makes read-only and gives a value can't be changed or removed, as in Trados
    /// Studio (#65).</summary>
    private bool Locked(Field field, DefinitionUsage.Place? place) =>
        place is { } p && _model?.Field(field.Type, p) is { ReadOnly: true, Value.Length: > 0 };

    private FrameworkElement FieldRow(Field field, int depth, bool locked = false)
    {
        var fd = Def.Field(field.Type);
        var row = new DockPanel { Margin = new Thickness(depth * 18, 8, 0, 0) };
        if (!locked)
        {
            var remove = UiKit.IconButton("Close", string.Format(CultureInfo.CurrentCulture, Strings.Ed_RemoveField, LanguageManager.Data(field.Type)), (_, _) => { field.Remove(); Changed(rebuild: true); }, size: 13);
            remove.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
        }

        var stack = new StackPanel();
        var label = UiKit.Text(field.Type, "Caption");
        label.FontWeight = FontWeights.SemiBold;
        label.Margin = new Thickness(2, 0, 0, 3);
        stack.Children.Add(label);
        var control = Control(field, fd);
        if (locked)
        {
            // Still read by screen readers, with why it can't be changed.
            control.IsEnabled = false;
            System.Windows.Automation.AutomationProperties.SetHelpText(control, Strings.Ed_ReadOnlyField);
            control.ToolTip = Strings.Ed_ReadOnlyField;
            ToolTipService.SetShowOnDisabled(control, true);
        }
        stack.Children.Add(control);
        foreach (var sub in field.SubFields) stack.Children.Add(FieldRow(sub, 1));
        row.Children.Add(stack);
        return row;
    }

    /// <summary>The control for a field's type.</summary>
    private FrameworkElement Control(Field field, FieldDefinition? fd)
    {
        var name = field.Type;
        if (field.MultimediaId is not null || field.PendingFile is not null || fd?.Type == FieldType.Multimedia)
            return FileControl(field);

        switch (fd?.Type)
        {
            case FieldType.Picklist:
            {
                var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 220 };
                foreach (var v in fd.Picklist) combo.Items.Add(v);
                if (field.Value.Length > 0 && !fd.Picklist.Contains(field.Value)) combo.Items.Add(field.Value);
                combo.SelectedItem = field.Value;
                combo.SelectionChanged += (_, _) => { field.Value = combo.SelectedItem as string ?? ""; Changed(); };
                System.Windows.Automation.AutomationProperties.SetName(combo, name);
                return combo;
            }
            case FieldType.Boolean:
            {
                var check = new CheckBox { IsChecked = FieldValues.IsTrue(field.Value), Content = Strings.Ed_Yes };
                check.Checked += (_, _) => { field.Value = FieldValues.BooleanTrue; Changed(); };
                check.Unchecked += (_, _) => { field.Value = ""; Changed(); };
                System.Windows.Automation.AutomationProperties.SetName(check, name);
                return check;
            }
            case FieldType.Date:
            {
                // Dates follow Windows' regional settings, not the interface language.
                var picker = new DatePicker { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 220, Language = System.Windows.Markup.XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag) };
                if (FieldValues.TryParseDate(field.Value, out var d)) picker.SelectedDate = d;
                picker.SelectedDateChanged += (_, _) => { field.Value = picker.SelectedDate is { } s ? FieldValues.FormatDate(s) : ""; Changed(); };
                System.Windows.Automation.AutomationProperties.SetName(picker, name);
                return picker;
            }
            case FieldType.Number:
            {
                var box = new TextBox { Text = field.Value, MaxWidth = 220, MinWidth = 120, HorizontalAlignment = HorizontalAlignment.Left };
                box.TextChanged += (_, _) => { field.Value = box.Text; Changed(); };
                System.Windows.Automation.AutomationProperties.SetName(box, name);
                return box;
            }
            default:
                return TextControl(field);
        }
    }

    /// <summary>The links of each text field while it is edited, by its descripGrp; kept even while their text is
    /// missing from the value, so a link survives retyping its text.</summary>
    private readonly Dictionary<System.Xml.Linq.XElement, List<FieldLink>> _links = [];

    /// <summary>A text box, with the field's cross-references listed under it and a button to add one.</summary>
    private FrameworkElement TextControl(Field field)
    {
        if (!_links.TryGetValue(field.Xml, out var links)) _links[field.Xml] = links = field.Links.ToList();
        var panel = new StackPanel();
        var box = new TextBox
        {
            Text = field.Value,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 34,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 220,
        };
        System.Windows.Automation.AutomationProperties.SetName(box, field.Type);
        // The value reads in the direction of the language the field belongs to; an entry field, in its text's.
        var locale = (string?)field.Xml.Ancestors("languageGrp").FirstOrDefault()?.Element("language")?.Attribute("lang");
        box.FlowDirection = locale is null ? LanguageManager.DirectionOfText(field.Value, LanguageManager.Direction) : LanguageManager.DirectionOf(locale);
        if (locale is not null && LanguageManager.XmlLanguageOf(locale) is { } xmlLang) box.Language = xmlLang;
        panel.Children.Add(box);

        var chips = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(chips);

        void DrawLinks()
        {
            chips.Children.Clear();
            foreach (var link in links)
            {
                var found = box.Text.Contains(link.Text, StringComparison.Ordinal);
                // The arrow points from the text to the target in the interface's reading direction.
                var arrow = LanguageManager.IsRightToLeft ? "←" : "→";
                var text = new TextBlock { Text = $"{link.Text}  {arrow}  {LinkTargetText(link)}", VerticalAlignment = VerticalAlignment.Center };
                text.SetResourceReference(TextBlock.ForegroundProperty, found ? "Brand" : "Warning");
                if (!found) text.ToolTip = Strings.Ed_LinkTextMissing;
                var remove = UiKit.IconButton("Close", Strings.Ed_RemoveLink, (_, _) =>
                {
                    links.Remove(link);
                    field.SetValue(box.Text, links);
                    Changed();
                    DrawLinks();
                }, size: 11);
                remove.Width = remove.Height = 24;
                var chip = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 0, 2, 0), Margin = new Thickness(0, 0, 6, 4), Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { text, remove } } };
                chip.SetResourceReference(Border.BackgroundProperty, found ? "BrandSoft" : "WarningSoft");
                chips.Children.Add(chip);
            }
            var add = UiKit.Button("GhostButton", Strings.Ed_AddLink, (_, _) =>
            {
                var selected = box.SelectedText.Trim();
                if (selected.Length == 0)
                {
                    MessageDialog.Show(Window.GetWindow(this), Strings.Ed_LinkSelectFirst, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
                    box.Focus();
                    return;
                }
                if (LinkDialog.Ask(Window.GetWindow(this)!, _termbase.Termbase, selected) is not { } link) return;
                links.Add(link);
                // Links are placed in the order their text comes in the value.
                links.Sort((a, b) => box.Text.IndexOf(a.Text, StringComparison.Ordinal).CompareTo(box.Text.IndexOf(b.Text, StringComparison.Ordinal)));
                field.SetValue(box.Text, links);
                Changed();
                DrawLinks();
            }, icon: "Link", tooltip: Strings.Ed_AddLinkTip);
            add.Padding = new Thickness(6, 3, 6, 3);
            chips.Children.Add(add);
        }

        box.TextChanged += (_, _) =>
        {
            field.SetValue(box.Text, links);
            Changed();
            DrawLinks();
        };
        DrawLinks();
        return panel;
    }

    private static string LinkTargetText(FieldLink link) => link.Kind switch
    {
        "Clink" => string.Format(CultureInfo.CurrentCulture, Strings.Entry_Number, link.Target),
        _ => link.Target,
    };

    /// <summary>A multimedia field: a preview of an image, the file's name, and a button to choose another file.</summary>
    private FrameworkElement FileControl(Field field)
    {
        // Wraps, so the name and button go under the picture in a narrow column (entry fields beside the languages).
        var panel = new WrapPanel();
        var file = field.PendingFile ?? (field.MultimediaId is int id ? _termbase.Termbase.GetFile(id) : null);
        if (file is { IsImage: true } && Thumbnail(file) is { } image)
        {
            image.Margin = new Thickness(0, 0, 12, 0);
            panel.Children.Add(image);
        }
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(Note(field.Value.Length > 0 ? field.Value : Strings.Ed_NoFile));
        var choose = UiKit.Button("SecondaryButton", Strings.Ed_ChooseFile, (_, _) => ChooseFile(field), icon: "Open");
        choose.HorizontalAlignment = HorizontalAlignment.Left;
        choose.Margin = new Thickness(0, 6, 0, 0);
        right.Children.Add(choose);
        panel.Children.Add(right);
        return panel;
    }

    /// <summary>The largest file accepted for a multimedia field.</summary>
    private const long MaxFileBytes = 20 * 1024 * 1024;

    private void ChooseFile(Field field)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Strings.Ed_ChooseFileTitle, Filter = Strings.Ed_FileFilter, CheckFileExists = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var info = new FileInfo(dialog.FileName);
        if (info.Length > MaxFileBytes)
        {
            MessageDialog.Show(Window.GetWindow(this), string.Format(CultureInfo.CurrentCulture, Strings.Ed_FileTooBig, LanguageManager.Data(info.Name), MaxFileBytes / (1024 * 1024)), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        try
        {
            field.AttachFile(new StoredFile(info.Extension.TrimStart('.').ToLowerInvariant(), File.ReadAllBytes(info.FullName)), info.Name);
            Changed(rebuild: true);
        }
        catch (IOException ex)
        {
            MessageDialog.Show(Window.GetWindow(this), ex.Message, Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
    }

    private static Image? Thumbnail(StoredFile file)
    {
        try
        {
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 240;
            bmp.StreamSource = new MemoryStream(file.Data);
            bmp.EndInit();
            bmp.Freeze();
            return new Image { Source = bmp, Width = 120, Stretch = Stretch.Uniform };
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static TextBlock Note(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    /// <summary>A text button that opens a menu of choices.</summary>
    private static Button AddMenuButton(string text, IEnumerable<(string Label, Action Run)> choices)
    {
        var menu = new ContextMenu();
        foreach (var (label, run) in choices)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        Button? button = null;
        button = UiKit.Button("GhostButton", text, (_, _) =>
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }, icon: "Plus");
        button.HorizontalAlignment = HorizontalAlignment.Left;
        return button;
    }

    /// <summary>A new field starts empty, except a picklist, which starts on its first value.</summary>
    private static string InitialValue(FieldDefinition? fd) => fd?.Type == FieldType.Picklist && fd.Picklist.Count > 0 ? fd.Picklist[0] : "";

    /// <summary>
    /// Adds a level's starting fields that aren't there yet, in the definition's order: the mandatory ones (empty, or
    /// a picklist on its first value) and those the input model has at this place, with its value (#65).
    /// </summary>
    private static void StartFields(TermbaseDefinition def, StructureNode? level, DefinitionUsage.Place place, TermbaseInputModel? model, IEnumerable<Field> existing, Func<string, string, Field> add)
    {
        if (level is null) return;
        var present = existing.Select(f => f.Type).ToHashSet(StringComparer.Ordinal);
        foreach (var node in EntryValidator.FieldsAt(level))
        {
            var mf = model?.Field(node.Name, place);
            if ((!node.Mandatory && mf is null) || present.Contains(node.Name)) continue;
            add(node.Name, mf is { Value.Length: > 0 } ? mf.Value : InitialValue(def.Field(node.Name)));
        }
    }

    /// <summary>
    /// Prepares a new entry: its starting entry fields and, for each language given, its starting fields and a term to
    /// fill in with its starting fields (<see cref="StartFields"/>).
    /// </summary>
    public static Entry NewEntry(TermbaseDefinition def, IEnumerable<IndexDefinition> languages, TermbaseInputModel? model = null)
    {
        var e = Entry.New();
        var index = def.IndexLevel;
        var term = def.TermLevel;
        StartFields(def, def.Structure, DefinitionUsage.Place.Entry, model, [], (t, v) => e.AddField(t, v));
        foreach (var l in languages)
        {
            var lg = e.AddLanguage(l.Name, l.Locale);
            StartFields(def, index, DefinitionUsage.Place.Language, model, [], (t, v) => lg.AddField(t, v));
            var tg = lg.AddTerm("");
            StartFields(def, term, DefinitionUsage.Place.Term, model, [], (t, v) => tg.AddField(t, v));
        }
        return e;
    }

    // ---- changes, saving, cancelling ----

    private void Changed(bool rebuild = false)
    {
        Dirty = true;
        if (rebuild)
        {
            var offset = _scroll.VerticalOffset;
            var sideOffset = _sideScroll.VerticalOffset;
            Build();
            _scroll.ScrollToVerticalOffset(offset);
            _sideScroll.ScrollToVerticalOffset(sideOffset);
        }
    }

    private void FocusFirstEmpty()
    {
        Dispatcher.BeginInvoke(() =>
        {
            // Terms in a folded language are passed over.
            var box = Descendants<TextBox>(_body).FirstOrDefault(b => (string?)b.Tag == "term" && b.Text.Length == 0 && b.IsVisible)
                ?? Descendants<TextBox>(_body).FirstOrDefault(b => (string?)b.Tag == "term" && b.IsVisible);
            box?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    public void Save()
    {
        // The input model's required fields count as mandatory (#65).
        var problems = EntryValidator.Check(_entry, _model?.Require(Def) ?? Def);
        ShowProblems(problems);
        if (problems.Any(p => p.IsError)) return;
        try
        {
            int id;
            if (_isNew) id = _termbase.Termbase.AddEntry(_entry, _user);
            else
            {
                try
                {
                    _termbase.Termbase.UpdateEntry(_entry, _user, expectedStored: _storedAtStart);
                }
                catch (EntryChangedException changed)
                {
                    // Another program saved or deleted the entry while it was being edited here.
                    var question = changed.Deleted ? Strings.Ed_DeletedElsewhere : Strings.Ed_ChangedElsewhere;
                    if (MessageDialog.Show(Window.GetWindow(this), question, Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                        return;
                    if (changed.Deleted)
                    {
                        _entry.Id = 0;
                        id = _termbase.Termbase.AddEntry(_entry, _user);
                        Finish(id);
                        return;
                    }
                    _termbase.Termbase.UpdateEntry(_entry, _user);
                }
                id = _entry.Id;
            }
            Finish(id);
        }
        catch (Exception ex) when (ex is TermbaseException or Microsoft.Data.Sqlite.SqliteException)
        {
            Log.Error("Saving an entry failed.", ex);
            MessageDialog.Show(Window.GetWindow(this), string.Format(CultureInfo.CurrentCulture, Strings.Ed_SaveFailed, ex is TermbaseException t ? LibraryText.Describe(t) : LanguageManager.Data(ex.Message)), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
        }
    }

    private void Finish(int id)
    {
        Dirty = false;
        Log.Info($"Saved entry {id} in {Path.GetFileName(_termbase.FilePath)}.");
        _saved(id);
    }

    public void Cancel()
    {
        if (Dirty && MessageDialog.Show(Window.GetWindow(this), Strings.Ed_DiscardQuestion, Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
            return;
        Dirty = false;
        _cancelled();
    }

    private void ShowProblems(List<EntryProblem> problems)
    {
        _problems.Children.Clear();
        foreach (var p in problems)
        {
            var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 4) };
            box.SetResourceReference(Border.BackgroundProperty, "WarningSoft");
            var text = new TextBlock { Text = Message(p), TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, p.IsError ? "Danger" : "Warning");
            box.Child = text;
            _problems.Children.Add(box);
        }
        if (problems.Count > 0) System.Windows.Automation.AutomationProperties.SetName(_problems, string.Join(" ", problems.Select(Message)));
    }

    private static string Where(string where) => where.Length == 0 ? Strings.Ed_AtEntry : LanguageManager.Data(where);

    public static string Message(EntryProblem p) => p.Kind switch
    {
        ProblemKind.NoTerms => Strings.Pr_NoTerms,
        ProblemKind.UnknownLanguage => string.Format(CultureInfo.CurrentCulture, Strings.Pr_UnknownLanguage, LanguageManager.Data(p.Values[0])),
        ProblemKind.EmptyTerm => string.Format(CultureInfo.CurrentCulture, Strings.Pr_EmptyTerm, LanguageManager.Data(p.Values[0])),
        ProblemKind.MissingField => string.Format(CultureInfo.CurrentCulture, Strings.Pr_MissingField, LanguageManager.Data(p.Values[0]), Where(p.Values[1])),
        ProblemKind.RepeatedField => string.Format(CultureInfo.CurrentCulture, Strings.Pr_RepeatedField, LanguageManager.Data(p.Values[0]), Where(p.Values[1])),
        ProblemKind.NotInPicklist => string.Format(CultureInfo.CurrentCulture, Strings.Pr_NotInPicklist, LanguageManager.Data(p.Values[0]), LanguageManager.Data(p.Values[1])),
        ProblemKind.NotANumber => string.Format(CultureInfo.CurrentCulture, Strings.Pr_NotANumber, LanguageManager.Data(p.Values[0]), LanguageManager.Data(p.Values[1])),
        ProblemKind.NotADate => string.Format(CultureInfo.CurrentCulture, Strings.Pr_NotADate, LanguageManager.Data(p.Values[0]), LanguageManager.Data(p.Values[1])),
        ProblemKind.EmptyField => string.Format(CultureInfo.CurrentCulture, Strings.Pr_EmptyField, LanguageManager.Data(p.Values[0])),
        ProblemKind.FieldNotInStructure => string.Format(CultureInfo.CurrentCulture, Strings.Pr_FieldNotInStructure, LanguageManager.Data(p.Values[0]), Where(p.Values[1])),
        _ => p.Kind.ToString(),
    };
}
