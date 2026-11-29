using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Vocabula.Cloud;
using Vocabula.Resources;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Cloud workspace's Termbase details panel (TDD 13.2): the chosen cloud termbase's name, folder, entries,
/// description, languages and fields; Download as .ttb, Export and Import file; and below them the work under way, its
/// progress and Stop, or how the last task ended.
/// </summary>
public sealed class CloudDetailsPanel : ContentControl
{
    private readonly CloudWorkspace _workspace;
    private readonly StackPanel _body = new() { Margin = new Thickness(16, 12, 16, 16) };
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _work = new() { Margin = new Thickness(0, 14, 0, 0) };
    private readonly TextBlock _workText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _bar = new() { Height = 6, Margin = new Thickness(0, 8, 0, 0), Minimum = 0, Maximum = 1 };
    private readonly Button _stop;
    private readonly List<Button> _actions = [];

    public CloudDetailsPanel(CloudWorkspace workspace)
    {
        _workspace = workspace;
        Focusable = false;
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _body };
        System.Windows.Automation.AutomationProperties.SetName(_bar, Strings.Cl_Progress);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(_workText, System.Windows.Automation.AutomationLiveSetting.Polite);
        _stop = UiKit.Button("SecondaryButton", Strings.Cl_Stop, (_, _) => _workspace.Stop(), icon: "Stop");
        _stop.HorizontalAlignment = HorizontalAlignment.Left;
        _stop.Margin = new Thickness(0, 10, 0, 0);
        _work.Children.Add(_workText);
        _work.Children.Add(_bar);
        _work.Children.Add(_stop);
        _work.Visibility = Visibility.Collapsed;
        workspace.BusyChanged += ShowBusy;
        LanguageFlag.Changed += Show;
        Show();
    }

    /// <summary>The chosen termbase again (chosen, counted, or after an import).</summary>
    public void Show()
    {
        _body.Children.Clear();
        _actions.Clear();
        if (_workspace.Current is not { } t)
        {
            // The work area stays, so a task's end can be read with nothing chosen.
            if (_work.Visibility == Visibility.Visible)
            {
                _body.Children.Add(_work);
                Content = _scroll;
            }
            else
            {
                Content = UiKit.EmptyState("Cloud", Strings.Cl_DetailsEmptyTitle, Strings.Cl_DetailsEmptyText);
            }
            return;
        }

        var head = new StackPanel();
        head.Children.Add(UiKit.Text(t.Name, "H2").OwnDirection());
        head.Children.Add(UiKit.Text(string.Format(Strings.Cl_InFolder, LanguageManager.Data(CloudTermbasesPanel.FolderName(t))), "Caption"));
        var counts = t.Entries is { } n
            ? string.Format(CultureInfo.CurrentCulture, Strings.Cl_Stats, n, t.Languages.Count, t.Fields.Count)
            : string.Format(CultureInfo.CurrentCulture, Strings.Cl_StatsCounting, t.Languages.Count, t.Fields.Count);
        var stats = UiKit.Text(counts, "Caption");
        stats.Margin = new Thickness(0, 6, 0, 0);
        head.Children.Add(stats);
        if (t.Copyright.Length > 0) head.Children.Add(UiKit.Text(string.Format(Strings.Cl_Copyright, LanguageManager.Data(t.Copyright)), "Caption"));
        if (t.Description.Length > 0)
            head.Children.Add(new TextBlock { Text = t.Description, Style = UiKit.Res<Style>("Body"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) }.OwnDirection());
        _body.Children.Add(head);

        _body.Children.Add(Section(Strings.Tb_Languages, t.Languages.Select(l =>
            Chip(LanguageManager.Data($"{(l.EnglishName.Length > 0 ? l.EnglishName : l.Code)}"), LanguageManager.Data(l.Code), LanguageFlag.For(CloudMapping.TtbLanguage(l).Locale)))));
        if (t.Fields.Count > 0)
            _body.Children.Add(Section(Strings.Tb_Fields, t.Fields.Select(f => Chip(LanguageManager.Data(f.Name), FieldText(f)))));

        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        foreach (var (style, text, icon, action) in new (string, string, string, Func<Task>)[]
                 {
                     ("PrimaryButton", Strings.Cl_Open, "Edit", () => _workspace.OpenAsync(t)),
                     ("SecondaryButton", Strings.Cl_Download, "Update", () => _workspace.DownloadAsync(t)),
                     ("SecondaryButton", Strings.Cl_Export, "Copy", () => _workspace.ExportAsync(t)),
                     ("SecondaryButton", Strings.Cl_Import, "Upload", () => _workspace.ImportAsync(t)),
                 })
        {
            var button = UiKit.Button(style, text, async (_, _) => await action(), icon: icon);
            button.Margin = new Thickness(0, 0, 8, 8);
            buttons.Children.Add(button);
            _actions.Add(button);
        }
        _body.Children.Add(buttons);
        _body.Children.Add(_work);
        Content = new NamedGroup(t.Name) { Content = _scroll };
        ShowBusy();
    }

    /// <summary>A field's level and type, as in the definition window's words.</summary>
    public static string FieldText(CloudField f)
    {
        var level = f.Level switch { "entry" => Strings.Cl_LevelEntry, "language" => Strings.Cl_LevelLanguage, _ => Strings.Cl_LevelTerm };
        var type = f.DataType switch
        {
            "picklist" => string.Format(CultureInfo.CurrentCulture, Strings.FieldType_PicklistCount, f.Picklist.Count),
            "double" => Strings.FieldType_Number,
            "date" => Strings.FieldType_Date,
            "boolean" => Strings.FieldType_Boolean,
            _ => Strings.FieldType_Text,
        };
        return $"{level} · {type}";
    }

    private void ShowBusy()
    {
        var busy = _workspace.IsBusy;
        foreach (var b in _actions) b.IsEnabled = !busy && !_workspace.Sample;
        _stop.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        _bar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            _work.Visibility = Visibility.Visible;
            _bar.IsIndeterminate = true;
            _workText.ClearValue(TextBlock.ForegroundProperty);
        }
    }

    /// <summary>The work under way: what it is doing, and how far (a fraction), or turning when that isn't known.</summary>
    public void ShowProgress(string text, double? done)
    {
        _work.Visibility = Visibility.Visible;
        _workText.Text = text;
        _bar.IsIndeterminate = done is null;
        if (done is { } d) _bar.Value = d;
        if (_workspace.Current is null) Show();
    }

    /// <summary>How the last task ended: done, stopped, or the problem in the warning colour.</summary>
    public void ShowResult(string text, bool problem)
    {
        _work.Visibility = Visibility.Visible;
        _workText.Text = text;
        if (problem) _workText.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        else _workText.ClearValue(TextBlock.ForegroundProperty);
        if (_workspace.Current is null) Show();
    }

    private static FrameworkElement Section(string label, IEnumerable<FrameworkElement> chips)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        panel.Children.Add(UiKit.Text(label.ToUpper(CultureInfo.CurrentCulture), "SectionLabel"));
        var wrap = new WrapPanel();
        foreach (var c in chips) wrap.Children.Add(c);
        panel.Children.Add(wrap);
        return panel;
    }

    /// <summary>A chip: the main text, a muted detail after it, and a flag before it for a language.</summary>
    public static FrameworkElement Chip(string main, string detail, FrameworkElement? flag = null)
    {
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        text.Inlines.Add(new System.Windows.Documents.Run(main) { FontWeight = FontWeights.SemiBold });
        var detailRun = new System.Windows.Documents.Run("  " + detail);
        detailRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Muted");
        text.Inlines.Add(detailRun);
        FrameworkElement content = text;
        if (flag is not null)
        {
            flag.Margin = new Thickness(0, 0, 6, 0);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(flag);
            row.Children.Add(text);
            content = row;
        }
        var chip = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6), Child = content };
        chip.SetResourceReference(Border.BackgroundProperty, "BrandSoft");
        return chip;
    }
}
