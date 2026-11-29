using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Vocabula.Resources;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// Asks where a cross-reference on some selected text should lead: a term of this termbase (by language, checked to
/// exist) or a web address.
/// </summary>
public sealed class LinkDialog : Window
{
    private readonly TtbTermbase _termbase;
    private readonly string _text;
    private readonly RadioButton _toTerm = new() { Content = Strings.Ln_ToTerm, IsChecked = true, GroupName = "kind" };
    private readonly RadioButton _toWeb = new() { Content = Strings.Ln_ToWeb, GroupName = "kind" };
    private readonly ComboBox _index = new() { MinWidth = 160 };
    private readonly TextBox _term = new();
    private readonly TextBox _url = new() { Text = "https://", FlowDirection = FlowDirection.LeftToRight };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };

    public FieldLink? Result { get; private set; }

    private LinkDialog(TtbTermbase termbase, string text)
    {
        _termbase = termbase;
        _text = text;
        Title = Strings.Ln_Title;
        Width = 480;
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

        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        panel.Children.Add(new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, Strings.Ln_Prompt, LanguageManager.Data(text)), Style = UiKit.Res<Style>("Body"), Margin = new Thickness(0, 0, 0, 14) });

        panel.Children.Add(_toTerm);
        var termRow = new DockPanel { Margin = new Thickness(26, 6, 0, 12) };
        foreach (var i in termbase.Indexes) _index.Items.Add(new ComboBoxItem { Content = i.Name, Tag = i });
        _index.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(_index, Strings.Ln_Language);
        DockPanel.SetDock(_index, Dock.Left);
        _index.Margin = new Thickness(0, 0, 8, 0);
        termRow.Children.Add(_index);
        _term.Text = text;
        System.Windows.Automation.AutomationProperties.SetName(_term, Strings.Ln_Term);
        termRow.Children.Add(_term);
        panel.Children.Add(termRow);

        panel.Children.Add(_toWeb);
        _url.Margin = new Thickness(26, 6, 0, 0);
        System.Windows.Automation.AutomationProperties.SetName(_url, Strings.Ln_Address);
        panel.Children.Add(_url);
        _url.GotKeyboardFocus += (_, _) => _toWeb.IsChecked = true;
        _term.GotKeyboardFocus += (_, _) => _toTerm.IsChecked = true;

        _error.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        panel.Children.Add(_error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var ok = UiKit.Button("PrimaryButton", Strings.Ln_Add, (_, _) => Accept());
        ok.IsDefault = true;
        ok.MinWidth = 90;
        var cancel = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => DialogResult = false);
        cancel.IsCancel = true;
        cancel.MinWidth = 90;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;
        // Zoom (TDD 4.3): this window follows the zoom the person has chosen.
        Zoom.Prepare(this);
        // F1: help on cross-references (TDD 11).
        HelpWindow.Prepare(this, () => HelpTopics.Links);
        Loaded += (_, _) => { _term.Focus(); _term.SelectAll(); };
    }

    private void Accept()
    {
        if (_toWeb.IsChecked == true)
        {
            if (!Uri.TryCreate(_url.Text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "mailto"))
            {
                Show(Strings.Ln_BadAddress);
                return;
            }
            Result = new FieldLink(_text, "Ulink", uri.AbsoluteUri);
        }
        else
        {
            if ((_index.SelectedItem as ComboBoxItem)?.Tag is not TermIndex index) return;
            var term = _term.Text.Trim();
            var hit = term.Length == 0 ? null : _termbase.Search(new SearchQuery(term, index.Id) { Mode = SearchMode.Exact, MaxHits = 1 }).FirstOrDefault();
            if (hit is null)
            {
                Show(string.Format(CultureInfo.CurrentCulture, Strings.Ln_NoSuchTerm, LanguageManager.Data(term), LanguageManager.Data(index.Name)));
                return;
            }
            Result = new FieldLink(_text, "Tlink", $"{index.Name}:{hit.Term}");
        }
        DialogResult = true;
    }

    private void Show(string message)
    {
        _error.Text = message;
        _error.Visibility = Visibility.Visible;
    }

    /// <summary>Shows the dialog; the link, or null if cancelled.</summary>
    public static FieldLink? Ask(Window owner, TtbTermbase termbase, string text)
    {
        var dialog = new LinkDialog(termbase, text) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }
}
