using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Vocabula.Resources;
using Vocabula.Ui;

namespace Vocabula.Updates;

/// <summary>
/// Offers a newer version: what it is, its release notes (plain text or Markdown, the Markdown shown formatted by
/// ChatText, never as HTML), and Download and Install, which downloads and verifies the installer here with a progress
/// bar.  The window closes with DialogResult true and <see cref="InstallerPath"/> set only when the file passed every
/// check; closing the main window and starting the installer are the caller's (UpdateService).  Ported from Mycelia's
/// Updates/UpdateWindow.cs with this app's theme, strings and direction (TDD 10).
/// </summary>
public sealed class UpdateWindow : Window
{
    private readonly UpdateClient _client;
    private readonly UpdateInfo _info;
    private readonly string _folder;
    private readonly string _fileStem;
    private readonly Button _install;
    private readonly Button _later;
    private readonly StackPanel _progressPanel = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
    private readonly ProgressBar _progress = new() { Height = 6, Minimum = 0, Maximum = 1 };
    private readonly TextBlock _progressText = new() { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
    private CancellationTokenSource? _cancel;
    private readonly string _installText;

    /// <summary>The verified installer, once Download and Install has finished.</summary>
    public string? InstallerPath { get; private set; }

    public UpdateWindow(UpdateClient client, UpdateInfo info, bool required, string folder, string fileStem)
    {
        _client = client;
        _info = info;
        _folder = folder;
        _fileStem = fileStem;
        Title = Strings.Upd_Title;
        Width = 620;
        Height = 500;
        MinWidth = 480;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        UseLayoutRounding = true;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        var root = new DockPanel();

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        // The mark is never mirrored, in a right-to-left interface either.
        var picture = new Image { Width = 44, Height = 44, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top, Source = UiKit.Res<ImageSource>("IconImage") }.LeftToRight();
        DockPanel.SetDock(picture, Dock.Left);
        top.Children.Add(picture);
        var words = new StackPanel();
        var version = LanguageManager.Data(info.Version);
        words.Children.Add(new TextBlock
        {
            Text = string.Format(required ? Strings.Upd_HeadingRequired : Strings.Upd_Heading, version),
            Style = UiKit.Res<Style>("H2"),
            TextWrapping = TextWrapping.Wrap,
        });
        var current = LanguageManager.Data(client.Current.ToString());
        // Each further sentence takes the text so far as {0}, so each language joins its sentences in its own way.
        var about = string.Format(required ? Strings.Upd_RequiredText : Strings.Upd_AvailableText, current);
        if (info.PublishedAt is { } at)
            about = string.Format(Strings.Upd_Published, about, at.ToLocalTime().ToString("D", CultureInfo.CurrentCulture));
        if (!required && info.ReleaseChannel == "beta")
            about = string.Format(Strings.Upd_Beta, about);
        words.Children.Add(Note(about));
        top.Children.Add(words);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var bottom = new StackPanel();
        bottom.Children.Add(_progressPanel);
        _progressPanel.Children.Add(_progress);
        _progressPanel.Children.Add(_progressText);
        _problem.Themed(TextBlock.ForegroundProperty, "Danger");
        bottom.Children.Add(_problem);
        bottom.Children.Add(Note(Strings.Upd_InstallNote));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        _installText = string.Format(Strings.Upd_Install, Size(info.Size));
        _install = new Button { Style = UiKit.Res<Style>("PrimaryButton"), Content = _installText, IsDefault = true };
        _install.Click += async (_, _) => await InstallAsync();
        _later = new Button { Style = UiKit.Res<Style>("SecondaryButton"), Content = Strings.Upd_Later, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        _later.Click += (_, _) =>
        {
            if (_cancel != null)
                _cancel.Cancel();
            else
                Close();
        };
        buttons.Children.Add(_install);
        buttons.Children.Add(_later);
        bottom.Children.Add(buttons);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var notes = new DockPanel();
        var notesHeading = new TextBlock { Text = Strings.Upd_WhatsNew, Style = UiKit.Res<Style>("H3"), Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(notesHeading, Dock.Top);
        notes.Children.Add(notesHeading);
        if (info.NotesUrl is { Length: > 0 } url && Uri.TryCreate(url, UriKind.Absolute, out var notesUri) && notesUri.Scheme == Uri.UriSchemeHttps)
        {
            var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(Strings.Upd_NotesLink)) { NavigateUri = notesUri };
            link.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Brand");
            link.RequestNavigate += (_, e) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { } };
            var more = new TextBlock(link) { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(more, Dock.Bottom);
            notes.Children.Add(more);
        }
        // The notes formatted from their Markdown (headings, bold, italic, code, lists, tables, https links), scrolling in
        // a box.  They are written in English (the changelog), so they read left to right in any interface.
        var hasNotes = info.Notes.Trim().Length > 0;
        var text = new ChatText(hasNotes ? info.Notes.Trim() : Strings.Upd_NoNotes);
        if (hasNotes) text.LeftToRight();
        var box = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12, 8, 12, 8) },
        };
        box.Themed(Border.BackgroundProperty, "SurfaceAlt");
        box.Themed(Border.BorderBrushProperty, "Border");
        notes.Children.Add(box);
        root.Children.Add(notes);

