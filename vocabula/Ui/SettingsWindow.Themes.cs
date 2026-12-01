using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Vocabula.Core;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// Themes (TDD 5.3, #21): on General, which theme Light and Dark use; on the Themes page, the built-in themes and the
/// person's own, each with a preview, and Edit, New, Duplicate, Rename, Delete, Import and Export.  The page acts on
/// the theme files at once; which theme is used is kept by OK, like the rest of Settings.
/// </summary>
public sealed partial class SettingsWindow
{
    private readonly ComboBox _lightTheme = new() { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ComboBox _darkTheme = new() { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ListBox _themeList = new() { MinHeight = 160, MaxHeight = 320 };
    private readonly TextBlock _themeStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), MinHeight = 18 };
    private Button? _themeEdit, _themeRename, _themeDelete;

    /// <summary>The themes chosen here for Light and Dark, kept by OK; and those when the window opened, for Cancel.</summary>
    private string _lightId = ThemeStore.Light, _darkId = ThemeStore.Dark;
    private string _lightBefore = ThemeStore.Light, _darkBefore = ThemeStore.Dark;
    private bool _fillingThemes;

    /// <summary>A theme in the lists: a built-in one or one of the person's own.</summary>
    private sealed record ThemeEntry(string Id, string Name, ThemeBase Base, CustomTheme? Own);

    private ThemeChoice PendingTheme =>
        _themeLight.IsChecked == true ? ThemeChoice.Light : _themeDark.IsChecked == true ? ThemeChoice.Dark : ThemeChoice.System;

    /// <summary>The choice on General shown at once, so it can be judged before OK.</summary>
    private void PreviewTheme() => ThemeManager.Apply(PendingTheme, _lightId, _darkId);

    private void PrepareThemes()
    {
        _lightId = _lightBefore = _settings.LightTheme;
        _darkId = _darkBefore = _settings.DarkTheme;
        AutomationProperties.SetName(_lightTheme, Strings.Opt_LightTheme);
        AutomationProperties.SetName(_darkTheme, Strings.Opt_DarkTheme);
        _lightTheme.SelectionChanged += (_, _) => ChooseTheme(_lightTheme, id => _lightId = id);
        _darkTheme.SelectionChanged += (_, _) => ChooseTheme(_darkTheme, id => _darkId = id);
        FillThemes();
    }

    private void ChooseTheme(ComboBox box, Action<string> set)
    {
        if (_fillingThemes || (box.SelectedItem as ComboBoxItem)?.Tag is not ThemeEntry entry) return;
        set(entry.Id);
        PreviewTheme();
    }

    /// <summary>Every theme: the built-in Light and Dark first, then the person's own by name.</summary>
    private static List<ThemeEntry> AllThemes() =>
    [
        new(ThemeStore.Light, Strings.Opt_ThemeLight, ThemeBase.Light, null),
        new(ThemeStore.Dark, Strings.Opt_ThemeDark, ThemeBase.Dark, null),
        .. ThemeManager.Store.List().Select(t => new ThemeEntry(t.Id, t.Name, t.Base, t)),
    ];

    /// <summary>The General choices and the Themes list as the files stand; a chosen theme that has gone becomes the built-in one.</summary>
    private void FillThemes(string? select = null)
    {
        _fillingThemes = true;
        try
        {
            var all = AllThemes();
            if (all.All(t => t.Id != _lightId)) _lightId = ThemeStore.Light;
            if (all.All(t => t.Id != _darkId)) _darkId = ThemeStore.Dark;
            Fill(_lightTheme, all.Where(t => t.Base == ThemeBase.Light), _lightId);
            Fill(_darkTheme, all.Where(t => t.Base == ThemeBase.Dark), _darkId);

            var keep = select ?? ((_themeList.SelectedItem as ListBoxItem)?.Tag as ThemeEntry)?.Id;
            _themeList.Items.Clear();
            foreach (var entry in all) _themeList.Items.Add(ThemeItem(entry));
            _themeList.SelectedItem = _themeList.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((ThemeEntry)i.Tag).Id == keep) ?? _themeList.Items[0];
        }
        finally
        {
            _fillingThemes = false;
        }
        ThemeButtons();

