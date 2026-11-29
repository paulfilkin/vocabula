using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// vocabula's own message box (TDD 6.4, #29), in place of Windows' one: its buttons in the interface language (Windows
/// words Yes and No in its own), the theme's colours, right to left for Arabic and Hebrew, and the zoom.  Enter presses
/// the default button and Esc the one that changes nothing; Ctrl+C copies the title and message, as in Windows' box.
/// Screen readers hear the message with each button, as they do for Windows' box.
/// </summary>
public sealed class MessageDialog : Window
{
    private MessageBoxResult _result;

    private MessageDialog(string text, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);
        AutomationProperties.SetHelpText(this, text);

        // Closed without a button (the title bar, Alt+F4): the answer that changes nothing.
        var cancel = buttons switch
        {
            MessageBoxButton.YesNoCancel or MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
            MessageBoxButton.YesNo => MessageBoxResult.No,
            _ => MessageBoxResult.OK,
        };
        _result = cancel;

        var message = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            // A line no wider than reads easily, and never wider than the screen at the zoom in use.
            MaxWidth = Math.Min(440, SystemParameters.WorkArea.Width * 0.8 / Zoom.Transform.ScaleX),
            VerticalAlignment = VerticalAlignment.Center,
        };
        message.SetResourceReference(TextBlock.StyleProperty, "Body");

        var body = new DockPanel { Margin = new Thickness(24, 22, 24, 0), LastChildFill = true };
        if (IconOf(image) is { } icon)
        {
            var (geometry, colour) = icon;
            var path = UiKit.Icon(geometry, 30);
            path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, colour);
            path.VerticalAlignment = VerticalAlignment.Top;
            path.Margin = new Thickness(0, 0, 16, 0);
            DockPanel.SetDock(path, Dock.Left);
            body.Children.Add(path);
        }
        body.Children.Add(message);

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(24, 22, 24, 20) };
        Button? first = null, chosen = null;
        foreach (var (result, label) in ButtonsOf(buttons))
        {
            var isDefault = result == defaultResult;
            var button = UiKit.Button(isDefault ? "PrimaryButton" : "SecondaryButton", label, (_, _) => { _result = result; Close(); });
            button.MinWidth = 90;
            button.IsDefault = isDefault;
            button.IsCancel = result == cancel;
            if (row.Children.Count > 0) button.Margin = new Thickness(8, 0, 0, 0);
            // Read out with the button, as screen readers do with Windows' own box.
            AutomationProperties.SetHelpText(button, text);
            row.Children.Add(button);
            first ??= button;
            if (isDefault) chosen = button;
        }
        // No default among the buttons (a caller's mistake): the first one is.
        if (chosen is null && first is not null)
        {
            first.IsDefault = true;
            first.Style = UiKit.Res<Style>("PrimaryButton");
            chosen = first;
        }

        var panel = new StackPanel();
        panel.Children.Add(body);
        panel.Children.Add(row);
        Content = panel;
        Zoom.Prepare(this);

        Loaded += (_, _) => chosen?.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                try { Clipboard.SetText(title + Environment.NewLine + Environment.NewLine + text); }
                catch (System.Runtime.InteropServices.ExternalException) { /* the clipboard is busy: nothing copied */ }
                e.Handled = true;
            }
        };
    }

    /// <summary>
    /// Shows a message and waits for the answer, like <see cref="MessageBox.Show(Window, string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult)"/>.
    /// Centred on <paramref name="owner"/>, or on the main window when there is none, or on the screen.
    /// </summary>
    public static MessageBoxResult Show(Window? owner, string text, string title, MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        var dialog = new MessageDialog(text, title, buttons, image, defaultResult);
        owner ??= Application.Current?.MainWindow is { IsVisible: true } main ? main : null;
        if (owner is not null && owner != dialog)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.ShowInTaskbar = true;
        }
        dialog.ShowDialog();
        return dialog._result;
    }

    /// <summary>The buttons, in Windows' order (the interface mirrors them right to left).</summary>
    private static IEnumerable<(MessageBoxResult, string)> ButtonsOf(MessageBoxButton buttons) => buttons switch
    {
        MessageBoxButton.OKCancel => [(MessageBoxResult.OK, Strings.Common_OK), (MessageBoxResult.Cancel, Strings.Ed_Cancel)],
        MessageBoxButton.YesNo => [(MessageBoxResult.Yes, Strings.Common_Yes), (MessageBoxResult.No, Strings.Common_No)],
        MessageBoxButton.YesNoCancel => [(MessageBoxResult.Yes, Strings.Common_Yes), (MessageBoxResult.No, Strings.Common_No), (MessageBoxResult.Cancel, Strings.Ed_Cancel)],
        _ => [(MessageBoxResult.OK, Strings.Common_OK)],
    };

    /// <summary>The icon and its colour; none for <see cref="MessageBoxImage.None"/>.</summary>
    private static (string, string)? IconOf(MessageBoxImage image) => image switch
    {
        MessageBoxImage.Warning => ("Warning", "Warning"),
        MessageBoxImage.Error => ("Warning", "Danger"),
        MessageBoxImage.Question => ("Question", "Brand"),
        MessageBoxImage.Information => ("Info", "Brand"),
        _ => null,
    };
}
