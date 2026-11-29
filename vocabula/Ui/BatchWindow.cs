using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>Where a batch window starts: which entries are on offer, and what the sentence says at first.</summary>
public sealed record BatchStart
{
    /// <summary>The current search, when there is one; the batch then offers all its hits.</summary>
    public SearchQuery? Search { get; init; }
    /// <summary>The entries selected in the list.</summary>
    public IReadOnlyList<int> Selected { get; init; } = [];
    /// <summary>The filter chosen in the Terms panel, by name, with its entries (#53).</summary>
    public (string Name, IReadOnlyList<int> Entries)? Filter { get; init; }
    public BatchVerb Verb { get; init; } = BatchVerb.Change;
    /// <summary>The field to start on, or null for terms.</summary>
    public string? Field { get; init; }
    public bool FieldChosen { get; init; }
    public string? Language { get; init; }
    public BatchMatch Match { get; init; } = BatchMatch.Any;
    /// <summary>Which entries to start on: "hits", "selected", "filter" or "all".</summary>
    public string Scope { get; init; } = "all";
}

/// <summary>
/// Batch changes (#51): one sentence says what to do ("In the 340 search hits, change Status where it is exactly
/// Approved to Preferred"), a live preview below it lists what changes, before and after, and the button says what it
/// will do.  The sentence is built from whole translated phrases with the choices in place, so its order follows the
/// language.  Running is one transaction with progress and Cancel; afterwards the caller offers Undo.
/// </summary>
public sealed class BatchWindow : Window
{
    private readonly OpenTermbase _open;
    private readonly BatchStart _start;
    private readonly string _user;
    private readonly Action<BatchResult, BatchChange> _done;
    private TermbaseDefinition Def => _open.Termbase.Definition;

