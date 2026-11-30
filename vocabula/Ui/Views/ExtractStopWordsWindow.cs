using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Vocabula.Ai.Extraction;
using Vocabula.Resources;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Ui.Views;

/// <summary>
/// Stop words (#47): the source language's list to review, each word marked built-in (or found in the sources, for a
/// language with no list of its own), yours, or taken out; words added, taken out and put back, and the built-in list
/// restored.  OK keeps the list in settings through <see cref="ExtractionSession.SetStopWords"/>.
/// </summary>
public sealed class ExtractStopWordsWindow : Window
{
    private enum Kind { BuiltIn, Yours, TakenOut }

    private readonly CultureInfo _culture;
    private readonly bool _hasList;
    private readonly IReadOnlySet<string> _baseline;
    private readonly HashSet<string> _added;
    private readonly HashSet<string> _removed;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Extended, Height = 300, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _find = new();
    private readonly TextBox _new = new();
    private readonly TextBlock _count = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly Button _remove;
    private readonly Button _putBack;

    /// <summary>The words as the person left them, after OK.</summary>
    public IReadOnlyCollection<string> Words => _baseline.Where(w => !_removed.Contains(w)).Concat(_added).ToList();

    public ExtractStopWordsWindow(ExtractionSession session, CultureInfo culture)
    {
        _culture = culture;
        _hasList = StopWords.HasList(culture);
        _baseline = session.StopWordBaseline(culture);
        var changes = session.StopWordChangesFor(culture);
        _added = changes.Added.Select(w => StopWords.Normalise(w, culture)).Where(w => w.Length > 0 && !_baseline.Contains(w)).ToHashSet(StringComparer.Ordinal);
        _removed = changes.Removed.Select(w => StopWords.Normalise(w, culture)).Where(_baseline.Contains).ToHashSet(StringComparer.Ordinal);

        var language = LanguageManager.Data(culture.DisplayName);
        Title = string.Format(CultureInfo.CurrentCulture, Strings.Esw_Title, language);
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = Title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(Note(Strings.Esw_Intro, 6));
        if (!_hasList) panel.Children.Add(Note(string.Format(CultureInfo.CurrentCulture, Strings.Esw_NoList, language), 6));

        // Find, then the list.
        _find.Margin = new Thickness(0, 14, 0, 6);
        _find.ToolTip = Strings.Esw_Find;
        AutomationProperties.SetName(_find, Strings.Esw_Find);
        _find.TextChanged += (_, _) => Fill();
        panel.Children.Add(_find);
        AutomationProperties.SetName(_list, Strings.Esw_Words);
        _list.SelectionChanged += (_, _) => ShowButtons();
        panel.Children.Add(_list);
        panel.Children.Add(_count.Themed(TextBlock.ForegroundProperty, "Muted"));

        // Take out and put back the words chosen; restore the built-in list.
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        _remove = UiKit.Button("SecondaryButton", Strings.Esw_Remove, (_, _) => Change(take: true), icon: "Close");
        _putBack = UiKit.Button("SecondaryButton", Strings.Esw_PutBack, (_, _) => Change(take: false), icon: "Check");
        var restore = UiKit.Button("GhostButton", Strings.Esw_Restore, (_, _) => Restore());
        foreach (var b in new[] { _remove, _putBack, restore })
        {
            b.Margin = new Thickness(0, 0, 8, 4);
            actions.Children.Add(b);
        }
        panel.Children.Add(actions);

        // Add words.
        panel.Children.Add(new TextBlock { Text = Strings.Esw_AddLabel, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) });
        var addRow = new DockPanel();
        var add = UiKit.Button("SecondaryButton", Strings.Esw_Add, (_, _) => Add(), icon: "Plus");
        add.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(add, Dock.Right);
        addRow.Children.Add(add);
        AutomationProperties.SetName(_new, Strings.Esw_AddLabel);
        _new.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            Add();
            e.Handled = true;
        };
        addRow.Children.Add(_new);
        panel.Children.Add(addRow);
        panel.Children.Add(Note(Strings.Esw_AddHint, 4));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var ok = UiKit.Button("PrimaryButton", Strings.Common_OK, (_, _) => DialogResult = true);
        ok.IsDefault = true;
        ok.MinWidth = 90;
        var cancel = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => DialogResult = false);
        cancel.IsCancel = true;
        cancel.MinWidth = 90;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        // Padding, not a margin, so a check picture of the content isn't shifted.
        Content = new Border { Padding = new Thickness(24, 20, 24, 20), Child = panel }.Themed(Border.BackgroundProperty, "Surface");
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.Extract + "#stop-words");
        Fill();
        Loaded += (_, _) => _new.Focus();
    }

    private static TextBlock Note(string text, double above) =>
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0) }.Themed(TextBlock.ForegroundProperty, "Muted");

    private Kind KindOf(string word) => _added.Contains(word) ? Kind.Yours : _removed.Contains(word) ? Kind.TakenOut : Kind.BuiltIn;

    private string Caption(Kind kind) => kind switch
    {
        Kind.Yours => Strings.Esw_KindYours,
        Kind.TakenOut => Strings.Esw_KindTakenOut,
        _ => _hasList ? Strings.Esw_KindBuiltIn : Strings.Esw_KindFound,
    };

    /// <summary>The list again, the words that match Find in the language's order, the chosen ones kept chosen.</summary>
    private void Fill()
    {
        var chosen = _list.SelectedItems.OfType<ListBoxItem>().Select(i => (string)i.Tag).ToHashSet(StringComparer.Ordinal);
        var find = StopWords.Normalise(_find.Text, _culture);
        _list.Items.Clear();
        var comparer = StringComparer.Create(_culture, false);
        foreach (var word in _baseline.Concat(_added).Distinct(StringComparer.Ordinal).Where(w => find.Length == 0 || w.Contains(find, StringComparison.Ordinal)).Order(comparer))
        {
            var kind = KindOf(word);
            var text = new TextBlock { Text = word, VerticalAlignment = VerticalAlignment.Center };
            if (kind == Kind.TakenOut)
            {
                text.TextDecorations = TextDecorations.Strikethrough;
                text.Themed(TextBlock.ForegroundProperty, "Muted");
            }
            var caption = new TextBlock { Text = Caption(kind), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) }.Themed(TextBlock.ForegroundProperty, "Muted");
            DockPanel.SetDock(caption, Dock.Right);
            var item = new ListBoxItem { Content = new DockPanel { Children = { caption, text } }, Tag = word };
            AutomationProperties.SetName(item, $"{word}, {Caption(kind)}");
            _list.Items.Add(item);
            if (chosen.Contains(word)) item.IsSelected = true;
        }
        var total = _baseline.Count - _removed.Count + _added.Count;
        _count.Text = string.Format(CultureInfo.CurrentCulture, Strings.Esw_Count, total, _added.Count, _removed.Count);
        ShowButtons();
    }

    private List<string> Chosen() => _list.SelectedItems.OfType<ListBoxItem>().Select(i => (string)i.Tag).ToList();

    private void ShowButtons()
    {
        var chosen = Chosen();
        _remove.IsEnabled = chosen.Any(w => KindOf(w) != Kind.TakenOut);
        _putBack.IsEnabled = chosen.Any(w => KindOf(w) == Kind.TakenOut);
    }

    /// <summary>Take out: a built-in word is marked taken out, one of yours goes.  Put back: a taken-out word is a stop word again.</summary>
    private void Change(bool take)
    {
        foreach (var word in Chosen())
        {
            if (take && _added.Remove(word)) continue;
            if (take) _removed.Add(word);
            else _removed.Remove(word);
        }
        Fill();
    }

    /// <summary>Adds the words typed, separated by spaces or commas; a taken-out built-in word is put back.</summary>
    private void Add()
    {
        foreach (var part in _new.Text.Split([' ', ',', ';', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var word = StopWords.Normalise(part, _culture);
            if (word.Length == 0) continue;
            if (_baseline.Contains(word)) _removed.Remove(word);
            else _added.Add(word);
        }
        _new.Clear();
        _find.Clear();
        Fill();
        _new.Focus();
    }

    private void Restore()
    {
        if (_added.Count == 0 && _removed.Count == 0) return;
        if (MessageDialog.Show(this, Strings.Esw_RestoreAsk, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _added.Clear();
        _removed.Clear();
        Fill();
    }
}
