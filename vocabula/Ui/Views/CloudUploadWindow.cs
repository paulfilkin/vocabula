using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Vocabula.Cloud;
using Vocabula.Resources;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui.Views;

/// <summary>
/// Upload a termbase to Trados Cloud (TDD 13.2): an open termbase or a .ttb file, its name, description and copyright,
/// and the folder, in the account the Cloud workspace shows.  Choosing the termbase prepares the upload at once and says
/// what won't fit (languages Windows doesn't know, sub-fields moved up to their field's level, multimedia fields and
/// links left out); Upload then makes the termbase and imports its entries, with progress and Stop.
/// </summary>
public sealed class CloudUploadWindow : Window
{
    private readonly CloudWorkspace _workspace;
    private readonly ComboBox _source = new();
    private readonly TextBox _name = new() { MaxLength = 200 };
    private readonly TextBox _description = new() { MaxLength = 1000, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _copyright = new() { MaxLength = 200 };
    private readonly ComboBox _folder = new();
    private readonly StackPanel _check = new();
    private readonly TextBlock _state = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly ProgressBar _bar = new() { Height = 6, Margin = new Thickness(0, 8, 0, 0), Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed };
    private readonly Button _upload, _close;
    private TtbTermbase? _browsed;
    private UploadPlan? _plan;
    private CancellationTokenSource? _cancel;

    public CloudUploadWindow(CloudWorkspace workspace, OpenTermbase? start)
    {
        _workspace = workspace;
        Title = Strings.Cl_UploadTitle;
        Width = 620;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        var page = new StackPanel { Margin = new Thickness(20) };
        page.Children.Add(new TextBlock { Text = string.Format(Strings.Cl_UploadIntro, LanguageManager.Data(CloudText.NameOf(workspace.Account!))), TextWrapping = TextWrapping.Wrap });

        page.Children.Add(Label(Strings.Cl_UploadSource));
        var sourceLine = new DockPanel();
        var browse = UiKit.Button("SecondaryButton", Strings.Cl_Browse, async (_, _) => await BrowseAsync(), icon: "Open");
        browse.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(browse, Dock.Right);
        sourceLine.Children.Add(browse);
        AutomationProperties.SetName(_source, Strings.Cl_UploadSource);
        sourceLine.Children.Add(_source);
        page.Children.Add(sourceLine);
        foreach (var t in workspace.OpenTermbases.Items)
            _source.Items.Add(new ComboBoxItem { Content = t.Summary.Name, Tag = t.Termbase, ToolTip = t.Path });
        _source.SelectedItem = _source.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag == start?.Termbase);
        _source.SelectionChanged += async (_, _) => await PrepareAsync();

        foreach (var (label, box) in new (string, Control)[] { (Strings.Cl_UploadName, _name), (Strings.Cl_DescriptionLabel, _description), (Strings.Cl_CopyrightLabel, _copyright), (Strings.Cl_Folder, _folder) })
        {
            page.Children.Add(Label(label));
            AutomationProperties.SetName(box, label);
            page.Children.Add(box);
        }
        page.Children.Add(_check);
        page.Children.Add(_state.Themed(TextBlock.ForegroundProperty, "Muted"));
        AutomationProperties.SetLiveSetting(_state, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_bar, Strings.Cl_Progress);
        page.Children.Add(_bar);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        _upload = UiKit.Button("PrimaryButton", Strings.Cl_UploadButton, async (_, _) => await UploadAsync(), icon: "Upload");
        _upload.IsDefault = true;
        _upload.IsEnabled = false;
        _close = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => { if (_cancel is not null) _cancel.Cancel(); else Close(); });
        _close.IsCancel = true;
        _close.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(_upload);
        buttons.Children.Add(_close);
        page.Children.Add(buttons);
        Content = page;

