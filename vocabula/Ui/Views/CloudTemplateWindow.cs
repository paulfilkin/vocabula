using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Vocabula.Cloud;
using Vocabula.Resources;

namespace Vocabula.Ui.Views;

/// <summary>
/// Save a converted .xdt as a template (TDD 13.2): the languages and fields Trados Cloud made of it, and the template's
/// name, description and folder.  Save makes the template in the account.
/// </summary>
public sealed class CloudTemplateWindow : Window
{
    private readonly CloudWorkspace _workspace;
    private readonly CloudStructure _structure;
    private readonly TextBox _name = new() { MaxLength = 200 };
    private readonly TextBox _description = new() { MaxLength = 1000, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false };
    private readonly ComboBox _folder = new();
    private readonly TextBlock _state = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _save;

    public CloudTemplateWindow(CloudWorkspace workspace, string name, CloudStructure structure)
    {
        _workspace = workspace;
        _structure = structure;
        Title = Strings.Cl_TemplateTitle;
        Width = 580;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        var page = new StackPanel { Margin = new Thickness(20) };
        page.Children.Add(new TextBlock { Text = Strings.Cl_TemplateIntro, TextWrapping = TextWrapping.Wrap });
        var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var l in structure.Languages) chips.Children.Add(CloudDetailsPanel.Chip(LanguageManager.Data(l.Code), ""));
        foreach (var f in structure.Fields) chips.Children.Add(CloudDetailsPanel.Chip(LanguageManager.Data(f.Name), CloudDetailsPanel.FieldText(f)));
        page.Children.Add(chips);

        _name.Text = name;
        foreach (var (label, box) in new (string, Control)[] { (Strings.Cl_TemplateName, _name), (Strings.Cl_DescriptionLabel, _description), (Strings.Cl_Folder, _folder) })
        {
            page.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) });
            AutomationProperties.SetName(box, label);
            page.Children.Add(box);
        }
        page.Children.Add(_state.Themed(TextBlock.ForegroundProperty, "Muted"));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        _save = UiKit.Button("PrimaryButton", Strings.Cl_TemplateSave, async (_, _) => await SaveAsync());
        _save.IsDefault = true;
        var cancel = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => DialogResult = false);
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(_save);
        buttons.Children.Add(cancel);
        page.Children.Add(buttons);
        Content = page;
        Loaded += async (_, _) => await FillFolders(_folder, _state, _save, _workspace);
    }

    public CloudTemplate? Made { get; private set; }

    /// <summary>The account's folders into a list, the service user's own chosen; Save waits until they are there.</summary>
    public static async Task FillFolders(ComboBox box, TextBlock state, Button save, CloudWorkspace workspace)
    {
        save.IsEnabled = false;
        state.Text = Strings.Cl_LoadingFolders;
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var (folders, home) = await workspace.FoldersAsync(cancel.Token);
            box.Items.Clear();
            foreach (var f in folders)
                box.Items.Add(new ComboBoxItem { Content = f.IsRoot ? Strings.Cl_RootFolder : LanguageManager.Data(f.Path), Tag = f });
            box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((CloudFolder)i.Tag).Id == home) ?? box.Items.Cast<ComboBoxItem>().FirstOrDefault();
            state.Text = "";
            save.IsEnabled = box.Items.Count > 0;
        }
        catch (CloudException ex)
        {
            state.Text = CloudText.Describe(ex.Failure);
        }
        catch (OperationCanceledException)
        {
            state.Text = Strings.Opt_CloudTimedOut;
        }
    }

    private async Task SaveAsync()
    {
        if (_name.Text.Trim().Length == 0)
        {
            _state.Text = Strings.Cl_NameNeeded;
            _name.Focus();
            return;
        }
        if (_folder.SelectedItem is not ComboBoxItem { Tag: CloudFolder folder } || _workspace.Service is not { } service) return;
        _save.IsEnabled = false;
        _state.Text = Strings.Cl_Saving;
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            Made = await service.CreateTemplateAsync(_name.Text.Trim(), _description.Text.Trim(), folder.Id, _structure, cancel.Token);
            _workspace.SetStatus(string.Format(Strings.Cl_TemplateSaved, LanguageManager.Data(Made.Name)));
            DialogResult = true;
        }
        catch (CloudException ex)
        {
            _state.Text = CloudText.Describe(ex.Failure);
            _save.IsEnabled = true;
        }
        catch (OperationCanceledException)
        {
            _state.Text = Strings.Opt_CloudTimedOut;
            _save.IsEnabled = true;
        }
    }
}
