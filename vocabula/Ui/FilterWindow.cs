using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// A filter (#53, TDD 9.12): its name and description, and its conditions as sentences ("Entries where Status on each
/// term in the source language is Approved", "and a term in German is missing"), each built from a translated phrase
/// with the choices in place.  Below, how many entries match, counted as the sentences change.  Saving writes it in
/// the termbase in the form Trados Studio and MultiTerm read.
/// </summary>
public sealed class FilterWindow : Window
{
    private readonly OpenTermbase _open;
    private readonly TermbaseFilter? _editing;
    private readonly string? _source, _target;
    private readonly Action<long?, string> _done;
    private TermbaseDefinition Def => _open.Termbase.Definition;

    private readonly TextBox _name = new() { MinWidth = 260, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _description = new() { MinWidth = 420, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _rows = new();
    private readonly List<Row> _conditions = [];
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 0) };
    private readonly Button _save;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private CancellationTokenSource? _counting;
    private bool _quiet;

    public FilterWindow(OpenTermbase open, TermbaseFilter? editing, string? source, string? target, Action<long?, string> done)
    {
        _open = open;
        _editing = editing;
        _source = source;
        _target = target;
        _done = done;
        Title = string.Format(CultureInfo.CurrentCulture, Strings.Filter_Title, LanguageManager.Data(open.Summary.Name));
        Width = 900;
        Height = 600;
        MinWidth = 600;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        _save = UiKit.Button("PrimaryButton", Strings.Filter_Save, (_, _) => Save(), icon: "Check");
        _save.MinWidth = 120;
        _save.IsDefault = true;
        var cancel = UiKit.Button("SecondaryButton", Strings.Filter_Cancel, (_, _) => Close());
        cancel.IsCancel = true;
        cancel.MinWidth = 90;
        cancel.Margin = new Thickness(8, 0, 0, 0);

        var head = new StackPanel();
        var heading = UiKit.Text(editing is null ? Strings.Filter_HeadingNew : Strings.Filter_HeadingEdit, "H3");
        heading.Margin = new Thickness(0, 0, 0, 4);
        head.Children.Add(heading);
        head.Children.Add(new TextBlock { Text = Strings.Filter_Caption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        head.Children.Add(Labelled(Strings.Filter_Name, _name));
        head.Children.Add(Labelled(Strings.Filter_Description, _description));

        var sentenceBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 12, 0, 0) };
        sentenceBox.SetResourceReference(Border.BackgroundProperty, "BrandSoft");
        var inner = new StackPanel();
        AutomationProperties.SetName(_rows, Strings.Filter_Conditions);
        inner.Children.Add(_rows);
        var add = UiKit.Button("GhostButton", Strings.Filter_AddCondition, (_, _) => AddRow(null, focus: true), icon: "Plus");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 6, 0, 0);
        inner.Children.Add(add);
        sentenceBox.Child = inner;