    private readonly WrapPanel _sentence = new();
    private readonly ComboBox _scope = Combo(Strings.Batch_SlotScope);
    private readonly ComboBox _verb = Combo(Strings.Batch_SlotVerb);
    private readonly ComboBox _which = Combo(Strings.Batch_SlotWhich);
    private readonly ComboBox _target = Combo(Strings.Batch_SlotTarget);
    private readonly ComboBox _place = Combo(Strings.Batch_SlotPlace);
    private readonly ComboBox _language = Combo(Strings.Batch_SlotLanguage);
    private readonly ComboBox _match = Combo(Strings.Batch_SlotMatch);
    private readonly TextBox _text = Box(Strings.Batch_SlotText);
    private readonly ComboBox _textPick = Combo(Strings.Batch_SlotText);
    private readonly TextBox _value = Box(Strings.Batch_SlotValue);
    private readonly ComboBox _valuePick = Combo(Strings.Batch_SlotValue);
    private readonly CheckBox _matchCase = new() { Content = Strings.Batch_MatchCase, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
    private readonly ProgressBar _progress = new() { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Hidden };
    private readonly ListBox _samples = new() { BorderThickness = new Thickness(0) };
    private readonly Expander _skipsBox = new() { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private readonly ListBox _skips = new() { BorderThickness = new Thickness(0), MaxHeight = 160 };
    private readonly Button _run;
    private readonly Button _close;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(350) };

    private CancellationTokenSource? _previewCancel;
    private CancellationTokenSource? _runCancel;
    private (BatchScope Scope, BatchChange Change, BatchPreview Preview)? _previewed;
    private bool _quiet;
    private int _hitCount;

    public BatchWindow(OpenTermbase open, BatchStart start, string user, Action<BatchResult, BatchChange> done)
    {
        _open = open;
        _start = start;
        _user = user;
        _done = done;
        Title = string.Format(Strings.Batch_Title, LanguageManager.Data(open.Summary.Name));
        Width = 860;
        Height = 640;
        MinWidth = 560;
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

        _run = UiKit.Button("PrimaryButton", Strings.Batch_RunNothing, async (_, _) => await Run(), icon: "Check");
        _run.MinWidth = 150;
        _run.IsEnabled = false;
        _close = UiKit.Button("SecondaryButton", Strings.Batch_Close, (_, _) => CloseOrCancel());
        _close.IsCancel = true;
        _close.MinWidth = 90;
        _close.Margin = new Thickness(8, 0, 0, 0);

        Fill();

        var head = new StackPanel();
        var heading = UiKit.Text(Strings.Batch_Heading, "H3");
        heading.Margin = new Thickness(0, 0, 0, 4);
        head.Children.Add(heading);
        head.Children.Add(new TextBlock { Text = Strings.Batch_Caption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var sentenceBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 12), Child = _sentence };
        sentenceBox.SetResourceReference(Border.BackgroundProperty, "BrandSoft");
        AutomationProperties.SetName(_sentence, Strings.Batch_Heading);
        head.Children.Add(sentenceBox);
        head.Children.Add(_matchCase);
        head.Children.Add(_hint);

        var previewHead = new StackPanel { Margin = new Thickness(0, 16, 0, 6) };
        previewHead.Children.Add(UiKit.Text(Strings.Batch_PreviewTitle.ToUpper(CultureInfo.CurrentCulture), "SectionLabel"));
        AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
        previewHead.Children.Add(_summary);
        previewHead.Children.Add(_progress);
        AutomationProperties.SetName(_progress, Strings.Batch_PreviewTitle);
        AutomationProperties.SetName(_samples, Strings.Batch_PreviewTitle);
        VirtualizingPanel.SetIsVirtualizing(_samples, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(_samples, ScrollBarVisibility.Disabled);
        _samples.SetResourceReference(BackgroundProperty, "Surface");
        _skips.SetResourceReference(BackgroundProperty, "Surface");
        AutomationProperties.SetName(_skips, Strings.Batch_SkipsTitle);
        _skipsBox.Content = _skips;

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(_close, Dock.Right);
        DockPanel.SetDock(_run, Dock.Right);
        footer.Children.Add(_close);
        footer.Children.Add(_run);

        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(previewHead, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(_skipsBox, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(previewHead);
        root.Children.Add(footer);
        root.Children.Add(_skipsBox);
        root.Children.Add(_samples);
        var frame = new Border { Padding = new Thickness(20, 16, 20, 16), Child = root };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Content = frame;
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.Batch);

        _timer.Tick += (_, _) => { _timer.Stop(); _ = Preview(); };
        foreach (var combo in new[] { _scope, _verb, _which, _target, _place, _language, _match, _textPick, _valuePick })
            combo.SelectionChanged += (_, _) => Changed(redraw: combo != _textPick && combo != _valuePick);
        foreach (var box in new[] { _text, _value }) box.TextChanged += (_, _) => Changed(redraw: false);
        _matchCase.Checked += (_, _) => Changed(redraw: false);
        _matchCase.Unchecked += (_, _) => Changed(redraw: false);
        Closing += (_, e) =>
        {
            if (_runCancel is not null) e.Cancel = true;
            _previewCancel?.Cancel();
        };
        Draw();
        Changed(redraw: false);
        Loaded += (_, _) => FirstEmpty()?.Focus();
    }

    // ---- the choices ----

    private static ComboBox Combo(string name)
    {
        var c = new ComboBox { Margin = new Thickness(0, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center, MinWidth = 60 };
        AutomationProperties.SetName(c, name);
        return c;
    }

    private static TextBox Box(string name)
    {
        var b = new TextBox { MinWidth = 150, MaxWidth = 320, Margin = new Thickness(0, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(b, name);
        return b;
    }

    private static ComboBoxItem Item(string text, object? tag) => new() { Content = text, Tag = tag };

    private static void Choose(ComboBox box, Func<object?, bool> wanted)
    {
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => wanted(i.Tag)) ?? (box.Items.Count > 0 ? box.Items[0] : null);
    }

    private static T? Chosen<T>(ComboBox box) => box.SelectedItem is ComboBoxItem { Tag: T t } ? t : default;

    private void Fill()
    {
        _quiet = true;
        if (_start.Search is { } search)
        {
            _hitCount = _open.Termbase.Search(search with { MaxHits = int.MaxValue }).Select(h => h.EntryId).Distinct().Count();
            _scope.Items.Add(Item(string.Format(CultureInfo.CurrentCulture, Strings.Batch_ScopeHits, _hitCount), "hits"));
        }
        if (_start.Selected.Count > 0)
            _scope.Items.Add(Item(string.Format(CultureInfo.CurrentCulture, Strings.Batch_ScopeSelected, _start.Selected.Count), "selected"));
        if (_start.Filter is { } filter)
            _scope.Items.Add(Item(string.Format(CultureInfo.CurrentCulture, Strings.Batch_ScopeFilter, filter.Entries.Count, LanguageManager.Data(filter.Name)), "filter"));
        _scope.Items.Add(Item(string.Format(CultureInfo.CurrentCulture, Strings.Batch_ScopeAll, _open.Termbase.EntryCount), "all"));
        Choose(_scope, t => (string?)t == _start.Scope);

        foreach (var (verb, label) in new[]
        {
            (BatchVerb.Change, Strings.Batch_VerbChange), (BatchVerb.Set, Strings.Batch_VerbSet), (BatchVerb.Add, Strings.Batch_VerbAdd),
            (BatchVerb.Remove, Strings.Batch_VerbRemove), (BatchVerb.Delete, Strings.Batch_VerbDelete),
        })
            _verb.Items.Add(Item(label, verb));
        Choose(_verb, t => (BatchVerb?)t == _start.Verb);

        _which.Items.Add(Item(Strings.Batch_WhichAll, "all"));
        _which.Items.Add(Item(Strings.Batch_WhichWhere, "where"));
        Choose(_which, t => (string?)t == (_start.Verb == BatchVerb.Delete && _start.Match.Mode == MatchMode.Any ? "all" : "where"));

        foreach (var (mode, label) in new[]
        {
            (MatchMode.Any, Strings.Batch_MatchAny), (MatchMode.Contains, Strings.Batch_MatchContains), (MatchMode.Exactly, Strings.Batch_MatchExactly),
            (MatchMode.StartsWith, Strings.Batch_MatchStartsWith), (MatchMode.Wildcard, Strings.Batch_MatchWildcard), (MatchMode.Pattern, Strings.Batch_MatchPattern),
        })
            _match.Items.Add(Item(label, mode));
        Choose(_match, t => (MatchMode?)t == _start.Match.Mode);
        _text.Text = _start.Match.Text;
        _matchCase.IsChecked = _start.Match.MatchCase;
        FillTargets();
        Choose(_target, t => _start.FieldChosen ? (string?)t == _start.Field : t is null);
        FillPlacesAndLanguages();
        Choose(_language, t => string.Equals((string?)t, _start.Language, StringComparison.OrdinalIgnoreCase));
        _quiet = false;
    }

    /// <summary>Terms (except for Set and Add, which are for fields), then every field.</summary>
    private void FillTargets()
    {
        var was = _target.SelectedItem is ComboBoxItem i ? i.Tag : null;
        var hadOne = _target.SelectedItem is not null;
        _target.Items.Clear();
        if (Verb is not (BatchVerb.Set or BatchVerb.Add)) _target.Items.Add(Item(Strings.Batch_TargetTerms, null));
        foreach (var f in Def.Fields.Where(f => f.Name.Length > 0 && (Verb is not (BatchVerb.Set or BatchVerb.Add) || Places(f.Name).Count > 0)))
            _target.Items.Add(Item(f.Name, f.Name));
        if (hadOne) Choose(_target, t => Equals(t, was));
    }

    /// <summary>Where the definition places a field: the entry, each language, each term.</summary>
    private List<DefinitionUsage.Place> Places(string field)
    {
        var places = new List<DefinitionUsage.Place>();
        bool At(StructureNode? level) => level?.Children.Any(c => c.Level == StructureLevel.Field && c.Name == field) == true;
        if (At(Def.Structure)) places.Add(DefinitionUsage.Place.Entry);
        if (At(Def.IndexLevel)) places.Add(DefinitionUsage.Place.Language);
        if (At(Def.TermLevel)) places.Add(DefinitionUsage.Place.Term);
        return places;
    }

    private void FillPlacesAndLanguages()
    {
        var place = Chosen<DefinitionUsage.Place?>(_place);
        _place.Items.Clear();
        if (Field is { } field && Places(field) is { Count: > 1 } places)
        {
            _place.Items.Add(Item(Strings.Batch_PlaceAll, null));
            foreach (var p in places)
                _place.Items.Add(Item(p switch
                {
                    DefinitionUsage.Place.Entry => Strings.Batch_PlaceEntry,
                    DefinitionUsage.Place.Language => Strings.Batch_PlaceLanguage,
                    _ => Strings.Batch_PlaceTerm,
                }, p));
            Choose(_place, t => Equals(t, place));
        }
        var language = Chosen<string>(_language);
        _language.Items.Clear();
        _language.Items.Add(Item(Strings.Batch_AnyLanguage, null));
        foreach (var l in _open.Termbase.Indexes)
            _language.Items.Add(Item(string.Format(Strings.Batch_InLanguage, LanguageManager.Data(l.Name)), l.Name));
        Choose(_language, t => string.Equals((string?)t, language, StringComparison.OrdinalIgnoreCase));
        FillPicks();
    }

    /// <summary>For a picklist field, its values to choose from (to match exactly, and as the new value).</summary>
    private void FillPicks()
    {
        var picks = PickValues;
        foreach (var (box, current) in new[] { (_textPick, _text.Text), (_valuePick, _value.Text) })
        {
            box.Items.Clear();
            foreach (var v in picks) box.Items.Add(Item(v, v));
            Choose(box, t => (string?)t == current);
        }
    }

    private IReadOnlyList<string> PickValues =>
        Field is { } f && Def.Field(f) is { Type: FieldType.Picklist } d ? d.Picklist : [];

    private BatchVerb Verb => Chosen<BatchVerb?>(_verb) ?? BatchVerb.Change;
    private string? Field => Chosen<string>(_target);
    private MatchMode Mode => Chosen<MatchMode?>(_match) ?? MatchMode.Any;
    private bool DeleteAll => Verb == BatchVerb.Delete && Chosen<string>(_which) == "all";

    /// <summary>Whether the language choice matters: for terms, and for a field on languages or terms.</summary>
    private bool NeedsLanguage()
    {
        if (DeleteAll) return false;
        if (Field is not { } f) return true;
        var place = Chosen<DefinitionUsage.Place?>(_place);
        var places = Places(f);
        return place is DefinitionUsage.Place.Language or DefinitionUsage.Place.Term
            || place is null && places.Any(p => p != DefinitionUsage.Place.Entry);
    }

    private bool UsesMatch => Verb is BatchVerb.Change or BatchVerb.Remove || Verb == BatchVerb.Delete && !DeleteAll;
    private bool UsesValue => Verb is BatchVerb.Change or BatchVerb.Set or BatchVerb.Add;
    private bool PickText => Mode == MatchMode.Exactly && PickValues.Count > 0;
    private bool PickValue => PickValues.Count > 0 && (Verb is BatchVerb.Set or BatchVerb.Add || Verb == BatchVerb.Change && Mode != MatchMode.Pattern && Mode != MatchMode.Contains && Mode != MatchMode.StartsWith);

    private string MatchText => PickText ? Chosen<string>(_textPick) ?? "" : _text.Text;
    private string NewValue => UsesValue ? (PickValue ? Chosen<string>(_valuePick) ?? "" : _value.Text) : "";

    // ---- the sentence ----

    /// <summary>Lays the sentence out from the verb's phrase: its words, and the choices where its placeholders are.</summary>
    private void Draw()
    {
        _sentence.Children.Clear();
        var phrase = Verb switch
        {
            BatchVerb.Set => Strings.Batch_SentenceSet,
            BatchVerb.Add => Strings.Batch_SentenceAdd,
            BatchVerb.Remove => Strings.Batch_SentenceRemove,
            BatchVerb.Delete when DeleteAll => Strings.Batch_SentenceDeleteAll,
            BatchVerb.Delete => Strings.Batch_SentenceDelete,
            _ => Strings.Batch_SentenceChange,
        };
        var slots = new Dictionary<string, Control?>
        {
            ["scope"] = _scope,
            ["verb"] = _verb,
            ["which"] = Verb == BatchVerb.Delete ? _which : null,
            ["target"] = _target,
            ["place"] = _place.Items.Count > 0 && !DeleteAll ? _place : null,
            ["language"] = NeedsLanguage() ? _language : null,
            ["match"] = _match,
            ["text"] = Mode == MatchMode.Any ? null : PickText ? _textPick : _text,
            ["value"] = PickValue ? _valuePick : _value,
        };
        var at = 0;
        foreach (Match m in Regex.Matches(phrase, @"\{(\w+)\}"))
        {
            Words(phrase[at..m.Index]);
            if (slots.TryGetValue(m.Groups[1].Value, out var control) && control is not null) _sentence.Children.Add(control);
            at = m.Index + m.Length;
        }
        Words(phrase[at..]);
        _matchCase.Visibility = UsesMatch && Mode is not (MatchMode.Any) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Words(string text)
    {
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            // Punctuation on its own (the phrases space it from the choices) sits against what comes before.
            var punctuation = word.All(char.IsPunctuation);
            _sentence.Children.Add(new TextBlock { Text = word, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(punctuation ? -4 : 0, 2, 6, 2), FontSize = 14 });
        }
    }

    private Control? FirstEmpty() =>
        _sentence.Children.OfType<TextBox>().FirstOrDefault(b => b.Text.Length == 0) as Control ?? _verb;

    private void Changed(bool redraw)
    {
        if (_quiet) return;
        if (redraw)
        {
            _quiet = true;
            FillTargets();
            FillPlacesAndLanguages();
            _quiet = false;
            // The choice being made keeps the focus when the sentence is laid out again.
            var focused = Keyboard.FocusedElement as Control;
            Draw();
            if (focused is not null && _sentence.Children.Contains(focused)) focused.Focus();
        }
        _previewed = null;
        _run.IsEnabled = false;
        _run.Content = UiKit.IconText("Check", Strings.Batch_RunNothing, 14);
        ShowHint();
        _timer.Stop();
        _timer.Start();
    }

    private void ShowHint()
    {
        if (UsesMatch && Mode == MatchMode.Pattern && new BatchMatch(MatchMode.Pattern, MatchText).PatternError() is int at && MatchText.Length > 0)
        {
            _hint.Text = string.Format(CultureInfo.CurrentCulture, Strings.Batch_PatternInvalid, at);
            _hint.Visibility = Visibility.Visible;
            _hint.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            return;
        }
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _hint.Text = UsesMatch && Mode == MatchMode.Pattern && Verb == BatchVerb.Change ? Strings.Batch_PatternHint
            : UsesMatch && Mode == MatchMode.Wildcard ? Strings.Batch_WildcardHint
            : "";
        _hint.Visibility = _hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The change and scope the sentence says, or null while it is incomplete.</summary>
    private (BatchScope, BatchChange)? Current()
    {
        var match = UsesMatch ? new BatchMatch(Mode, MatchText, _matchCase.IsChecked == true) : BatchMatch.Any;
        if (!match.IsComplete) return null;
        if (Verb is BatchVerb.Set or BatchVerb.Add && (Field is null || NewValue.Length == 0)) return null;
        var change = new BatchChange(Verb, DeleteAll ? null : Field, match, NewValue)
        {
            Language = NeedsLanguage() ? Chosen<string>(_language) : null,
            Place = _place.Items.Count > 0 && !DeleteAll ? Chosen<DefinitionUsage.Place?>(_place) : null,
        };
        var scope = Chosen<string>(_scope) switch
        {
            "hits" when _start.Search is { } q => BatchScope.Hits(q),
            "selected" => BatchScope.Of(_start.Selected),
            "filter" when _start.Filter is { } f => BatchScope.Of(f.Entries),
            _ => BatchScope.All,
        };
        return (scope, change);
    }

    // ---- preview ----

    private async Task Preview()
    {
        _previewCancel?.Cancel();
        _samples.Items.Clear();
        _skips.Items.Clear();
        _skipsBox.Visibility = Visibility.Collapsed;
        if (Current() is not { } now)
        {
            _summary.Text = Strings.Batch_PreviewIncomplete;
            return;
        }
        var (scope, change) = now;
        var cancel = _previewCancel = new CancellationTokenSource();
        _summary.Text = Strings.Batch_PreviewLooking;
        _progress.Value = 0;
        _progress.Visibility = Visibility.Visible;
        var progress = new Progress<double>(p => _progress.Value = p);
        BatchPreview preview;
        try
        {
            preview = await Task.Run(() => _open.Termbase.PreviewBatch(scope, change, progress, cancel.Token), cancel.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Log.Error("Batch preview failed.", ex);
            _summary.Text = Strings.Batch_PreviewFailed;
            _progress.Visibility = Visibility.Hidden;
            return;
        }
        if (cancel.IsCancellationRequested) return;
        _progress.Visibility = Visibility.Hidden;
        _previewed = (scope, change, preview);
        Show(preview, change);
    }

    private void Show(BatchPreview preview, BatchChange change)
    {
        var count = preview.Changes.ToString("N0", CultureInfo.CurrentCulture);
        var stay = (preview.Unchanged).ToString("N0", CultureInfo.CurrentCulture);
        var text = preview.Changes == 0 ? Strings.Batch_PreviewNone
            : string.Format(CultureInfo.CurrentCulture, change.Verb == BatchVerb.Delete ? Strings.Batch_PreviewDelete : Strings.Batch_PreviewChange, count, stay);
        if (preview.Skipped > 0) text += " " + string.Format(CultureInfo.CurrentCulture, Strings.Batch_PreviewSkipped, preview.Skipped.ToString("N0", CultureInfo.CurrentCulture));
        if (preview.Changes > preview.Samples.Count) text += " " + string.Format(CultureInfo.CurrentCulture, Strings.Batch_PreviewFirst, preview.Samples.Count);
        _summary.Text = text;

        foreach (var s in preview.Samples) _samples.Items.Add(SampleRow(s));
        foreach (var s in preview.Skips) _skips.Items.Add(SkipRow(s));
        _skipsBox.Header = string.Format(CultureInfo.CurrentCulture, Strings.Batch_SkipsTitleCount, preview.Skipped.ToString("N0", CultureInfo.CurrentCulture));
        AutomationProperties.SetName(_skipsBox, _skipsBox.Header as string);
        _skipsBox.Visibility = preview.Skipped > 0 ? Visibility.Visible : Visibility.Collapsed;

        _run.IsEnabled = preview.Changes > 0;
        var run = change.Verb switch
        {
            BatchVerb.Delete => Strings.Batch_RunDelete,
            BatchVerb.Set => Strings.Batch_RunSet,
            BatchVerb.Add => Strings.Batch_RunAdd,
            BatchVerb.Remove => Strings.Batch_RunRemove,
            _ => Strings.Batch_RunChange,
        };
        _run.Content = UiKit.IconText(change.Verb == BatchVerb.Delete ? "Trash" : "Check",
            preview.Changes == 0 ? Strings.Batch_RunNothing : string.Format(CultureInfo.CurrentCulture, run, count), 14);
        AutomationProperties.SetName(_run, preview.Changes == 0 ? Strings.Batch_RunNothing : string.Format(CultureInfo.CurrentCulture, run, count));
    }

    private static TextBlock Muted(string text)
    {
        var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    /// <summary>An entry in the preview: its number and first term, then each change, before struck through and after.</summary>
    private ListBoxItem SampleRow(BatchSample s)
    {
        var panel = new StackPanel { Margin = new Thickness(2, 4, 2, 6) };
        var head = new TextBlock { TextWrapping = TextWrapping.Wrap };
        head.Inlines.Add(new Run(string.Format(CultureInfo.CurrentCulture, Strings.Batch_SampleEntry, s.EntryId)) { FontWeight = FontWeights.SemiBold });
        head.Inlines.Add(new Run("   " + LanguageManager.Data(s.FirstTerm)));
        panel.Children.Add(head);
        var spoken = new List<string> { string.Format(CultureInfo.CurrentCulture, Strings.Batch_SampleEntry, s.EntryId), s.FirstTerm };
        if (s.Delete)
        {
            var line = Muted(Strings.Batch_SampleDeleted);
            line.Margin = new Thickness(16, 2, 0, 0);
            panel.Children.Add(line);
            spoken.Add(Strings.Batch_SampleDeleted);
        }
        foreach (var e in s.Edits)
        {
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 2, 0, 0) };
            var where = Where(e);
            if (where.Length > 0)
            {
                var w = new Run(where + "   ");
                w.SetResourceReference(TextElement.ForegroundProperty, "Muted");
                line.Inlines.Add(w);
            }
            // A field is named; a term needs no label, its language says where it is.
            if (e.Field is not null) line.Inlines.Add(new Run(e.Field + ": ") { FontWeight = FontWeights.SemiBold });
            if (e.Before is not null)
            {
                var before = new Run(e.Before) { TextDecorations = TextDecorations.Strikethrough };
                before.SetResourceReference(TextElement.ForegroundProperty, "Muted");
                line.Inlines.Add(before);
            }
            if (e.Before is not null && e.After is not null) line.Inlines.Add(new Run(LanguageManager.Direction == FlowDirection.RightToLeft ? "  ←  " : "  →  "));
            if (e.After is not null) line.Inlines.Add(new Run(e.After));
            panel.Children.Add(line);
            spoken.Add(e.Before is null ? string.Format(CultureInfo.CurrentCulture, Strings.Batch_SpokenAdded, e.Field ?? Strings.Batch_Term, e.After)
                : e.After is null ? string.Format(CultureInfo.CurrentCulture, Strings.Batch_SpokenRemoved, e.Field ?? Strings.Batch_Term, e.Before)
                : string.Format(CultureInfo.CurrentCulture, Strings.Batch_SpokenChanged, e.Field ?? Strings.Batch_Term, e.Before, e.After));
        }
        var item = new ListBoxItem { Content = panel, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(item, string.Join(", ", spoken));
        return item;
    }

    /// <summary>Where a change is: the language and the term, for changes on languages and terms.</summary>
    private static string Where(BatchEdit e) =>
        string.Join(" · ", new[] { e.Language, e.Field is not null ? e.Term : null }.Where(x => !string.IsNullOrEmpty(x)).Select(x => LanguageManager.Data(x!)));

    private static ListBoxItem SkipRow(BatchSkip s)
    {
        var why = s.TimedOut ? Strings.Batch_SkipTimedOut : s.Problem is { } p ? EntryEditor.Message(p) : "";
        var text = string.Format(CultureInfo.CurrentCulture, Strings.Batch_SkipRow, s.EntryId, LanguageManager.Data(s.FirstTerm), why);
        var item = new ListBoxItem { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 3, 2, 3) } };
        AutomationProperties.SetName(item, text);
        return item;
    }

    // ---- running ----

    private async Task Run()
    {
        if (_previewed is not { } done || Current() is not { } now || now.Item2 != done.Change) return;
        var (scope, change, preview) = done;
        var count = preview.Changes.ToString("N0", CultureInfo.CurrentCulture);
        if (change.Verb == BatchVerb.Delete
            && MessageDialog.Show(this, string.Format(CultureInfo.CurrentCulture, Strings.Batch_DeleteQuestion, count), Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        _previewCancel?.Cancel();
        _runCancel = new CancellationTokenSource();
        _sentence.IsEnabled = _matchCase.IsEnabled = _run.IsEnabled = false;
        _close.Content = Strings.Batch_Cancel;
        _summary.Text = string.Format(CultureInfo.CurrentCulture, Strings.Batch_Running, count);
        _progress.Value = 0;
        _progress.Visibility = Visibility.Visible;
        var progress = new Progress<double>(p => _progress.Value = p);
        try
        {
            var token = _runCancel.Token;
            var result = await Task.Run(() => _open.Termbase.RunBatch(scope, change, _user, progress, token), token);
            Log.Info($"Batch {change.Verb} in {System.IO.Path.GetFileName(_open.Path)}: {result.Changed} changed, {result.Deleted} deleted, {result.Skipped} left out.");
            _runCancel = null;
            _done(result, change);
            Close();
            return;
        }
        catch (OperationCanceledException)
        {
            _summary.Text = Strings.Batch_Cancelled;
        }
        catch (TermbaseException ex)
        {
            Log.Warn($"Batch change failed: {ex.Message}");
            _summary.Text = string.Format(Strings.Batch_Failed, LibraryText.Describe(ex));
        }
        catch (Exception ex)
        {
            Log.Error("Batch change failed.", ex);
            _summary.Text = string.Format(Strings.Batch_Failed, ex.Message);
        }
        _runCancel = null;
        _progress.Visibility = Visibility.Hidden;
        _sentence.IsEnabled = _matchCase.IsEnabled = true;
        _close.Content = Strings.Batch_Close;
        Changed(redraw: false);
    }

    private void CloseOrCancel()
    {
        if (_runCancel is { } running) running.Cancel();
        else Close();
    }

    /// <summary>For check pictures: the new value in the sentence.</summary>
    internal void SetExampleValue(string value) => _value.Text = value;

    /// <summary>For check pictures and the accessibility report: the preview as it stands.</summary>
    internal Task PreviewNow() => Preview();
}