        static void Fill(ComboBox box, IEnumerable<ThemeEntry> themes, string chosen)
        {
            box.Items.Clear();
            foreach (var t in themes)
            {
                var item = new ComboBoxItem { Content = t.Name, Tag = t };
                box.Items.Add(item);
                if (t.Id == chosen) box.SelectedItem = item;
            }
        }
    }

    /// <summary>A theme in the list: a strip of its main colours, its name, and whether it is light or dark and built in.</summary>
    private static ListBoxItem ThemeItem(ThemeEntry entry)
    {
        var colours = entry.Own is { } own ? ThemeManager.FullColours(own) : ThemeManager.BaseColours(entry.Base);
        var strip = new Border { CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        strip.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");
        var swatches = new StackPanel { Orientation = Orientation.Horizontal };
        // The preview is in the theme's own colours, not the colours in use, so it isn't themed.
        foreach (var key in new[] { "TopBar", "AppBackground", "Surface", "Ink", "Brand", "BrandAccent", "Highlight" })
            swatches.Children.Add(new Border { Width = 14, Height = 22, Background = ThemeManager.ToColour(colours.GetValueOrDefault(key)) is { } c ? new SolidColorBrush(c) : Brushes.Transparent });
        strip.Child = swatches;

        var kind = (entry.Own is null, entry.Base) switch
        {
            (true, ThemeBase.Light) => Strings.Theme_BuiltInLight,
            (true, _) => Strings.Theme_BuiltInDark,
            (false, ThemeBase.Light) => Strings.Theme_OwnLight,
            _ => Strings.Theme_OwnDark,
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = entry.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = kind, Style = UiKit.Res<Style>("Caption") });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { strip, text } };
        var item = new ListBoxItem { Content = row, Tag = entry, Padding = new Thickness(8, 6, 8, 6) };
        AutomationProperties.SetName(item, entry.Name + ", " + kind);
        return item;
    }

    private ThemeEntry? SelectedTheme => (_themeList.SelectedItem as ListBoxItem)?.Tag as ThemeEntry;

    /// <summary>Edit, Rename and Delete work on the person's own themes only.</summary>
    private void ThemeButtons()
    {
        var own = SelectedTheme?.Own is not null && !_settings.ReadOnly;
        foreach (var b in new[] { _themeEdit, _themeRename, _themeDelete })
            if (b is not null) b.IsEnabled = own;
    }

    /// <summary>On General: the theme Light and Dark each use.</summary>
    private FrameworkElement ThemeChoices()
    {
        var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        foreach (var (row, label, box) in new[] { (0, Strings.Opt_LightTheme, _lightTheme), (1, Strings.Opt_DarkTheme, _darkTheme) })
        {
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 6) };
            Grid.SetRow(text, row);
            grid.Children.Add(text);
            box.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
        }
        return grid;
    }

    private FrameworkElement ThemesPage()
    {
        var page = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        page.Children.Add(Label(Strings.Theme_Page));
        _themeList.Style = UiKit.Res<Style>("PlainList");
        AutomationProperties.SetName(_themeList, Strings.Theme_Page);
        _themeList.SelectionChanged += (_, _) => ThemeButtons();
        _themeList.MouseDoubleClick += (_, _) => { if (SelectedTheme?.Own is not null && !_settings.ReadOnly) EditTheme(); };
        page.Children.Add(_themeList);

        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        Button Add(string text, string icon, Action run)
        {
            var b = UiKit.Button("SecondaryButton", text, (_, _) => run(), icon: icon);
            b.Margin = new Thickness(0, 0, 8, 8);
            b.IsEnabled = !_settings.ReadOnly;
            buttons.Children.Add(b);
            return b;
        }
        _themeEdit = Add(Strings.Theme_Edit, "Edit", EditTheme);
        Add(Strings.Theme_New, "Plus", NewTheme);
        Add(Strings.Theme_Duplicate, "Copy", DuplicateTheme);
        _themeRename = Add(Strings.Theme_Rename, "Edit", RenameTheme);
        _themeDelete = Add(Strings.Theme_Delete, "Trash", DeleteTheme);
        Add(Strings.Theme_Import, "Open", ImportTheme);
        Add(Strings.Theme_Export, "Upload", ExportTheme);
        page.Children.Add(buttons);

        _themeStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AutomationProperties.SetLiveSetting(_themeStatus, AutomationLiveSetting.Polite);
        page.Children.Add(_themeStatus);
        page.Children.Add(Note(Strings.Theme_PageNote));
        ThemeButtons();
        return page;
    }

    /// <summary>A theme to work on: one of the person's own as saved, or a built-in one as a theme setting nothing.</summary>
    private static CustomTheme Working(ThemeEntry entry) =>
        entry.Own is { } own ? ThemeManager.Store.Load(own.Id) ?? own : new CustomTheme { Name = entry.Name, Base = entry.Base };

    private void EditTheme()
    {
        if (SelectedTheme is not { Own: not null } entry) return;
        OpenEditor(Working(entry), Strings.Theme_Saved);
    }

    /// <summary>The editor on a theme; on Save the theme is written and the lists shown again with it chosen.</summary>
    private void OpenEditor(CustomTheme theme, string done)
    {
        CustomTheme? saved = null;
        var editor = new ThemeEditorWindow(theme, t => { ThemeManager.Store.Save(t); saved = t; }, PreviewTheme) { Owner = this };
        if (editor.ShowDialog() != true || saved is null) return;
        FillThemes(saved.Id);
        PreviewTheme();
        ThemeStatus(done, saved.Name);
        Log.Info("Theme saved.");
    }

    /// <summary>New: a name and the theme to start from, then the editor.  Nothing is written until the editor's Save.</summary>
    private void NewTheme()
    {
        var name = new TextBox { Width = 300, MaxLength = ThemeFile.MaxName, Text = ThemeManager.Store.FreeName(Strings.Theme_NewDefaultName) };
        AutomationProperties.SetName(name, Strings.Theme_Name);
        var from = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(from, Strings.Theme_StartFrom);
        foreach (var entry in AllThemes())
            from.Items.Add(new ComboBoxItem { Content = entry.Name, Tag = entry });
        from.SelectedItem = from.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((ThemeEntry)i.Tag).Id == SelectedTheme?.Id) ?? from.Items[0];
        var problem = Problem();
        var body = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = Strings.Theme_Name, Margin = new Thickness(0, 0, 0, 4) }, name,
                new TextBlock { Text = Strings.Theme_StartFrom, Margin = new Thickness(0, 12, 0, 4) }, from,
                problem,
            },
        };
        name.SelectAll();
        if (!AskTheme(Strings.Theme_NewTitle, body, name, () => NameAllowed(name.Text, null, problem))) return;
        var start = Working((ThemeEntry)((ComboBoxItem)from.SelectedItem).Tag).Copy(name.Text.Trim());
        OpenEditor(start, Strings.Theme_Created);
    }

    private void DuplicateTheme()
    {
        if (SelectedTheme is not { } entry) return;
        var copy = Working(entry).Copy(ThemeManager.Store.FreeName(Fit(string.Format(CultureInfo.CurrentCulture, Strings.Theme_CopyName, entry.Name))));
        if (!Write(() => ThemeManager.Store.Save(copy))) return;
        FillThemes(copy.Id);
        ThemeStatus(Strings.Theme_Created, copy.Name);
    }

    private void RenameTheme()
    {
        if (SelectedTheme is not { Own: not null } entry) return;
        var name = new TextBox { Width = 300, MaxLength = ThemeFile.MaxName, Text = entry.Name };
        AutomationProperties.SetName(name, Strings.Theme_Name);
        var problem = Problem();
        var body = new StackPanel { Children = { new TextBlock { Text = Strings.Theme_Name, Margin = new Thickness(0, 0, 0, 4) }, name, problem } };
        name.SelectAll();
        if (!AskTheme(Strings.Theme_RenameTitle, body, name, () => NameAllowed(name.Text, entry.Id, problem))) return;
        var theme = Working(entry);
        theme.Name = name.Text.Trim();
        if (!Write(() => ThemeManager.Store.Save(theme))) return;
        FillThemes(theme.Id);
        ThemeStatus(Strings.Theme_Renamed, theme.Name);
    }

    private void DeleteTheme()
    {
        if (SelectedTheme is not { Own: not null } entry) return;
        var question = string.Format(CultureInfo.CurrentCulture, Strings.Theme_DeleteQuestion, LanguageManager.Data(entry.Name));
        if (MessageDialog.Show(this, question, Strings.Theme_Page, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (!Write(() => ThemeManager.Store.Delete(entry.Id))) return;
        // A theme in use that has gone is replaced by the built-in one (FillThemes), and shown at once.
        FillThemes();
        PreviewTheme();
        ThemeStatus(Strings.Theme_Deleted, entry.Name);
        Log.Info("Theme deleted.");
    }

    private void ImportTheme()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Strings.Theme_ImportTitle, Filter = Strings.Theme_FileFilter + "|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        var file = Path.GetFileName(dialog.FileName);
        CustomTheme? theme;
        ThemeProblem problem;
        string detail;
        try
        {
            // The size first, so a large file isn't read whole.
            (theme, problem, detail) = new FileInfo(dialog.FileName).Length > ThemeFile.MaxBytes
                ? (null, ThemeProblem.TooLarge, "")
                : ThemeFile.Read(File.ReadAllText(dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageDialog.Show(this, string.Format(CultureInfo.CurrentCulture, Strings.Theme_ReadFailed, LanguageManager.Data(file), ex.Message), Strings.Theme_ImportTitle, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            return;
        }
        if (theme is null)
        {
            MessageDialog.Show(this, string.Format(CultureInfo.CurrentCulture, Strings.Theme_ImportRefused, LanguageManager.Data(file), ProblemText(problem, detail)), Strings.Theme_ImportTitle, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            Log.Info($"Theme import refused: {problem}.");
            return;
        }
        theme.Name = ThemeManager.Store.FreeName(theme.Name);
        if (!Write(() => ThemeManager.Store.Save(theme))) return;
        FillThemes(theme.Id);
        ThemeStatus(Strings.Theme_Imported, theme.Name);
        Log.Info("Theme imported.");
    }

    private void ExportTheme()
    {
        if (SelectedTheme is not { } entry) return;
        // A built-in theme is written with all its colours, so it can be edited elsewhere and imported.
        var theme = entry.Own is null ? new CustomTheme { Name = entry.Name, Base = entry.Base, Colours = ThemeManager.BaseColours(entry.Base) } : Working(entry);
        var invalid = Path.GetInvalidFileNameChars();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Strings.Theme_ExportTitle,
            Filter = Strings.Theme_FileFilter + "|*.json",
            FileName = new string(theme.Name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()) + ".json",
        };
        if (dialog.ShowDialog(this) != true) return;
        if (!Write(() => File.WriteAllText(dialog.FileName, ThemeFile.Write(theme)))) return;
        _themeStatus.Text = string.Format(CultureInfo.CurrentCulture, Strings.Theme_Exported, LanguageManager.Data(theme.Name), LanguageManager.Data(dialog.FileName));
        Log.Info("Theme exported.");
    }

    /// <summary>Why a file was refused, in words.</summary>
    internal static string ProblemText(ThemeProblem problem, string detail) => problem switch
    {
        ThemeProblem.TooLarge => Strings.Theme_ProblemTooLarge,
        ThemeProblem.NotJson => Strings.Theme_ProblemNotJson,
        ThemeProblem.NewerVersion => string.Format(CultureInfo.CurrentCulture, Strings.Theme_ProblemNewerVersion, LanguageManager.Data(detail)),
        ThemeProblem.BadName => string.Format(CultureInfo.CurrentCulture, Strings.Theme_ProblemBadName, ThemeFile.MaxName),
        ThemeProblem.BadBase => Strings.Theme_ProblemBadBase,
        ThemeProblem.UnknownKey => string.Format(CultureInfo.CurrentCulture, Strings.Theme_ProblemUnknownKey, LanguageManager.Data(detail)),
        ThemeProblem.BadColour => string.Format(CultureInfo.CurrentCulture, Strings.Theme_ProblemBadColour, ThemeEditorWindow.KeyName(detail)),
        ThemeProblem.UnknownFont => string.Format(CultureInfo.CurrentCulture, Strings.Theme_ProblemUnknownFont, LanguageManager.Data(detail)),
        ThemeProblem.BadFont => string.Format(CultureInfo.CurrentCulture, Strings.Theme_ProblemBadFont, ThemeEditorWindow.FontRoleName(detail)),
        ThemeProblem.BadSize => string.Format(CultureInfo.CurrentCulture, Strings.Theme_ProblemBadSize, ThemeEditorWindow.FontRoleName(detail), ThemeFonts.MinSize, ThemeFonts.MaxSize),
        _ => Strings.Theme_ProblemNotATheme,
    };

    private void ThemeStatus(string format, string name) =>
        _themeStatus.Text = string.Format(CultureInfo.CurrentCulture, format, LanguageManager.Data(name));

    /// <summary>Runs a change to the files; a failure is shown and the change is reported as not made.</summary>
    private bool Write(Action change)
    {
        try
        {
            change();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageDialog.Show(this, string.Format(CultureInfo.CurrentCulture, Strings.Theme_SaveFailed, ex.Message), Strings.Theme_Page, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            return false;
        }
    }

    private static string Fit(string name) => name.Length > ThemeFile.MaxName ? name[..ThemeFile.MaxName] : name;

    private static TextBlock Problem()
    {
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MaxWidth = 300 };
        problem.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Polite);
        return problem;
    }

    /// <summary>A name may be used: not empty, not too long, and no other theme of the person's has it.</summary>
    private static bool NameAllowed(string text, string? exceptId, TextBlock problem)
    {
        var name = text.Trim();
        if (name.Length is 0 or > ThemeFile.MaxName)
        {
            problem.Text = string.Format(CultureInfo.CurrentCulture, Strings.Theme_NameInvalid, ThemeFile.MaxName);
            return false;
        }
        if (ThemeManager.Store.List().Any(t => t.Id != exceptId && string.Equals(t.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            problem.Text = string.Format(CultureInfo.CurrentCulture, Strings.Theme_NameTaken, LanguageManager.Data(name));
            return false;
        }
        return true;
    }

    /// <summary>A small dialog over this window: the content, OK (when <paramref name="valid"/>) and Cancel.  True for OK.</summary>
    private bool AskTheme(string title, FrameworkElement body, IInputElement? focus, Func<bool> valid)
    {
        var dialog = new Window
        {
            Title = title,
            Owner = this,
            SizeToContent = SizeToContent.WidthAndHeight,
            MinWidth = 380,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        UiKit.Typeface(dialog);
        dialog.Themed(BackgroundProperty, "Surface");
        dialog.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(dialog);
        LanguageManager.Prepare(dialog);
        var ok = UiKit.Button("PrimaryButton", Strings.Common_OK, (_, _) => { if (valid()) dialog.DialogResult = true; });
        ok.IsDefault = true;
        ok.MinWidth = 90;
        var cancel = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => dialog.DialogResult = false);
        cancel.IsCancel = true;
        cancel.MinWidth = 90;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0), Children = { ok, cancel } };
        dialog.Content = new StackPanel { Margin = new Thickness(20, 16, 20, 16), Children = { body, footer } };
        Zoom.Prepare(dialog);
        HelpWindow.Prepare(dialog, () => HelpTopics.SettingsPage("Themes"));
        dialog.Loaded += (_, _) => (focus ?? ok).Focus();
        return dialog.ShowDialog() == true;
    }
}