        Content = new Border { Padding = new Thickness(20, 18, 20, 18), Child = root };
        // Zoom (TDD 4.3): this window follows the zoom the person has chosen.
        Ui.Zoom.Prepare(this);
        // F1: help on updates (TDD 11).
        Ui.HelpWindow.Prepare(this, () => Ui.HelpTopics.Updates);
        Closing += (_, e) =>
        {
            // Closing the window while it downloads stops the download first.
            if (_cancel != null)
            {
                _cancel.Cancel();
                e.Cancel = InstallerPath == null && DialogResult != true;
            }
        };
    }

    private static TextBlock Note(string text)
    {
        var note = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Margin = new Thickness(0, 4, 0, 0),
        };
        return note.Themed(TextBlock.ForegroundProperty, "Muted");
    }

    /// <summary>Megabytes (1024 x 1024 bytes) to one decimal, as Mycelia and multifariousStudio show a download's size.</summary>
    private static string Size(long bytes) =>
        string.Format(Strings.Upd_Megabytes, Math.Round(bytes / (1024.0 * 1024.0), 1).ToString("F1", CultureInfo.CurrentCulture));

    private async Task InstallAsync()
    {
        // While the download runs the button reads "Downloading…" and can't be pressed again.
        _install.Content = Strings.Upd_Downloading;
        _install.IsEnabled = false;
        _later.Content = Strings.Upd_Cancel;
        _problem.Visibility = Visibility.Collapsed;
        _progressPanel.Visibility = Visibility.Visible;
        _progress.Value = 0;
        _progressText.Text = Strings.Upd_Downloading;
        Cursor = Cursors.AppStarting;
        _cancel = new CancellationTokenSource();
        try
        {
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                double share = p.Total > 0 ? (double)p.Done / p.Total : 0;
                _progress.Value = share;
                _progressText.Text = p.Done >= p.Total
                    ? Strings.Upd_Verifying
                    : string.Format(Strings.Upd_DownloadingProgress, (int)(share * 100), Size(p.Done), Size(p.Total));
            });
            InstallerPath = await _client.DownloadAndVerifyAsync(_info, _folder, _fileStem, progress, _cancel.Token);
            _progressText.Text = Strings.Upd_Verified;
            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            _progressPanel.Visibility = Visibility.Collapsed;
            Show(Strings.Upd_DownloadCancelled);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            _progressPanel.Visibility = Visibility.Collapsed;
            Core.Log.Warn("The update could not be installed: " + ex.Message);
            var reason = ex is UpdateException u ? UpdateService.Describe(u.Failure) : LanguageManager.Data(ex.Message);
            Show(string.Format(Strings.Upd_CantInstall, reason));
        }
        finally
        {
            _cancel?.Dispose();
            _cancel = null;
            Cursor = null;
            if (InstallerPath == null)
            {
                _install.Content = _installText;
                _install.IsEnabled = true;
                _later.Content = Strings.Upd_Later;
            }
        }
    }

    private void Show(string problem)
    {
        _problem.Text = problem;
        _problem.Visibility = Visibility.Visible;
    }
}
