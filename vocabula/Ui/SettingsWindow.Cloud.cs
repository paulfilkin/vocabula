using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Vocabula.Cloud;
using Vocabula.Core;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// Settings › Trados Cloud (TDD 13, #17): the accounts, each a Trados Cloud application's client ID and secret and the
/// account it belongs to, which one is the default, and Test the connection.  Everything is a working copy kept by OK;
/// a token that Test the connection gets is kept with it, as the service allows few sign-ins a day.
/// </summary>
public sealed partial class SettingsWindow
{
    private CloudSettings _cloud = new();
    private bool _cloudCopied;

    /// <summary>The accounts this window edits, copied once from the settings (the MCP page, built first, uses them too: #66).</summary>
    private CloudSettings CloudCopy()
    {
        if (!_cloudCopied)
        {
            _cloud = _settings.TradosCloud.Clone();
            _cloudCopied = true;
        }
        return _cloud;
    }
    private readonly ListBox _cloudAccounts = new() { MinHeight = 60, MaxHeight = 180, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _cloudEditor = new();
    private readonly TextBox _cloudName = new() { Width = 320, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = 100 };
    private readonly ComboBox _cloudRegion = new() { Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _cloudTenant = new() { Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _cloudClientId = new() { Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly PasswordBox _cloudSecret = new() { Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _cloudSecretMask = new();
    private readonly TextBlock _cloudSecretState = new() { FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _cloudTestResult = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private Button? _cloudRemove, _cloudMakeDefault, _cloudTest;

    /// <summary>The fields are being filled from an account, not typed.</summary>
    private bool _cloudFilling;

    private CloudAccount? SelectedCloudAccount => (_cloudAccounts.SelectedItem as ListBoxItem)?.Tag as CloudAccount;

    private FrameworkElement CloudPage()
    {
        CloudCopy();
        AutomationProperties.SetName(_cloudAccounts, Strings.Opt_CloudAccounts);
        _cloudAccounts.SelectionChanged += (_, _) => ShowCloudAccount();
        foreach (var (box, name) in new[] { (_cloudName, Strings.Opt_CloudName), (_cloudTenant, Strings.Opt_CloudTenant), (_cloudClientId, Strings.Opt_CloudClientId) })
            AutomationProperties.SetName(box, name);
        AutomationProperties.SetName(_cloudRegion, Strings.Opt_CloudRegion);
        AutomationProperties.SetName(_cloudSecret, Strings.Opt_CloudSecret);
        // Account and client IDs are codes: left to right in every interface language.
        _cloudTenant.FlowDirection = FlowDirection.LeftToRight;
        _cloudClientId.FlowDirection = FlowDirection.LeftToRight;
        _cloudName.TextChanged += (_, _) => CloudEdited(a => a.Name = _cloudName.Text.Trim());
        _cloudTenant.TextChanged += (_, _) => CloudEdited(a =>
        {
            if (a.TenantId.Trim() == _cloudTenant.Text.Trim()) return;
            a.TenantId = _cloudTenant.Text.Trim();
            a.ForgetToken();
        });
        _cloudClientId.TextChanged += (_, _) => CloudEdited(a =>
        {
            if (a.ClientId.Trim() == _cloudClientId.Text.Trim()) return;
            a.ClientId = _cloudClientId.Text.Trim();
            a.ForgetToken();
        });
        _cloudSecret.PasswordChanged += (_, _) => CloudEdited(a => { if (_cloudSecret.Password.Length > 0) a.SetSecret(_cloudSecret.Password); });
        _cloudRegion.SelectionChanged += (_, _) => CloudEdited(a =>
        {
            if (_cloudRegion.SelectedItem is not ComboBoxItem { Tag: CloudRegion region } || region.ApiHost == a.ApiHost) return;
            a.Region = region.Code;
            a.ApiHost = region.ApiHost;
            a.UiHost = region.UiHost;
            a.ForgetToken();
        });
        FillRegions(TradosCloudClient.KnownRegions);

        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        page.Children.Add(Note(Strings.Opt_CloudIntro, above: 0));

        page.Children.Add(Label(Strings.Opt_CloudAccounts, 14));
        page.Children.Add(_cloudAccounts);
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var add = UiKit.Button("SecondaryButton", Strings.Opt_CloudAdd, (_, _) => AddCloudAccount(), icon: "Plus");
        add.Margin = new Thickness(0, 0, 8, 6);
        add.IsEnabled = !_settings.ReadOnly;
        buttons.Children.Add(add);
        _cloudMakeDefault = UiKit.Button("GhostButton", Strings.Opt_CloudMakeDefault, (_, _) => MakeCloudDefault());
        _cloudMakeDefault.Margin = new Thickness(0, 0, 8, 6);
        buttons.Children.Add(_cloudMakeDefault);
        _cloudRemove = UiKit.Button("GhostButton", Strings.Opt_CloudRemove, (_, _) => RemoveCloudAccount());
        _cloudRemove.Margin = new Thickness(0, 0, 8, 6);
        buttons.Children.Add(_cloudRemove);
        page.Children.Add(buttons);

        _cloudEditor.Children.Add(Label(Strings.Opt_CloudName, 12));
        _cloudEditor.Children.Add(_cloudName);
        _cloudEditor.Children.Add(Note(Strings.Opt_CloudNameHint, above: 4));
        _cloudEditor.Children.Add(Label(Strings.Opt_CloudRegion, 12));
        _cloudEditor.Children.Add(_cloudRegion);
        _cloudEditor.Children.Add(Note(Strings.Opt_CloudRegionHint, above: 4));
        _cloudEditor.Children.Add(Label(Strings.Opt_CloudTenant, 12));
        _cloudEditor.Children.Add(_cloudTenant);
        _cloudEditor.Children.Add(Note(Strings.Opt_CloudTenantHint, above: 4));
        _cloudEditor.Children.Add(Label(Strings.Opt_CloudClientId, 12));
        _cloudEditor.Children.Add(_cloudClientId);
        _cloudEditor.Children.Add(Label(Strings.Opt_CloudSecret, 12));
        var secretLine = new StackPanel { Orientation = Orientation.Horizontal };
        secretLine.Children.Add(UiKit.SecretBox(_cloudSecret, _cloudSecretMask));
        var removeSecret = UiKit.Button("GhostButton", Strings.Opt_CloudRemoveSecret, (_, _) => CloudEdited(a => { _cloudSecret.Clear(); a.SetSecret(null); }));
        removeSecret.Margin = new Thickness(8, 0, 0, 0);
        secretLine.Children.Add(removeSecret);
        _cloudEditor.Children.Add(secretLine);
        _cloudEditor.Children.Add(_cloudSecretState.Themed(TextBlock.ForegroundProperty, "Muted"));
        _cloudEditor.Children.Add(Note(Strings.Opt_CloudSecretHint, above: 4));
        _cloudTest = UiKit.Button("SecondaryButton", Strings.Opt_CloudTest, async (_, _) => await TestCloud());
        _cloudTest.HorizontalAlignment = HorizontalAlignment.Left;
        _cloudTest.Margin = new Thickness(0, 12, 0, 0);
        _cloudEditor.Children.Add(_cloudTest);
        _cloudEditor.Children.Add(_cloudTestResult.Themed(TextBlock.ForegroundProperty, "Muted"));
        page.Children.Add(_cloudEditor);

        FillCloudAccounts(_cloud.Default ?? _cloud.Accounts.FirstOrDefault());
        if (!_settings.ReadOnly) _ = LoadRegions();
        return page;
    }

    /// <summary>The region service's list, once; the regions known when this was written until it answers.</summary>
    private async Task LoadRegions()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        FillRegions(await TradosCloudClient.GetRegionsAsync(cancel.Token));
    }

    private void FillRegions(IReadOnlyList<CloudRegion> regions)
    {
        _cloudFilling = true;
        _cloudRegion.Items.Clear();
        foreach (var region in regions)
            _cloudRegion.Items.Add(new ComboBoxItem { Content = region.DisplayName, Tag = region });
        _cloudFilling = false;
        ShowCloudAccount();
    }

    /// <summary>The account list again, with the given account chosen.</summary>
    private void FillCloudAccounts(CloudAccount? select)
    {
        _cloudAccounts.Items.Clear();
        foreach (var account in _cloud.Accounts)
        {
            var item = new ListBoxItem { Tag = account, Padding = new Thickness(8, 5, 8, 5) };
            item.Content = CloudAccountRow(account);
            AutomationProperties.SetName(item, CloudText.NameOf(account));
            _cloudAccounts.Items.Add(item);
            if (account == select) _cloudAccounts.SelectedItem = item;
        }
        ShowCloudAccount();
    }

    /// <summary>A row: the account's name, then its region, Default, or what it still needs.</summary>
    private FrameworkElement CloudAccountRow(CloudAccount account)
    {
        var row = new StackPanel();
        row.Children.Add(new TextBlock { Text = CloudText.NameOf(account), TextTrimming = TextTrimming.CharacterEllipsis });
        var notes = new List<string> { RegionName(account) };
        if (account.Id == (_cloud.Default?.Id ?? "")) notes.Add(Strings.Opt_CloudDefault);
        if (!account.IsConfigured) notes.Add(Strings.Opt_CloudIncomplete);
        row.Children.Add(new TextBlock { Text = string.Join("  ·  ", notes), FontSize = 12, TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Muted"));
        return row;
    }

    private string RegionName(CloudAccount account) =>
        _cloudRegion.Items.Cast<ComboBoxItem>().Select(i => (CloudRegion)i.Tag).FirstOrDefault(r => r.ApiHost == account.ApiHost)?.DisplayName
        ?? LanguageManager.Data(account.ApiHost);

    /// <summary>The chosen account in the fields; none chosen hides them.</summary>
    private void ShowCloudAccount()
    {
        var account = SelectedCloudAccount;
        _cloudEditor.Visibility = account is null ? Visibility.Collapsed : Visibility.Visible;
        if (_cloudRemove is not null) _cloudRemove.IsEnabled = account is not null && !_settings.ReadOnly;
        if (_cloudMakeDefault is not null) _cloudMakeDefault.IsEnabled = account is { IsConfigured: true } && account.Id != _cloud.Default?.Id;
        if (account is null) return;
        _cloudFilling = true;
        _cloudName.Text = account.Name;
        _cloudTenant.Text = account.TenantId;
        _cloudClientId.Text = account.ClientId;
        _cloudSecret.Clear();
        var region = _cloudRegion.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((CloudRegion)i.Tag).ApiHost == account.ApiHost);
        if (region is null)
        {
            // A host the list doesn't have (the service's list changed): kept, and shown as it is.
            region = new ComboBoxItem { Content = LanguageManager.Data(account.ApiHost), Tag = new CloudRegion(account.Region, account.Region, "", account.ApiHost, account.UiHost) };
            _cloudRegion.Items.Add(region);
        }
        _cloudRegion.SelectedItem = region;
        _cloudFilling = false;
        _cloudTestResult.Text = "";
        ShowCloudSecretState(account);
        if (_cloudTest is not null) _cloudTest.IsEnabled = !_settings.ReadOnly;
    }

    private void ShowCloudSecretState(CloudAccount account)
    {
        _cloudSecretState.Text = account.ClientSecret.Length > 0 ? Strings.Opt_CloudSecretSaved : Strings.Opt_CloudSecretNone;
        // The saved secret, masked, in the empty box (#51).
        _cloudSecretMask.Text = SecretStore.Mask(account.GetSecret());
        AutomationProperties.SetHelpText(_cloudSecret, _cloudSecretMask.Text);
    }

    /// <summary>A field typed into: the change goes into the chosen account, and its row follows.</summary>
    private void CloudEdited(Action<CloudAccount> change)
    {
        if (_cloudFilling || SelectedCloudAccount is not { } account) return;
        change(account);
        ShowCloudSecretState(account);
        if (_cloudAccounts.SelectedItem is ListBoxItem item)
        {
            item.Content = CloudAccountRow(account);
            AutomationProperties.SetName(item, CloudText.NameOf(account));
        }
        if (_cloudMakeDefault is not null) _cloudMakeDefault.IsEnabled = account.IsConfigured && account.Id != _cloud.Default?.Id;
    }

    private void AddCloudAccount()
    {
        var region = TradosCloudClient.KnownRegions[0];
        var account = new CloudAccount { Region = region.Code, ApiHost = region.ApiHost, UiHost = region.UiHost };
        _cloud.Accounts.Add(account);
        FillCloudAccounts(account);
        _cloudName.Focus();
    }

    private void RemoveCloudAccount()
    {
        if (SelectedCloudAccount is not { } account) return;
        if (MessageDialog.Show(this, string.Format(Strings.Opt_CloudRemoveAsk, LanguageManager.Data(CloudText.NameOf(account))), Strings.Opt_Cloud,
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;
        _cloud.Accounts.Remove(account);
        if (_cloud.DefaultAccountId == account.Id) _cloud.DefaultAccountId = "";
        FillCloudAccounts(_cloud.Default ?? _cloud.Accounts.FirstOrDefault());
    }

    private void MakeCloudDefault()
    {
        if (SelectedCloudAccount is not { IsConfigured: true } account) return;
        _cloud.DefaultAccountId = account.Id;
        FillCloudAccounts(account);
    }

    /// <summary>
    /// Signs in with what the page holds and says who the service user is and what it can see.  A token it gets is kept
    /// in the working copy, saved with OK.  An account without a name takes the one Trados Cloud gives it.
    /// </summary>
    private async Task TestCloud()
    {
        if (SelectedCloudAccount is not { } account || _cloudTest is null) return;
        _cloudTest.IsEnabled = false;
        _cloudTestResult.Text = Strings.Opt_CloudTesting;
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var found = await new TradosCloudClient(account, save: null).TestAsync(cancel.Token);
            _cloudTestResult.Text = string.Format(CultureInfo.CurrentCulture, Strings.Opt_CloudTestOk, LanguageManager.Data(account.ApiHost),
                LanguageManager.Data(found.UserName), found.Termbases, found.Projects);
            if (account.Name.Trim().Length == 0 && found.AccountName.Length > 0)
            {
                account.Name = found.AccountName;
                _cloudFilling = true;
                _cloudName.Text = found.AccountName;
                _cloudFilling = false;
                CloudEdited(_ => { });
            }
        }
        catch (CloudException ex)
        {
            _cloudTestResult.Text = CloudText.Describe(ex.Failure);
        }
        catch (OperationCanceledException)
        {
            _cloudTestResult.Text = Strings.Opt_CloudTimedOut;
        }
        finally
        {
            _cloudTest.IsEnabled = !_settings.ReadOnly;
        }
    }

    /// <summary>OK: the accounts into the settings, which the caller saves.</summary>
    private void ApplyCloud()
    {
        if (_cloud.Accounts.All(a => a.Id != _cloud.DefaultAccountId)) _cloud.DefaultAccountId = _cloud.Default?.Id ?? "";
        _settings.TradosCloud = _cloud;
    }
}
