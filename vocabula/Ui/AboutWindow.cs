using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>Help › About: the icon, name, version, copyright and support link.</summary>
public sealed class AboutWindow : Window
{
    private const string SupportUrl = "https://multifarious.filkin.com/";

    public AboutWindow()
    {
        Title = Strings.About_Title;
        Width = 420;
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

        var panel = new StackPanel { Margin = new Thickness(32, 28, 32, 24) };
        panel.Children.Add(new Image { Source = UiKit.Res<ImageSource>("IconImage"), Width = 72, Height = 72, HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight });
        panel.Children.Add(new TextBlock { Text = Strings.App_Name, Style = UiKit.Res<Style>("H1"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 2) });
        panel.Children.Add(new TextBlock { Text = string.Format(Strings.About_Version, MainWindow.Version), Style = UiKit.Res<Style>("Caption"), HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = Strings.App_Description, Style = UiKit.Res<Style>("Body"), TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 18, 0, 18) });

        var link = new Hyperlink(new Run(Strings.About_Support)) { NavigateUri = new Uri(SupportUrl) };
        link.RequestNavigate += (_, e) =>
        {
            Process.Start(new ProcessStartInfo { FileName = e.Uri.AbsoluteUri, UseShellExecute = true });
            e.Handled = true;
        };
        panel.Children.Add(new TextBlock(link) { HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight });
        panel.Children.Add(new TextBlock { Text = string.Format(Strings.About_Copyright, DateTime.Now.Year), Style = UiKit.Res<Style>("Caption"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });

        // The flag set's credit, and its licence in the notices beside the program (#54).
        var credit = new TextBlock { Style = UiKit.Res<Style>("Caption"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 20) };
        credit.Inlines.Add(new Run(string.Format(Strings.About_Flags, LanguageManager.Data("flag-icons"), LanguageManager.Data("© 2013 Panayiotis Lipiridis")) + " "));
        var notices = new Hyperlink(new Run(Strings.About_Notices));
        notices.Click += (_, _) =>
        {
            var file = Path.Combine(AppContext.BaseDirectory, "ThirdPartyNotices.txt");
            try
            {
                Process.Start(new ProcessStartInfo { FileName = file, UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
            {
                Core.Log.Warn($"Could not open {file}: {ex.Message}");
            }
        };
        credit.Inlines.Add(notices);
        panel.Children.Add(credit);

        var close = UiKit.Button("PrimaryButton", Strings.About_Close, (_, _) => Close());
        close.IsDefault = true;
        close.IsCancel = true;
        close.MinWidth = 110;
        close.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(close);

        Content = panel;
        // Zoom (TDD 4.3): this window follows the zoom the person has chosen.
        Zoom.Prepare(this);
        // F1: the help's contents (TDD 11).
        HelpWindow.Prepare(this, () => HelpTopics.Contents);
    }
}
