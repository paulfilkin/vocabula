using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Vocabula.Cloud;
using Vocabula.Resources;

namespace Vocabula.Ui.Views;

/// <summary>
/// Import file into a cloud termbase (TDD 13.2): what the import would leave out without a word (for MultiTerm XML: the
/// languages and fields the termbase doesn't have, with how many entries hold each; a TBX file isn't checked), and what
/// happens to an entry already there: replaced, left as it is, or merged.
/// </summary>
public sealed class CloudImportWindow : Window
{
    private readonly RadioButton _overwrite = new() { Content = Strings.Cl_DupOverwrite, GroupName = "dup", IsChecked = true };
    private readonly RadioButton _ignore = new() { Content = Strings.Cl_DupIgnore, GroupName = "dup" };
    private readonly RadioButton _merge = new() { Content = Strings.Cl_DupMerge, GroupName = "dup" };

    public CloudImportWindow(CloudTermbase termbase, string file, ImportCheck? check)
    {
        Title = Strings.Cl_ImportTitle;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        var page = new StackPanel { Margin = new Thickness(20) };
        page.Children.Add(Text(string.Format(Strings.Cl_ImportInto, LanguageManager.Data(Path.GetFileName(file)), LanguageManager.Data(termbase.Name))));
        if (check is null)
        {
            page.Children.Add(Note(Strings.Cl_ImportTbxUnchecked));
        }
        else if (check.Clean)
        {
            page.Children.Add(Note(string.Format(CultureInfo.CurrentCulture, Strings.Cl_ImportClean, check.Entries)));
        }
        else
        {
            var lines = check.Languages.Select(l => string.Format(CultureInfo.CurrentCulture, Strings.Cl_ImportLosesLanguage, LanguageManager.Data(l.Key), l.Value))
                .Concat(check.Fields.Select(f => string.Format(CultureInfo.CurrentCulture, Strings.Cl_ImportLosesField, LanguageManager.Data(f.Key.Name), LevelName(f.Key.Level), f.Value)));
            page.Children.Add(Warning(string.Format(CultureInfo.CurrentCulture, Strings.Cl_ImportLoses, check.Entries), lines));
        }

        page.Children.Add(new TextBlock { Text = Strings.Cl_DupHeading, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6) });
        foreach (var r in new[] { _overwrite, _ignore, _merge })
        {
            r.Margin = new Thickness(0, 3, 0, 3);
            page.Children.Add(r);
        }
        page.Children.Add(Note(Strings.Cl_DupHint));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var import = UiKit.Button("PrimaryButton", Strings.Cl_ImportButton, (_, _) => DialogResult = true);
        import.IsDefault = true;
        var cancel = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => DialogResult = false);
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(import);
        buttons.Children.Add(cancel);
        page.Children.Add(buttons);
        Content = page;
    }

    public CloudDuplicates Duplicates => _ignore.IsChecked == true ? CloudDuplicates.Ignore : _merge.IsChecked == true ? CloudDuplicates.Merge : CloudDuplicates.Overwrite;

    public static string LevelName(string level) => level switch { "entry" => Strings.Cl_LevelEntry, "language" => Strings.Cl_LevelLanguage, _ => Strings.Cl_LevelTerm };

    private static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static TextBlock Note(string text) =>
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) }.Themed(TextBlock.ForegroundProperty, "Muted");

    /// <summary>A box in the warning colours: a sentence, then a line each.</summary>
    public static FrameworkElement Warning(string heading, IEnumerable<string> lines)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = heading, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold }.Themed(TextBlock.ForegroundProperty, "Ink"));
        foreach (var line in lines)
            panel.Children.Add(new TextBlock { Text = "•  " + line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) }.Themed(TextBlock.ForegroundProperty, "Ink"));
        return new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 12, 0, 0), Child = panel }
            .Themed(Border.BackgroundProperty, "WarningSoft").Themed(Border.BorderBrushProperty, "Warning");
    }
}