        Loaded += async (_, _) =>
        {
            await CloudTemplateWindow.FillFolders(_folder, _state, _upload, _workspace);
            await PrepareAsync();
        };
        // Closing while busy stops the work first; what was prepared and not sent is deleted.
        Closing += (_, e) =>
        {
            if (_cancel is null) return;
            _cancel.Cancel();
            e.Cancel = true;
        };
        Closed += (_, _) =>
        {
            if (_plan is not null) CloudTransfers.Discard(_plan);
            _browsed?.Dispose();
        };
    }

    /// <summary>The termbase uploaded, once it is.</summary>
    public CloudUploaded? Uploaded { get; private set; }

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };

    private TtbTermbase? Source => (_source.SelectedItem as ComboBoxItem)?.Tag as TtbTermbase;

    private async Task BrowseAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Strings.Cl_UploadSource, Filter = Strings.Cl_TtbFilter + "|*.ttb" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var opened = await Task.Run(() => TtbTermbase.Open(dialog.FileName, readOnly: true));
            _browsed?.Dispose();
            _browsed = opened;
            _source.Items.Add(new ComboBoxItem { Content = opened.Name, Tag = opened, ToolTip = dialog.FileName });
            _source.SelectedIndex = _source.Items.Count - 1;
        }
        catch (TermbaseException ex)
        {
            _state.Text = LibraryText.Describe(ex);
        }
    }

    /// <summary>
    /// The chosen termbase written out for the cloud, and what won't fit said before anything is sent.  The name,
    /// description and copyright follow the termbase unless typed.
    /// </summary>
    private async Task PrepareAsync()
    {
        if (_cancel is not null || Source is not { } source) return;
        if (_plan is not null) CloudTransfers.Discard(_plan);
        _plan = null;
        _upload.IsEnabled = false;
        _check.Children.Clear();
        _name.Text = source.Name;
        _description.Text = source.Definition.Description;
        _copyright.Text = source.Definition.Copyright;
        var plan = await Work(progress => CloudTransfers.PrepareUploadAsync(source, progress, _cancel!.Token));
        if (plan is null) return;
        _plan = plan;
        ShowCheck(plan);
        _state.Text = string.Format(CultureInfo.CurrentCulture, Strings.Cl_UploadReady, plan.Counts.Entries, plan.Upload.Languages.Count, plan.Upload.Fields.Count);
        _upload.IsEnabled = _folder.Items.Count > 0 && plan.Upload.Languages.Count > 0;
        if (plan.Upload.Languages.Count == 0) _state.Text = Strings.Cl_UploadNoLanguages;
    }

    /// <summary>What won't go as it is, each with how much of the termbase it touches.</summary>
    private void ShowCheck(UploadPlan plan)
    {
        var u = plan.Upload;
        var c = plan.Counts;
        var lines = new List<string>();
        if (u.UnknownLanguages.Count > 0)
            lines.Add(string.Format(Strings.Cl_UploadUnknownLanguages, LanguageManager.Data(string.Join(", ", u.UnknownLanguages.Select(l => $"{l.Name} ({l.Locale})")))));
        if (u.Flattened.Count > 0)
            lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.Cl_UploadFlattened,
                LanguageManager.Data(string.Join(", ", u.Flattened.Select(f => f.Name).Distinct())), c.EntriesFlattened));
        if (u.LeftOut.Count > 0)
            lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.Cl_UploadMultimedia, LanguageManager.Data(string.Join(", ", u.LeftOut)), c.LeftOutValues));
        if (c.LinksLeftOut > 0)
            lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.Cl_UploadLinks, c.LinksLeftOut));
        _check.Children.Clear();
        if (lines.Count == 0)
            _check.Children.Add(new TextBlock { Text = Strings.Cl_UploadFits, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) });
        else
            _check.Children.Add(CloudImportWindow.Warning(Strings.Cl_UploadWontFit, lines));
    }

    private async Task UploadAsync()
    {
        if (_plan is not { } plan || _folder.SelectedItem is not ComboBoxItem { Tag: CloudFolder folder } || _workspace.Service is not { } service) return;
        if (_name.Text.Trim().Length == 0)
        {
            _state.Text = Strings.Cl_NameNeeded;
            _name.Focus();
            return;
        }
        var account = _workspace.Account!;
        _upload.IsEnabled = false;
        var made = await Work(progress => CloudTransfers.UploadAsync(service, plan, _name.Text.Trim(), _description.Text.Trim(), _copyright.Text.Trim(), folder.Id, progress, _cancel!.Token));
        // The file went with the attempt, sent or not; another try prepares it again.
        _plan = null;
        if (made is null)
        {
            // Prepared again, so Upload can be tried again; the problem stays on show until then.
            var problem = _state.Text;
            await PrepareAsync();
            _state.Text = problem;
            return;
        }
        Uploaded = new CloudUploaded(account, made);
        var text = string.Format(CultureInfo.CurrentCulture, Strings.Cl_Uploaded, LanguageManager.Data(made.Name), made.Entries ?? 0, plan.Counts.Entries);
        _state.Text = text;
        _workspace.SetStatus(text);
        _close.Content = Strings.Cl_Close;
        _source.IsEnabled = false;
    }

    /// <summary>Work with progress here and Stop on the Cancel button; a problem is shown, and null returned.</summary>
    private async Task<T?> Work<T>(Func<IProgress<TransferProgress>, Task<T>> work) where T : class
    {
        _cancel = new CancellationTokenSource();
        _close.Content = Strings.Cl_Stop;
        _source.IsEnabled = false;
        _bar.Visibility = Visibility.Visible;
        _bar.IsIndeterminate = true;
        _state.ClearValue(TextBlock.ForegroundProperty);
        _state.Themed(TextBlock.ForegroundProperty, "Muted");
        try
        {
            return await work(new Progress<TransferProgress>(p =>
            {
                _state.Text = CloudWorkspace.Describe(p);
                _bar.IsIndeterminate = p.Total == 0;
                if (p.Total > 0) _bar.Value = (double)p.Done / p.Total;
            }));
        }
        catch (CloudException ex)
        {
            Problem(CloudText.Describe(ex.Failure));
            Core.Log.Warn("Trados Cloud upload: " + ex.Message);
        }
        catch (OperationCanceledException)
        {
            _state.Text = Strings.Cl_Stopped;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TermbaseException or System.Xml.XmlException)
        {
            Problem(string.Format(Strings.Cl_Failed, LanguageManager.Data(ex is TermbaseException tb ? LibraryText.Describe(tb) : ex.Message)));
            Core.Log.Warn("Trados Cloud upload: " + ex);
        }
        finally
        {
            _cancel.Dispose();
            _cancel = null;
            _bar.Visibility = Visibility.Collapsed;
            _close.Content = Strings.Ed_Cancel;
            _source.IsEnabled = true;
        }
        return null;
    }

    private void Problem(string text)
    {
        _state.Text = text;
        _state.Themed(TextBlock.ForegroundProperty, "Warning");
    }
}
