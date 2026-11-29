using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Vocabula.Cloud;
using Vocabula.Resources;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Cloud workspace's Templates panel (TDD 13.2): Convert .xdt, the account's termbase templates (Trados Cloud's own,
/// then the account's), and the chosen template's languages and fields.
/// </summary>
public sealed class CloudTemplatesPanel : Grid
{
    private readonly CloudWorkspace _workspace;
    private readonly ListBox _list = new();
    private readonly StackPanel _chosen = new() { Margin = new Thickness(16, 4, 16, 16) };
    private readonly Button _convert;

    public CloudTemplatesPanel(CloudWorkspace workspace)
    {
        _workspace = workspace;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _convert = UiKit.Button("SecondaryButton", Strings.Cl_ConvertXdt, async (_, _) => await _workspace.ConvertXdtAsync(), icon: "Convert", tooltip: Strings.Cl_ConvertXdtTip);
        _convert.HorizontalAlignment = HorizontalAlignment.Left;
        _convert.Margin = new Thickness(16, 12, 16, 8);
        Children.Add(_convert);

        _list.Style = UiKit.Res<Style>("PlainList");
        _list.Padding = new Thickness(8, 0, 8, 8);
        AutomationProperties.SetName(_list, Strings.Cl_Templates);
        _list.SelectionChanged += (_, _) => ShowChosen();
        SetRow(_list, 1);
        Children.Add(_list);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _chosen, Focusable = false };
        SetRow(scroll, 2);
        Children.Add(scroll);
        workspace.BusyChanged += () => _convert.IsEnabled = !_workspace.IsBusy && !_workspace.Sample && _workspace.Account is not null;
        Show(null);
    }

    /// <summary>The templates again, with the one given chosen (or the first).</summary>
    public void Show(CloudTemplate? select)
    {
        _list.Items.Clear();
        foreach (var t in _workspace.AllTemplates)
        {
            var text = new StackPanel { Margin = new Thickness(4) };
            var title = UiKit.Text(t.Name).OwnDirection();
            title.FontWeight = FontWeights.SemiBold;
            text.Children.Add(title);
            var caption = string.Format(CultureInfo.CurrentCulture, Strings.Cl_TemplateCaption, t.IsSystem ? Strings.Cl_TemplateSystem : Strings.Cl_TemplateOwn, t.Fields.Count);
            text.Children.Add(UiKit.Text(caption, "Caption"));
            var item = new ListBoxItem { Content = text, Tag = t };
            AutomationProperties.SetName(item, $"{t.Name}, {caption}");
            _list.Items.Add(item);
        }
        _list.SelectedItem = _list.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Tag is CloudTemplate t && t.Id == select?.Id) ?? _list.Items.Cast<ListBoxItem>().FirstOrDefault();
        _convert.IsEnabled = !_workspace.IsBusy && !_workspace.Sample && _workspace.Account is not null;
        ShowChosen();
    }

    private void ShowChosen()
    {
        _chosen.Children.Clear();
        if ((_list.SelectedItem as ListBoxItem)?.Tag is not CloudTemplate t) return;
        if (t.Description.Length > 0)
            _chosen.Children.Add(new TextBlock { Text = t.Description, Style = UiKit.Res<Style>("Body"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) }.OwnDirection());
        if (t.Languages.Count > 0)
            _chosen.Children.Add(Section(Strings.Tb_Languages, t.Languages.Select(l => CloudDetailsPanel.Chip(LanguageManager.Data(l.EnglishName.Length > 0 ? l.EnglishName : l.Code), LanguageManager.Data(l.Code)))));
        _chosen.Children.Add(t.Fields.Count > 0
            ? Section(Strings.Tb_Fields, t.Fields.Select(f => CloudDetailsPanel.Chip(LanguageManager.Data(f.Name), CloudDetailsPanel.FieldText(f))))
            : UiKit.Text(Strings.Cl_TemplateNoFields, "Caption"));
    }

    private static FrameworkElement Section(string label, IEnumerable<FrameworkElement> chips)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(UiKit.Text(label.ToUpper(CultureInfo.CurrentCulture), "SectionLabel"));
        var wrap = new WrapPanel();
        foreach (var c in chips) wrap.Children.Add(c);
        panel.Children.Add(wrap);
        return panel;
    }
}
