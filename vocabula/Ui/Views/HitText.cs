using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Vocabula.Terminology.Search;

namespace Vocabula.Ui.Views;

/// <summary>
/// Draws a row of the terms list as its term with the parts a search matched marked (#64): semi-bold on the
/// <c>BrandSoft</c> background, so the mark shows in every palette, high contrast included (where the weight carries
/// it).  Set on a TextBlock in the list's item template.
/// </summary>
public static class HitText
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.RegisterAttached(
        "Item", typeof(TermsPanel.ListItem), typeof(HitText), new PropertyMetadata(null, (d, _) => Draw((TextBlock)d)));

    public static TermsPanel.ListItem? GetItem(DependencyObject d) => (TermsPanel.ListItem?)d.GetValue(ItemProperty);

    public static void SetItem(DependencyObject d, TermsPanel.ListItem? value) => d.SetValue(ItemProperty, value);

    private static void Draw(TextBlock block)
    {
        block.Inlines.Clear();
        if (GetItem(block) is not { } item) return;
        var text = item.Text;
        var at = 0;
        foreach (var span in item.Highlights)
        {
            // Spans come in order and don't overlap; anything outside the term is passed over.
            if (span.Start < at || span.End > text.Length || span.Length == 0) continue;
            if (span.Start > at) block.Inlines.Add(new Run(text[at..span.Start]));
            var mark = new Run(text[span.Start..span.End]) { FontWeight = FontWeights.SemiBold };
            mark.SetResourceReference(TextElement.BackgroundProperty, "Highlight");
            mark.SetResourceReference(TextElement.ForegroundProperty, "OnHighlight");
            block.Inlines.Add(mark);
            at = span.End;
        }
        if (at < text.Length) block.Inlines.Add(new Run(text[at..]));
    }
}