        var body = new StackPanel();
        body.Children.Add(sentenceBox);
        body.Children.Add(_hint);
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
        body.Children.Add(_summary);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(_save, Dock.Right);
        footer.Children.Add(cancel);
        footer.Children.Add(_save);
        if (editing is not null)
        {
            var delete = UiKit.Button("GhostButton", Strings.Filter_Delete, (_, _) => Delete(), icon: "Trash");
            DockPanel.SetDock(delete, Dock.Left);
            footer.Children.Add(delete);
        }

        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(footer);
        root.Children.Add(scroll);
        var frame = new Border { Padding = new Thickness(20, 16, 20, 16), Child = root };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Content = frame;
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.Filters);

        _name.Text = editing?.Name ?? "";
        _description.Text = editing?.Description ?? "";
        _name.TextChanged += (_, _) => Changed();
        _quiet = true;
        foreach (var c in editing?.Conditions ?? []) AddRow(c, focus: false);
        if (_conditions.Count == 0) AddRow(null, focus: false);
        _quiet = false;
        _timer.Tick += (_, _) => { _timer.Stop(); _ = Count(); };
        Closing += (_, _) => _counting?.Cancel();
        Changed();
        Loaded += (_, _) => (_name.Text.Length == 0 ? _name : (Control)_conditions[0].Subject).Focus();
    }

    private static StackPanel Labelled(string label, Control box)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(new TextBlock { Text = label, Style = UiKit.Res<Style>("Caption"), Margin = new Thickness(2, 0, 0, 4) });
        AutomationProperties.SetName(box, label);
        panel.Children.Add(box);
        return panel;
    }

    // ---- what a condition can be about ----

    /// <summary>A subject to choose: the term (any, or the first), a field at one place, history, or the entry number.</summary>
    private sealed record Subject(FilterSubject Kind, string? Field, FilterLevel Level, bool FirstTerm = false);

    /// <summary>How a subject's values compare.</summary>
    private enum ValueKind { Term, Text, Picklist, Number, Date, YesNo, Media, User, EntryNumber }

    private ValueKind KindOf(Subject s) => s.Kind switch
    {
        FilterSubject.Term => ValueKind.Term,
        FilterSubject.CreatedOn or FilterSubject.ChangedOn => ValueKind.Date,
        FilterSubject.CreatedBy or FilterSubject.ChangedBy => ValueKind.User,
        FilterSubject.EntryNumber => ValueKind.EntryNumber,
        _ => (s.Field is { } f ? Def.Field(f)?.Type : null) switch
        {
            FieldType.Picklist => ValueKind.Picklist,
            FieldType.Number => ValueKind.Number,
            FieldType.Date => ValueKind.Date,
            FieldType.Boolean => ValueKind.YesNo,
            FieldType.Multimedia => ValueKind.Media,
            _ => ValueKind.Text,
        },
    };

    /// <summary>Where the definition places a field.</summary>
    private List<FilterLevel> Places(string field)
    {
        var places = new List<FilterLevel>();
        bool At(StructureNode? level) => level?.Children.Any(c => c.Level == StructureLevel.Field && c.Name == field) == true;
        if (At(Def.Structure)) places.Add(FilterLevel.Entry);
        if (At(Def.IndexLevel)) places.Add(FilterLevel.Language);
        if (At(Def.TermLevel)) places.Add(FilterLevel.Term);
        return places;
    }

    private IEnumerable<(string Label, Subject Subject)> Subjects()
    {
        yield return (Strings.Filter_SubjectTerm, new Subject(FilterSubject.Term, null, FilterLevel.Language));
        yield return (Strings.Filter_SubjectFirstTerm, new Subject(FilterSubject.Term, null, FilterLevel.Language, FirstTerm: true));
        foreach (var f in Def.Fields.Where(f => f.Name.Length > 0))
        {
            var places = Places(f.Name);
            if (places.Count == 0) places.Add(FilterLevel.Entry);
            foreach (var p in places)
                yield return (places.Count == 1 ? f.Name : string.Format(CultureInfo.CurrentCulture, Strings.Filter_FieldAt, f.Name, PlaceName(p)), new Subject(FilterSubject.Field, f.Name, p));
        }
        yield return (Strings.Filter_SubjectCreatedOn, new Subject(FilterSubject.CreatedOn, null, FilterLevel.Entry));
        yield return (Strings.Filter_SubjectChangedOn, new Subject(FilterSubject.ChangedOn, null, FilterLevel.Entry));
        yield return (Strings.Filter_SubjectCreatedBy, new Subject(FilterSubject.CreatedBy, null, FilterLevel.Entry));
        yield return (Strings.Filter_SubjectChangedBy, new Subject(FilterSubject.ChangedBy, null, FilterLevel.Entry));
        yield return (Strings.Filter_SubjectEntryNumber, new Subject(FilterSubject.EntryNumber, null, FilterLevel.Entry));
    }

    private static string PlaceName(FilterLevel level) => level switch
    {
        FilterLevel.Entry => Strings.Batch_PlaceEntry,
        FilterLevel.Language => Strings.Batch_PlaceLanguage,
        _ => Strings.Batch_PlaceTerm,
    };

    private static IReadOnlyList<FilterOperator> Operators(ValueKind kind) => kind switch
    {
        ValueKind.Term => [FilterOperator.Equals, FilterOperator.NotEqual, FilterOperator.BeginsWith, FilterOperator.DoesntBeginWith, FilterOperator.Contains,
            FilterOperator.DoesntContain, FilterOperator.EndsWith, FilterOperator.IsNotMissing, FilterOperator.IsMissing, FilterOperator.HasSynonyms, FilterOperator.NoSynonyms],
        ValueKind.Text => [FilterOperator.Equals, FilterOperator.NotEqual, FilterOperator.BeginsWith, FilterOperator.DoesntBeginWith, FilterOperator.Contains,
            FilterOperator.DoesntContain, FilterOperator.EndsWith, FilterOperator.IsNotMissing, FilterOperator.IsMissing, FilterOperator.HasXRef, FilterOperator.XRefTo],
        ValueKind.User => [FilterOperator.Equals, FilterOperator.NotEqual, FilterOperator.BeginsWith, FilterOperator.Contains],
        ValueKind.Picklist => [FilterOperator.Equals, FilterOperator.NotEqual, FilterOperator.IsNotMissing, FilterOperator.IsMissing],
        ValueKind.Number => [FilterOperator.Equals, FilterOperator.NotEqual, FilterOperator.Greater, FilterOperator.Less, FilterOperator.Between, FilterOperator.IsNotMissing, FilterOperator.IsMissing],
        ValueKind.EntryNumber => [FilterOperator.Equals, FilterOperator.NotEqual, FilterOperator.Greater, FilterOperator.Less, FilterOperator.Between],
        ValueKind.Date => [FilterOperator.Equals, FilterOperator.NotEqual, FilterOperator.Greater, FilterOperator.Less, FilterOperator.Between, FilterOperator.IsNotMissing, FilterOperator.IsMissing],
        ValueKind.YesNo => [FilterOperator.Equals, FilterOperator.NotEqual],
        _ => [FilterOperator.IsNotMissing, FilterOperator.IsMissing],
    };

    /// <summary>The words for an operator, as the kind of value reads it.</summary>
    internal static string OperatorLabel(FilterOperator op, bool date, bool yesNo) => op switch
    {
        FilterOperator.Equals when yesNo => Strings.Filter_OpTicked,
        FilterOperator.NotEqual when yesNo => Strings.Filter_OpNotTicked,
        FilterOperator.Equals when date => Strings.Filter_OpOn,
        FilterOperator.NotEqual when date => Strings.Filter_OpNotOn,
        FilterOperator.Greater when date => Strings.Filter_OpAfter,
        FilterOperator.Less when date => Strings.Filter_OpBefore,
        FilterOperator.Equals => Strings.Filter_OpIs,
        FilterOperator.NotEqual => Strings.Filter_OpIsNot,
        FilterOperator.Greater => Strings.Filter_OpMore,
        FilterOperator.Less => Strings.Filter_OpLess,
        FilterOperator.Between => Strings.Filter_OpBetween,
        FilterOperator.BeginsWith => Strings.Filter_OpStartsWith,
        FilterOperator.DoesntBeginWith => Strings.Filter_OpNotStartsWith,
        FilterOperator.Contains => Strings.Filter_OpContains,
        FilterOperator.DoesntContain => Strings.Filter_OpNotContains,
        FilterOperator.EndsWith => Strings.Filter_OpEndsWith,
        FilterOperator.IsMissing => Strings.Filter_OpMissing,
        FilterOperator.IsNotMissing => Strings.Filter_OpExists,
        FilterOperator.HasXRef => Strings.Filter_OpHasLink,
        FilterOperator.XRefTo => Strings.Filter_OpLinksTo,
        FilterOperator.HasSynonyms => Strings.Filter_OpSynonyms,
        _ => Strings.Filter_OpNoSynonyms,
    };

    private static bool NeedsValue(FilterOperator op, ValueKind kind) =>
        kind != ValueKind.YesNo && op is not (FilterOperator.IsMissing or FilterOperator.IsNotMissing or FilterOperator.HasXRef or FilterOperator.HasSynonyms or FilterOperator.NoSynonyms);

    // ---- one condition ----

    private sealed class Row
    {
        public readonly WrapPanel Panel = new();
        public readonly ComboBox Join = Combo(Strings.Filter_SlotJoin);
        public readonly ComboBox Subject = Combo(Strings.Filter_SlotSubject);
        public readonly ComboBox Language = Combo(Strings.Batch_SlotLanguage);
        public readonly ComboBox Operator = Combo(Strings.Filter_SlotOperator);
        public readonly TextBox Value = Box(Strings.Filter_SlotValue);
        public readonly TextBox Value2 = Box(Strings.Filter_SlotValue2);
        public readonly ComboBox Pick = Combo(Strings.Filter_SlotValue);
        public Button Remove = null!;
        /// <summary>What a condition read from the file had that the sentence doesn't show: its level for history, its terms.</summary>
        public FilterLevel? HistoryLevel;
        public FilterTerms Terms;
    }

    private static ComboBox Combo(string name)
    {
        var c = new ComboBox { Margin = new Thickness(0, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center, MinWidth = 60 };
        AutomationProperties.SetName(c, name);
        return c;
    }

    private static TextBox Box(string name)
    {
        var b = new TextBox { MinWidth = 130, MaxWidth = 300, Margin = new Thickness(0, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(b, name);
        return b;
    }

    private static ComboBoxItem Item(string text, object? tag) => new() { Content = text, Tag = tag };

    private static T? Chosen<T>(ComboBox box) => box.SelectedItem is ComboBoxItem { Tag: T t } ? t : default;

    private static void Choose(ComboBox box, Func<object?, bool> wanted) =>
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => wanted(i.Tag)) ?? (box.Items.Count > 0 ? box.Items[0] : null);

    private void AddRow(FilterCondition? from, bool focus)
    {
        var row = new Row();
        row.Remove = UiKit.IconButton("Trash", Strings.Filter_RemoveCondition, (_, _) => RemoveRow(row), 14);
        row.Remove.VerticalAlignment = VerticalAlignment.Center;
        row.Join.Items.Add(Item(Strings.Filter_JoinAnd, true));
        row.Join.Items.Add(Item(Strings.Filter_JoinOr, false));
        foreach (var (label, subject) in Subjects()) row.Subject.Items.Add(Item(label, subject));
        var wasQuiet = _quiet;
        _quiet = true;
        if (from is null) row.Subject.SelectedIndex = 0;
        else Load(row, from);
        Choose(row.Join, t => (bool?)t == (from?.And ?? true));
        FillLanguages(row, from?.Index ?? FilterCondition.Source);
        FillOperators(row, from?.Operator);
        if (from is not null)
        {
            row.Value.Text = KindOf(Chosen<Subject>(row.Subject)!) == ValueKind.YesNo ? "" : from.Value1;
            row.Value2.Text = from.Value2;
        }
        FillPick(row);
        _quiet = wasQuiet;
        foreach (var combo in new[] { row.Join, row.Language, row.Operator, row.Pick })
            combo.SelectionChanged += (_, _) => { if (!_quiet) { Layout(row); Changed(); } };
        row.Subject.SelectionChanged += (_, _) =>
        {
            if (_quiet) return;
            _quiet = true;
            row.HistoryLevel = null;
            row.Terms = FilterTerms.Any;
            FillLanguages(row, Chosen<string>(row.Language) ?? FilterCondition.Source);
            FillOperators(row, Chosen<FilterOperator?>(row.Operator));
            FillPick(row);
            _quiet = false;
            Layout(row);
            Changed();
        };
        foreach (var box in new[] { row.Value, row.Value2 }) box.TextChanged += (_, _) => { if (!_quiet) Changed(); };
        _conditions.Add(row);
        _rows.Children.Add(row.Panel);
        Layout(row);
        Renumber();
        if (!_quiet) Changed();
        if (focus) row.Subject.Focus();
    }

    /// <summary>Puts a condition read from the termbase into a row's subject, adding a choice for one the definition doesn't have.</summary>
    private void Load(Row row, FilterCondition c)
    {
        var subject = c.Subject switch
        {
            FilterSubject.Term => new Subject(FilterSubject.Term, null, FilterLevel.Language, c.Terms == FilterTerms.First || c.Path == FilterCondition.FirstTermPath),
            FilterSubject.Field => new Subject(FilterSubject.Field, c.Field, c.Level),
            _ => new Subject(c.Subject, null, FilterLevel.Entry),
        };
        if (c.Subject is FilterSubject.CreatedBy or FilterSubject.CreatedOn or FilterSubject.ChangedBy or FilterSubject.ChangedOn && c.Level != FilterLevel.Entry)
            row.HistoryLevel = c.Level;
        if (c.Terms == FilterTerms.Synonym) row.Terms = FilterTerms.Synonym;
        if (!row.Subject.Items.Cast<ComboBoxItem>().Any(i => Equals(i.Tag, subject)))
            row.Subject.Items.Add(Item(subject.Field is { } f ? string.Format(CultureInfo.CurrentCulture, Strings.Filter_FieldAt, f, PlaceName(subject.Level)) : c.Path, subject));
        Choose(row.Subject, t => Equals(t, subject));
    }

    private bool HasLanguage(Row row) =>
        Chosen<Subject>(row.Subject) is { } s && (s.Level != FilterLevel.Entry || row.HistoryLevel is not null and not FilterLevel.Entry);

    private void FillLanguages(Row row, string index)
    {
        row.Language.Items.Clear();
        row.Language.Items.Add(Item(Strings.Batch_AnyLanguage, FilterCondition.AnyIndex));
        row.Language.Items.Add(Item(Strings.Filter_SourceLanguage, FilterCondition.Source));
        row.Language.Items.Add(Item(Strings.Filter_TargetLanguage, FilterCondition.Target));
        foreach (var l in _open.Termbase.Indexes)
            row.Language.Items.Add(Item(string.Format(CultureInfo.CurrentCulture, Strings.Batch_InLanguage, LanguageManager.Data(l.Name)), l.Name));
        if (index is not (FilterCondition.EntryLevel or "") && !row.Language.Items.Cast<ComboBoxItem>().Any(i => string.Equals((string?)i.Tag, index, StringComparison.OrdinalIgnoreCase)))
            row.Language.Items.Add(Item(string.Format(CultureInfo.CurrentCulture, Strings.Batch_InLanguage, LanguageManager.Data(index)), index));
        Choose(row.Language, t => string.Equals((string?)t, index is FilterCondition.EntryLevel or "" ? FilterCondition.Source : index, StringComparison.OrdinalIgnoreCase));
    }

    private void FillOperators(Row row, FilterOperator? wanted)
    {
        var kind = KindOf(Chosen<Subject>(row.Subject)!);
        row.Operator.Items.Clear();
        var ops = Operators(kind).ToList();
        if (wanted is { } w && !ops.Contains(w)) ops.Add(w);
        foreach (var op in ops) row.Operator.Items.Add(Item(OperatorLabel(op, kind == ValueKind.Date, kind == ValueKind.YesNo), op));
        Choose(row.Operator, t => (FilterOperator?)t == wanted);
    }

    /// <summary>For a picklist field, its values to choose from.</summary>
    private void FillPick(Row row)
    {
        row.Pick.Items.Clear();
        if (Chosen<Subject>(row.Subject) is { Field: { } f } && Def.Field(f) is { Type: FieldType.Picklist } d)
            foreach (var v in d.Picklist) row.Pick.Items.Add(Item(v, v));
        Choose(row.Pick, t => (string?)t == row.Value.Text);
    }

    private void RemoveRow(Row row)
    {
        var at = _conditions.IndexOf(row);
        _conditions.Remove(row);
        _rows.Children.Remove(row.Panel);
        if (_conditions.Count == 0) AddRow(null, focus: true);
        else
        {
            Layout(_conditions[0]);
            Renumber();
            _conditions[Math.Min(at, _conditions.Count - 1)].Subject.Focus();
        }
        Changed();
    }

    private void Renumber()
    {
        for (var i = 0; i < _conditions.Count; i++)
        {
            AutomationProperties.SetName(_conditions[i].Panel, string.Format(CultureInfo.CurrentCulture, Strings.Filter_ConditionName, i + 1));
            if (i == 0) Layout(_conditions[0]);
        }
    }

    /// <summary>Lays a row out from its phrase: the words, and the choices where its places are.</summary>
    private void Layout(Row row)
    {
        var focused = Keyboard.FocusedElement as Control;
        row.Panel.Children.Clear();
        var first = _conditions.IndexOf(row) <= 0;
        var subject = Chosen<Subject>(row.Subject);
        var kind = subject is null ? ValueKind.Text : KindOf(subject);
        var op = Chosen<FilterOperator?>(row.Operator) ?? FilterOperator.Equals;
        var needsValue = NeedsValue(op, kind);
        var pick = kind == ValueKind.Picklist && row.Pick.Items.Count > 0;
        var phrase = first ? Strings.Filter_RowFirst : Strings.Filter_Row;
        var slots = new Dictionary<string, Control?>
        {
            ["join"] = first ? null : row.Join,
            ["subject"] = row.Subject,
            ["language"] = HasLanguage(row) ? row.Language : null,
            ["operator"] = row.Operator,
            ["value"] = needsValue ? pick ? row.Pick : row.Value : null,
            ["second"] = needsValue && op == FilterOperator.Between ? row.Value2 : null,
        };
        var at = 0;
        var between = Strings.Filter_RowBetween;
        foreach (Match m in Regex.Matches(phrase, @"\{(\w+)\}"))
        {
            Words(row.Panel, phrase[at..m.Index]);
            var name = m.Groups[1].Value;
            if (name == "value" && slots["second"] is not null)
            {
                // "between 3 and 5": the two values laid out by their own phrase.
                var bat = 0;
                foreach (Match b in Regex.Matches(between, @"\{(\w+)\}"))
                {
                    Words(row.Panel, between[bat..b.Index]);
                    if (slots.TryGetValue(b.Groups[1].Value, out var c2) && c2 is not null) row.Panel.Children.Add(c2);
                    bat = b.Index + b.Length;
                }
                Words(row.Panel, between[bat..]);
            }
            else if (slots.TryGetValue(name, out var control) && control is not null) row.Panel.Children.Add(control);
            at = m.Index + m.Length;
        }
        Words(row.Panel, phrase[at..]);
        row.Panel.Children.Add(row.Remove);
        if (focused is not null && row.Panel.Children.Contains(focused)) focused.Focus();
    }

    private static void Words(Panel panel, string text)
    {
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var punctuation = word.All(char.IsPunctuation);
            panel.Children.Add(new TextBlock { Text = word, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(punctuation ? -4 : 0, 2, 6, 2), FontSize = 14 });
        }
    }

    // ---- the conditions ----

    private FilterCondition? ConditionOf(Row row, bool first)
    {
        if (Chosen<Subject>(row.Subject) is not { } s || Chosen<FilterOperator?>(row.Operator) is not { } op) return null;
        var kind = KindOf(s);
        var language = HasLanguage(row) ? Chosen<string>(row.Language) ?? FilterCondition.AnyIndex : FilterCondition.EntryLevel;
        var v1 = !NeedsValue(op, kind) ? kind == ValueKind.YesNo ? FieldValues.BooleanTrue : ""
            : kind == ValueKind.Picklist && row.Pick.Items.Count > 0 ? Chosen<string>(row.Pick) ?? "" : row.Value.Text.Trim();
        var v2 = NeedsValue(op, kind) && op == FilterOperator.Between ? row.Value2.Text.Trim() : "";
        var c = s.Kind switch
        {
            FilterSubject.Term => FilterCondition.Term(language, op, v1, v2) with { Terms = s.FirstTerm ? FilterTerms.First : row.Terms },
            FilterSubject.Field => FilterCondition.OnField(s.Field!, s.Level, language, op, v1, v2),
            FilterSubject.EntryNumber => new FilterCondition(FilterCondition.EntryLevel, FilterCondition.EntryNumberPath, FilterLevel.Entry, op, v1, v2),
            _ => new FilterCondition(row.HistoryLevel is null or FilterLevel.Entry ? FilterCondition.EntryLevel : language,
                FilterCondition.HistoryPath(s.Kind is FilterSubject.CreatedBy or FilterSubject.CreatedOn, s.Kind is FilterSubject.CreatedOn or FilterSubject.ChangedOn),
                row.HistoryLevel ?? FilterLevel.Entry, op, v1, v2),
        };
        c = c with { And = first || Chosen<bool?>(row.Join) != false };
        if (!c.IsComplete) return null;
        // Dates and numbers must read as such.
        foreach (var v in new[] { c.Value1, c.Value2 }.Where(v => v.Length > 0 && NeedsValue(op, kind)))
        {
            if (kind == ValueKind.Date && FilterXml.DateKey(v) is null) return null;
            if (kind is ValueKind.Number or ValueKind.EntryNumber && FilterXml.ParseNumber(v) is null) return null;
        }
        return c;
    }

    /// <summary>The conditions the sentences say, or null while one is incomplete.</summary>
    private List<FilterCondition>? Conditions()
    {
        var list = new List<FilterCondition>();
        for (var i = 0; i < _conditions.Count; i++)
        {
            if (ConditionOf(_conditions[i], i == 0) is not { } c) return null;
            list.Add(c);
        }
        return list;
    }

    private void Changed()
    {
        if (_quiet) return;
        var conditions = Conditions();
        _save.IsEnabled = conditions is not null && _name.Text.Trim().Length > 0;
        var date = _conditions.Any(r => Chosen<Subject>(r.Subject) is { } s && KindOf(s) == ValueKind.Date);
        var languages = _conditions.Any(r => HasLanguage(r) && Chosen<string>(r.Language) is FilterCondition.Source or FilterCondition.Target);
        var hints = new List<string>();
        if (date) hints.Add(Strings.Filter_DateHint);
        if (languages)
            hints.Add(string.Format(CultureInfo.CurrentCulture, Strings.Filter_LanguagesNote,
                LanguageManager.Data(_source ?? Strings.Br_NoTarget), LanguageManager.Data(_target ?? Strings.Br_NoTarget)));
        _hint.Text = string.Join("  ", hints);
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _hint.Visibility = hints.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _timer.Stop();
        _timer.Start();
    }

    private async Task Count()
    {
        _counting?.Cancel();
        if (Conditions() is not { } conditions)
        {
            _summary.Text = Strings.Filter_Incomplete;
            return;
        }
        var cancel = _counting = new CancellationTokenSource();
        _summary.Text = Strings.Filter_Counting;
        try
        {
            var tb = _open.Termbase;
            var (count, total) = await Task.Run(() => (tb.FilterEntries(conditions, _source, _target, cancel.Token).Count, tb.EntryCount), cancel.Token);
            if (cancel.IsCancellationRequested) return;
            _summary.Text = string.Format(CultureInfo.CurrentCulture, Strings.Filter_Count, count.ToString("N0", CultureInfo.CurrentCulture), total.ToString("N0", CultureInfo.CurrentCulture));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Error("Counting a filter's entries failed.", ex);
            _summary.Text = Strings.Filter_CountFailed;
        }
    }

    // ---- saving ----

    private void Save()
    {
        if (Conditions() is not { } conditions || _name.Text.Trim().Length == 0) return;
        try
        {
            var name = _name.Text.Trim();
            var id = _open.Termbase.SaveFilter(_editing?.Id, name, _description.Text.Trim(), conditions);
            Log.Info($"Saved filter {id} ({conditions.Count} conditions) in {System.IO.Path.GetFileName(_open.Path)}.");
            _done(id, name);
            Close();
        }
        catch (TermbaseException ex)
        {
            MessageDialog.Show(this, LibraryText.Describe(ex), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            _name.Focus();
            _name.SelectAll();
        }
    }

    private void Delete()
    {
        if (_editing is null) return;
        var question = string.Format(CultureInfo.CurrentCulture, Strings.Filter_DeleteQuestion, LanguageManager.Data(_editing.Name));
        if (MessageDialog.Show(this, question, Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _open.Termbase.DeleteFilter(_editing.Id);
        Log.Info($"Deleted filter {_editing.Id} in {System.IO.Path.GetFileName(_open.Path)}.");
        _done(null, _editing.Name);
        Close();
    }

    /// <summary>For check pictures and the accessibility report: the count as it stands.</summary>
    internal Task CountNow() => Count();
}
