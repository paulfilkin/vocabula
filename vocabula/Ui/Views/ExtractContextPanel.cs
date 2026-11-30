using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Vocabula.Ai.Extraction;
using Vocabula.Resources;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Extract workspace's Context panel (#16): the chosen candidate's forms in the text, its translations with their
/// scores and Use, the termbase's entry where it is known, the draft definition, and the segments it occurs in, the
/// term marked in the source and the translation in the target.
/// </summary>
public sealed class ExtractContextPanel : ContentControl
{
    /// <summary>The most segments drawn; the rest are counted.</summary>
    private const int MaxSegments = 60;

    private readonly ExtractWorkspace _workspace;
    private readonly StackPanel _page = new() { Margin = new Thickness(14, 10, 14, 14) };

    public ExtractContextPanel(ExtractWorkspace workspace)
    {
        _workspace = workspace;
        Focusable = false;
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _page, Focusable = false };
        Show(null);
    }

    private static TextBlock Heading(string text, double above = 14) =>
        new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, above, 0, 4), TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Ink");

    private static TextBlock Line(string text, string brush = "Ink") =>
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) }.Themed(TextBlock.ForegroundProperty, brush);

    public void Show(CandidateRow? row)
    {
        _page.Children.Clear();
        if (row is null)
        {
            _page.Children.Add(Line(Strings.Ex_ContextEmpty, "Muted"));
            return;
        }
        var session = _workspace.Session;
        var source = LanguageManager.DirectionOf(session.SourceLanguage ?? "");
        var target = LanguageManager.DirectionOf(session.TargetLanguage ?? "");
        var title = new TextBlock { Text = row.Term, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }.InDirection(source).Themed(TextBlock.ForegroundProperty, "Ink");
        _page.Children.Add(title);
        if (row.Candidate.BaseForm is not null) _page.Children.Add(Line(Strings.Ex_BaseForm, "Muted"));
        if (row.Merged.Count > 0)
            _page.Children.Add(Line(string.Format(CultureInfo.CurrentCulture, Strings.Ex_Synonyms, LanguageManager.Data(string.Join(", ", row.Merged.Select(m => m.Term)))), "Muted"));

        _page.Children.Add(Heading(Strings.Ex_Forms));
        foreach (var (form, count) in row.Candidate.Forms.Take(12))
            _page.Children.Add(Line(string.Format(CultureInfo.CurrentCulture, Strings.Ex_FormLine, LanguageManager.Data(form), count)));

        if (row.Pairing is { } pairing)
        {
            _page.Children.Add(Heading(Strings.Ex_Translations));
            if (pairing.Suggestions.Count == 0) _page.Children.Add(Line(Strings.Ex_NoTranslations, "Muted"));
            foreach (var s in pairing.Suggestions)
            {
                var line = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var use = UiKit.Button("GhostButton", Strings.Ex_UseTranslation, (_, _) =>
                {
                    row.EditedTarget = s.Entry == pairing.Preferred?.Entry ? null : s.Entry;
                    _workspace.Refresh();
                });
                use.Padding = new Thickness(6, 1, 6, 1);
                System.Windows.Automation.AutomationProperties.SetName(use, string.Format(Strings.Ex_UseTranslationName, s.Entry));
                DockPanel.SetDock(use, Dock.Right);
                line.Children.Add(use);
                var method = s.Methods.HasFlag(CandidateMethods.Memory) ? Strings.Ex_FoundMemory : s.Methods switch
                {
                    CandidateMethods.Model => Strings.Ex_FoundModel,
                    CandidateMethods.Statistics => Strings.Ex_FoundStatistics,
                    _ => Strings.Ex_FoundBoth,
                };
                var text = s.LogDice is { } logDice
                    ? string.Format(CultureInfo.CurrentCulture, Strings.Ex_TranslationLine, LanguageManager.Data(s.Entry), logDice, s.Segments.Count, method)
                    : string.Format(CultureInfo.CurrentCulture, Strings.Ex_TranslationLineModel, LanguageManager.Data(s.Entry), s.Segments.Count, method);
                var block = Line(text, s == pairing.Preferred ? "Ink" : "Muted");
                if (s == pairing.Preferred) block.FontWeight = FontWeights.SemiBold;
                line.Children.Add(block);
                _page.Children.Add(line);
            }
            if (pairing.Unmatched.Count > 0)
                _page.Children.Add(Line(string.Format(CultureInfo.CurrentCulture, Strings.Ex_Unmatched, pairing.Unmatched.Count), "Muted"));
        }

        if (row.Candidate.Known is { } known)
        {
            _page.Children.Add(Heading(Strings.Ex_Known));
            _page.Children.Add(Line(known.Text).InDirection(source));
            if (row.Pairing?.KnownTargets is { Count: > 0 } targets)
                _page.Children.Add(Line(string.Format(CultureInfo.CurrentCulture, Strings.Ex_KnownTargets, LanguageManager.Data(string.Join(", ", targets.Select(t => t.Text)))),
                    row.Pairing.DifferentFromTermbase ? "Danger" : "Muted"));
        }

        if (row.Candidate.Definition is { } definition)
        {
            _page.Children.Add(Heading(Strings.Ex_Definition));
            _page.Children.Add(Line(definition.Text).InDirection(source));
            _page.Children.Add(Line(definition.From == DefinitionSource.Source && definition.Segment is { } at
                ? string.Format(CultureInfo.CurrentCulture, Strings.Ex_DefinitionFromSource, Place(session.Segments[at]))
                : Strings.Ex_DefinitionFromModel, "Muted"));
        }

        var segments = row.Candidate.Occurrences.GroupBy(o => o.Segment).ToList();
        _page.Children.Add(Heading(string.Format(CultureInfo.CurrentCulture, Strings.Ex_Segments, segments.Count)));
        var chosen = row.Pairing?.Suggestions.ToDictionary(s => s, s => s.Segments.ToHashSet());
        foreach (var group in segments.Take(MaxSegments))
        {
            var segment = session.Segments[group.Key];
            var card = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 6, 0, 6) }.Themed(Border.BorderBrushProperty, "Border");
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = Place(segment), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis }.Themed(TextBlock.ForegroundProperty, "Muted").LeftToRight());
            stack.Children.Add(Marked(segment.Source, group.Select(o => (o.Start, o.Length))).InDirection(source));
            if (segment.Target is { } targetText)
            {
                // The translation taken in this segment, marked where its forms occur.
                var taken = chosen?.FirstOrDefault(c => c.Value.Contains(group.Key)).Key;
                var spans = taken is null ? [] : taken.Forms.SelectMany(f => Occurrences(targetText, f.Form)).ToList();
                var block = Marked(targetText, spans).InDirection(target);
                block.Margin = new Thickness(0, 3, 0, 0);
                stack.Children.Add(block);
            }
            card.Child = stack;
            _page.Children.Add(card);
        }
        if (segments.Count > MaxSegments)
            _page.Children.Add(Line(string.Format(CultureInfo.CurrentCulture, Strings.Ex_MoreSegments, segments.Count - MaxSegments), "Muted"));

        // Translation memory matches the term was paired on (#64), its translation marked.
        var matches = row.Pairing?.PairedSegments.Where(s => s < session.Segments.Count && MemoryLookup.IsMatch(session.Segments[s])).ToList() ?? [];
        if (matches.Count == 0) return;
        _page.Children.Add(Heading(string.Format(CultureInfo.CurrentCulture, Strings.Ex_MemoryMatches, matches.Count)));
        foreach (var index in matches.Take(MaxSegments))
        {
            var segment = session.Segments[index];
            var card = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 6, 0, 6) }.Themed(Border.BorderBrushProperty, "Border");
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = Place(segment), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis }.Themed(TextBlock.ForegroundProperty, "Muted").LeftToRight());
            stack.Children.Add(Marked(segment.Source, []).InDirection(source));
            var taken = chosen?.FirstOrDefault(c => c.Value.Contains(index)).Key;
            var spans = taken is null ? [] : taken.Forms.SelectMany(f => Occurrences(segment.Target ?? "", f.Form)).ToList();
            var block = Marked(segment.Target ?? "", spans).InDirection(target);
            block.Margin = new Thickness(0, 3, 0, 0);
            stack.Children.Add(block);
            card.Child = stack;
            _page.Children.Add(card);
        }
    }

    /// <summary>Where a segment is: its document and place in it.</summary>
    private static string Place(SourceSegment segment) => MemoryLookup.IsMatch(segment)
        ? (segment.Location.Length > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.Ex_MemoryPlace, segment.Location) : Strings.Ex_MemoryPlaceNoScore)
        : string.Format(CultureInfo.CurrentCulture, Strings.Ex_SegmentPlace, segment.Document, segment.Location);

    private static IEnumerable<(int Start, int Length)> Occurrences(string text, string form)
    {
        for (var at = text.IndexOf(form, StringComparison.Ordinal); at >= 0 && form.Length > 0; at = text.IndexOf(form, at + form.Length, StringComparison.Ordinal))
            yield return (at, form.Length);
    }

    /// <summary>A text with the spans given in bold on the soft brand colour.</summary>
    private static TextBlock Marked(string text, IEnumerable<(int Start, int Length)> spans)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Ink");
        var at = 0;
        foreach (var (start, length) in spans.Where(s => s.Length > 0).OrderBy(s => s.Start))
        {
            if (start < at) continue;
            if (start > at) block.Inlines.Add(new Run(text[at..start]));
            var run = new Run(text.Substring(start, length)) { FontWeight = FontWeights.SemiBold };
            run.SetResourceReference(TextElement.BackgroundProperty, "Highlight");
            run.SetResourceReference(TextElement.ForegroundProperty, "OnHighlight");
            block.Inlines.Add(run);
            at = start + length;
        }
        if (at < text.Length) block.Inlines.Add(new Run(text[at..]));
        return block;
    }
}
