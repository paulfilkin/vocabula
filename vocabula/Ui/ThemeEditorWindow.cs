using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Vocabula.Resources;

namespace Vocabula.Ui;

/// <summary>
/// The theme editor (TDD 5.3, #21): a theme's name and every colour it can set, grouped by role, each with a swatch
/// that opens Windows' colour dialog, its value as #RRGGBB (or #AARRGGBB) and Reset.  Each change shows at once across
/// vocabula; the pairs below WCAG AA are listed at the foot in words and marked beside their colours, each with the
/// nearest darker and lighter shades that pass, without stopping the person.  Save writes the theme; Cancel puts back
/// what was shown before.
/// </summary>
public sealed class ThemeEditorWindow : Window
{
    private readonly CustomTheme _theme;
    private readonly Dictionary<string, string> _base;
    private readonly Action<CustomTheme> _saved;
    private readonly Action _restore;
    private readonly TextBox _name = new() { MinWidth = 260, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = ThemeFile.MaxName };
    private readonly StackPanel _contrast = new();
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Dictionary<string, Row> _rows = [];
    private bool _showing;

    /// <summary>One colour's controls; <paramref name="Shades"/> holds the shades offered when it is flagged.</summary>
    private sealed record Row(Border Swatch, TextBox Value, FrameworkElement Flag, TextBlock FlagText, WrapPanel Shades);

    /// <summary>One role's font controls (#105): its family, its size and the note shown when the font isn't installed.</summary>
    private sealed record FontRow(ComboBox Family, TextBox Size, TextBlock Note);

    private readonly Dictionary<string, FontRow> _fontRows = [];

    /// <param name="theme">The theme to edit; a copy is changed, and given to <paramref name="saved"/> on Save.</param>
    /// <param name="saved">Writes the theme; it is called before the window closes.</param>
    /// <param name="restore">Shows again what was shown before the editor opened (Cancel, and after Save).</param>
    public ThemeEditorWindow(CustomTheme theme, Action<CustomTheme> saved, Action restore)
    {
        _theme = theme.Copy(theme.Name);
        _theme.Id = theme.Id;
        _base = ThemeManager.BaseColours(theme.Base);
        _saved = saved;
        _restore = restore;
        Title = string.Format(CultureInfo.CurrentCulture, Strings.Theme_EditorTitle, LanguageManager.Data(theme.Name));
        Width = 820;
        Height = 700;
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        UiKit.Typeface(this);
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        var save = UiKit.Button("PrimaryButton", Strings.Theme_Save, (_, _) => Save(), icon: "Check");
        save.MinWidth = 110;
        save.IsDefault = true;
        var cancel = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => Close());
        cancel.IsCancel = true;
        cancel.MinWidth = 90;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        var resetAll = UiKit.Button("GhostButton", Strings.Theme_ResetAll, (_, _) =>
        {
            _theme.Fonts.Clear();
            Reset(ThemeKeys.All.Select(k => k.Key));
        }, icon: "Undo");

        var head = new StackPanel();
        head.Children.Add(new TextBlock { Text = Strings.Theme_EditorCaption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var nameLabel = new TextBlock { Text = Strings.Theme_Name, Style = UiKit.Res<Style>("Caption"), Margin = new Thickness(2, 0, 0, 4) };
        head.Children.Add(nameLabel);
        AutomationProperties.SetName(_name, Strings.Theme_Name);
        _name.Text = theme.Name;
        head.Children.Add(_name);
        _problem.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        AutomationProperties.SetLiveSetting(_problem, AutomationLiveSetting.Polite);
        head.Children.Add(_problem);
        var basedOn = new TextBlock
        {
            Text = string.Format(CultureInfo.CurrentCulture, Strings.Theme_BasedOn, theme.Base == ThemeBase.Dark ? Strings.Opt_ThemeDark : Strings.Opt_ThemeLight),
            Margin = new Thickness(2, 10, 0, 8),
        };
        basedOn.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        head.Children.Add(basedOn);

        var body = new StackPanel();
        foreach (var group in Enum.GetValues<ThemeGroup>())
            body.Children.Add(Group(group));
        body.Children.Add(FontsGroup());
        body.Children.Add(ContrastSection());
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(save, Dock.Right);
        DockPanel.SetDock(resetAll, Dock.Left);
        footer.Children.Add(cancel);
        footer.Children.Add(save);
        footer.Children.Add(resetAll);

        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(footer);
        root.Children.Add(scroll);
        var frame = new Border { Padding = new Thickness(20, 16, 20, 16), Child = root };
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Content = frame;
        Zoom.Prepare(this);
        HelpWindow.Prepare(this, () => HelpTopics.ThemeEditor);

        _name.TextChanged += (_, _) => _problem.Text = "";
        Refresh(preview: true);
        Loaded += (_, _) => _name.Focus();
        // Cancel, Esc or the title bar: what was shown before comes back.  After Save it comes back too, with the
        // theme as saved.
        Closed += (_, _) => _restore();
    }

    /// <summary>The colour a key has now: the theme's, else the base palette's.</summary>
    private string Colour(string key) => _theme.Colours.TryGetValue(key, out var hex) ? hex : _base.GetValueOrDefault(key, "#000000");

    /// <summary>A group's colours under its heading, as a named group for screen readers, with Reset group.</summary>
    private FrameworkElement Group(ThemeGroup group)
    {
        var name = GroupName(group);
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 12) };
        var heading = new DockPanel { LastChildFill = true, Margin = new Thickness(2, 0, 0, 6) };
        var keys = ThemeKeys.All.Where(k => k.Group == group).Select(k => k.Key).ToList();
        var reset = UiKit.Button("GhostButton", Strings.Theme_ResetGroup, (_, _) => Reset(keys));
        AutomationProperties.SetName(reset, string.Format(CultureInfo.CurrentCulture, Strings.Theme_ResetFor, name));
        DockPanel.SetDock(reset, Dock.Right);
        heading.Children.Add(reset);
        var title = UiKit.Text(name.ToUpper(CultureInfo.CurrentCulture), "Caption");
        title.FontWeight = FontWeights.SemiBold;
        title.VerticalAlignment = VerticalAlignment.Center;
        heading.Children.Add(title);
        panel.Children.Add(heading);
        foreach (var key in keys) panel.Children.Add(ColourRow(key));
        return new NamedGroup(name) { Content = panel };
    }

    /// <summary>One colour: swatch, name and where it shows, value, the contrast mark and Reset.</summary>
    private FrameworkElement ColourRow(string key)
    {
        var name = KeyName(key);
        var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // The swatch is drawn in the colour itself, not the theme's, so it is a button with its own fill.
        var swatch = new Border { Width = 34, Height = 22, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
        swatch.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");
        var pick = new Button { Content = swatch, Style = UiKit.Res<Style>("IconButton"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        AutomationProperties.SetName(pick, string.Format(CultureInfo.CurrentCulture, Strings.Theme_PickFor, name));
        pick.ToolTip = AutomationProperties.GetName(pick);
        pick.Click += (_, _) => Pick(key);
        row.Children.Add(pick);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var flagText = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        flagText.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        text.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = KeyDescription(key), Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap });
        text.Children.Add(flagText);
        var shades = new WrapPanel { Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        text.Children.Add(shades);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        var flag = UiKit.Icon("Warning", 16);
        flag.Stroke = null;
        flag.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Danger");
        flag.Margin = new Thickness(8, 0, 4, 0);
        flag.VerticalAlignment = VerticalAlignment.Center;
        flag.Visibility = Visibility.Collapsed;
        var value = new TextBox { Width = 104, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), MaxLength = 9, FlowDirection = FlowDirection.LeftToRight };
        AutomationProperties.SetName(value, string.Format(CultureInfo.CurrentCulture, Strings.Theme_ValueFor, name));
        value.TextChanged += (_, _) =>
        {
            if (_showing || ThemeFile.Normal(value.Text) is not { } hex || hex == Colour(key)) return;
            Set(key, hex, writeValue: false);
        };
        // A value left half typed goes back to the colour in use.
        value.LostKeyboardFocus += (_, _) => value.Text = Colour(key);
        var values = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        values.Children.Add(flag);
        values.Children.Add(value);
        Grid.SetColumn(values, 2);
        row.Children.Add(values);

        var reset = UiKit.Button("GhostButton", Strings.Theme_Reset, (_, _) => Reset([key]));
        AutomationProperties.SetName(reset, string.Format(CultureInfo.CurrentCulture, Strings.Theme_ResetFor, name));
        reset.Margin = new Thickness(6, 0, 0, 0);
        reset.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(reset, 3);
        row.Children.Add(reset);

        _rows[key] = new Row(swatch, value, flag, flagText, shades);
        return row;
    }

    /// <summary>
    /// Fonts (#105): for each role, its family (an installed font chosen from the list, or a name typed), its size in
    /// points and Reset.  Left alone, a role has its default; a font not installed on this computer is kept in the theme
    /// but shown in the default, with a note.
    /// </summary>
    private FrameworkElement FontsGroup()
    {
        var name = Strings.Theme_Group_Fonts;
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 12) };
        var heading = new DockPanel { LastChildFill = true, Margin = new Thickness(2, 0, 0, 6) };
        var reset = UiKit.Button("GhostButton", Strings.Theme_ResetGroup, (_, _) => { _theme.Fonts.Clear(); Refresh(preview: true); });
        AutomationProperties.SetName(reset, string.Format(CultureInfo.CurrentCulture, Strings.Theme_ResetFor, name));
        DockPanel.SetDock(reset, Dock.Right);
        heading.Children.Add(reset);
        var title = UiKit.Text(name.ToUpper(CultureInfo.CurrentCulture), "Caption");
        title.FontWeight = FontWeights.SemiBold;
        title.VerticalAlignment = VerticalAlignment.Center;
        heading.Children.Add(title);
        panel.Children.Add(heading);
        var fonts = ThemeManager.InstalledFonts.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var role in ThemeFonts.Roles) panel.Children.Add(FontRowFor(role, fonts));
        return new NamedGroup(name) { Content = panel };
    }

    private FrameworkElement FontRowFor(ThemeFonts.Role role, IReadOnlyList<string> fonts)
    {
        var name = FontRoleName(role.Name);
        var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(44, 0, 0, 0) };
        text.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock
        {
            Text = Strings.ResourceManager.GetString("Theme_FontDesc_" + role.Name, LanguageManager.Culture) ?? "",
            Style = UiKit.Res<Style>("Caption"),
            TextWrapping = TextWrapping.Wrap,
        });
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
        text.Children.Add(note);
        row.Children.Add(text);

        var family = new ComboBox { Width = 210, IsEditable = true, IsTextSearchEnabled = true, ItemsSource = fonts, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetName(family, string.Format(CultureInfo.CurrentCulture, Strings.Theme_FontFamilyFor, name));
        var size = new TextBox { Width = 56, MaxLength = 5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), FlowDirection = FlowDirection.LeftToRight };
        AutomationProperties.SetName(size, string.Format(CultureInfo.CurrentCulture, Strings.Theme_FontSizeFor, name));
        var values = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { family, size } };
        Grid.SetColumn(values, 1);
        row.Children.Add(values);

        // A family chosen from the list, or typed and left; a size typed, once it is a number in range.
        family.SelectionChanged += (_, _) => { if (!_showing && family.SelectedItem is string chosen) SetFont(role, chosen, keepSize: true); };
        family.LostKeyboardFocus += (_, _) => { if (!_showing && !family.IsKeyboardFocusWithin) SetFont(role, family.Text, keepSize: true); };
        size.TextChanged += (_, _) =>
        {
            if (_showing || !double.TryParse(size.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var points)
                || points is < ThemeFonts.MinSize or > ThemeFonts.MaxSize) return;
            SetSize(role, points);
        };
        size.LostKeyboardFocus += (_, _) => ShowFont(role);

        var reset = UiKit.Button("GhostButton", Strings.Theme_Reset, (_, _) => { _theme.Fonts.Remove(role.Name); Refresh(preview: true); });
        AutomationProperties.SetName(reset, string.Format(CultureInfo.CurrentCulture, Strings.Theme_ResetFor, name));
        reset.Margin = new Thickness(6, 0, 0, 0);
        reset.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(reset, 2);
        row.Children.Add(reset);

        _fontRows[role.Name] = new FontRow(family, size, note);
        return row;
    }

    /// <summary>The name shown for a role's default family: the first in its list.</summary>
    private static string DefaultName(ThemeFonts.Role role) => role.DefaultFamily.Split(',')[0].Trim();

    private void SetFont(ThemeFonts.Role role, string? text, bool keepSize)
    {
        var current = _theme.Fonts.GetValueOrDefault(role.Name);
        var family = text?.Trim() is { Length: > 0 and <= ThemeFonts.MaxFamily } t && !string.Equals(t, DefaultName(role), StringComparison.OrdinalIgnoreCase) ? t : null;
        if (family == current?.Family) return;
        Store(role, family, keepSize ? current?.Size : null);
    }

    private void SetSize(ThemeFonts.Role role, double points)
    {
        var current = _theme.Fonts.GetValueOrDefault(role.Name);
        double? size = points == role.DefaultSize ? null : points;
        if (size == current?.Size) return;
        Store(role, current?.Family, size, writeSize: false);
    }

    private void Store(ThemeFonts.Role role, string? family, double? size, bool writeSize = true)
    {
        if (family is null && size is null) _theme.Fonts.Remove(role.Name);
        else _theme.Fonts[role.Name] = new ThemeFont(family, size);
        ShowFont(role, writeSize);
        ThemeManager.Preview(_theme);
    }

    /// <summary>A role's family, size and note as the theme stands.</summary>
    private void ShowFont(ThemeFonts.Role role, bool writeSize = true)
    {
        var row = _fontRows[role.Name];
        var font = _theme.Fonts.GetValueOrDefault(role.Name);
        _showing = true;
        try
        {
            if (!row.Family.IsKeyboardFocusWithin) row.Family.Text = font?.Family ?? DefaultName(role);
            if (writeSize && !row.Size.IsKeyboardFocusWithin)
                row.Size.Text = (font?.Size ?? role.DefaultSize).ToString("0.#", CultureInfo.CurrentCulture);
        }
        finally
        {
            _showing = false;
        }
        var missing = font?.Family is { } f && !ThemeManager.IsInstalled(f);
        row.Note.Visibility = missing ? Visibility.Visible : Visibility.Collapsed;
        row.Note.Text = missing ? string.Format(CultureInfo.CurrentCulture, Strings.Theme_FontMissing, LanguageManager.Data(font!.Family!)) : "";
    }

    /// <summary>A role's name in plain words, from Theme_FontName_&lt;role&gt;.</summary>
    public static string FontRoleName(string role) => Strings.ResourceManager.GetString("Theme_FontName_" + role, LanguageManager.Culture) ?? role;

    /// <summary>The pairs below WCAG AA, read out as they change.</summary>
    private FrameworkElement ContrastSection()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 8) };
        var title = UiKit.Text(Strings.Theme_Contrast.ToUpper(CultureInfo.CurrentCulture), "Caption");
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(2, 0, 0, 6);
        panel.Children.Add(title);
        panel.Children.Add(new TextBlock { Text = Strings.Theme_ContrastNote, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 6) });
        AutomationProperties.SetLiveSetting(_contrast, AutomationLiveSetting.Polite);
        panel.Children.Add(_contrast);
        return new NamedGroup(Strings.Theme_Contrast) { Content = panel };
    }

    private void Set(string key, string hex, bool writeValue = true)
    {
        // A colour the same as the base's is left to the base, so the theme sets only what differs.
        if (string.Equals(hex, _base.GetValueOrDefault(key), StringComparison.Ordinal)) _theme.Colours.Remove(key);
        else _theme.Colours[key] = hex;
        Refresh(preview: true, writeValues: writeValue);
    }

    private void Reset(IEnumerable<string> keys)
    {
        foreach (var key in keys) _theme.Colours.Remove(key);
        Refresh(preview: true);
    }

    /// <summary>The swatches, values and contrast marks as the theme stands, and the theme across vocabula.</summary>
    private void Refresh(bool preview, bool writeValues = true)
    {
        _showing = true;
        try
        {
            foreach (var (key, row) in _rows)
            {
                row.Swatch.Background = ThemeManager.ToColour(Colour(key)) is { } c ? new SolidColorBrush(c) : Brushes.Transparent;
                if (writeValues && !row.Value.IsKeyboardFocusWithin) row.Value.Text = Colour(key);
            }
        }
        finally
        {
            _showing = false;
        }
        foreach (var role in ThemeFonts.Roles)
            if (_fontRows.ContainsKey(role.Name)) ShowFont(role);
        ShowContrast();
        if (preview) ThemeManager.Preview(_theme);
    }

    private void ShowContrast()
    {
        var colours = ThemeManager.FullColours(_theme);
        var failures = ThemeContrast.Failures(colours);
        _contrast.Children.Clear();
        if (failures.Count == 0)
            _contrast.Children.Add(new TextBlock { Text = Strings.Theme_ContrastFine, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 0) });
        // Each pair in words; the ratio only in the help text screen readers give the value box.
        var lines = new Dictionary<string, List<(string Sentence, string Ratio)>>(StringComparer.Ordinal);
        foreach (var (fore, back, least, ratio) in failures)
        {
            var sentence = string.Format(CultureInfo.CurrentCulture, Strings.Theme_NotEnough, KeyName(fore), KeyName(back));
            var measured = string.Format(CultureInfo.CurrentCulture, Strings.Theme_ContrastLow, KeyName(fore), KeyName(back),
                ratio.ToString("0.0", CultureInfo.CurrentCulture), least.ToString("0.0", CultureInfo.CurrentCulture));
            var text = new TextBlock { Text = sentence, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 2) };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            _contrast.Children.Add(text);
            foreach (var key in new[] { fore, back })
            {
                if (!lines.TryGetValue(key, out var list)) lines[key] = list = [];
                list.Add((sentence, measured));
            }
        }
        foreach (var (key, row) in _rows)
        {
            var mine = lines.GetValueOrDefault(key);
            var marked = mine is { Count: > 0 };
            row.Flag.Visibility = marked ? Visibility.Visible : Visibility.Collapsed;
            row.FlagText.Visibility = marked ? Visibility.Visible : Visibility.Collapsed;
            row.FlagText.Text = marked ? string.Join(Environment.NewLine, mine!.Select(m => m.Sentence)) : "";
            AutomationProperties.SetHelpText(row.Value, marked ? string.Join(" ", mine!.Select(m => m.Ratio)) : "");
            ShowShades(key, row, marked ? colours : null);
        }
    }

    /// <summary>
    /// The shades offered for a flagged colour (decision 15 on #21): the nearest darker and lighter shade that passes
    /// against every colour it is paired with, each a button that uses it; or, when none passes, a note to change a
    /// partner instead.
    /// </summary>
    private void ShowShades(string key, Row row, IReadOnlyDictionary<string, string>? colours)
    {
        row.Shades.Children.Clear();
        row.Shades.Visibility = colours is null ? Visibility.Collapsed : Visibility.Visible;
        if (colours is null) return;
        var (darker, lighter) = ThemeContrast.Shades(colours, key);
        if (darker is null && lighter is null)
        {
            var none = new TextBlock { Text = Strings.Theme_NoShade, TextWrapping = TextWrapping.Wrap };
            none.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            row.Shades.Children.Add(none);
            return;
        }
        var label = new TextBlock { Text = Strings.Theme_Try, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        row.Shades.Children.Add(label);
        foreach (var (hex, text, spoken) in new[] { (darker, Strings.Theme_TryDarker, Strings.Theme_UseDarkerFor), (lighter, Strings.Theme_TryLighter, Strings.Theme_UseLighterFor) })
        {
            if (hex is null || ThemeManager.ToColour(hex) is not { } colour) continue;
            // The swatch is drawn in the shade itself, not the theme's colours.
            var swatch = new Border { Width = 16, Height = 14, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), Background = new SolidColorBrush(colour), VerticalAlignment = VerticalAlignment.Center };
            swatch.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");
            var words = new TextBlock { Text = string.Format(CultureInfo.CurrentCulture, text, hex), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var use = new Button { Style = UiKit.Res<Style>("GhostButton"), Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { swatch, words } }, Margin = new Thickness(0, 0, 6, 0) };
            AutomationProperties.SetName(use, string.Format(CultureInfo.CurrentCulture, spoken, hex, KeyName(key)));
            var chosen = hex;
            use.Click += (_, _) =>
            {
                Set(key, chosen);
                // The button goes as the flags are shown again, so the focus moves to the colour's value.
                row.Value.Focus();
            };
            row.Shades.Children.Add(use);
        }
    }

    /// <summary>Windows' colour dialog on the colour in use; a see-through colour keeps its transparency.</summary>
    private void Pick(string key)
    {
        var current = ThemeManager.ToColour(Colour(key)) ?? Colors.Black;
        if (ChooseColour(this, current) is not { } chosen) return;
        Set(key, ThemeManager.Hex(Color.FromArgb(current.A, chosen.R, chosen.G, chosen.B)));
    }

    private void Save()
    {
        var name = _name.Text.Trim();
        if (name.Length is 0 or > ThemeFile.MaxName)
        {
            _problem.Text = string.Format(CultureInfo.CurrentCulture, Strings.Theme_NameInvalid, ThemeFile.MaxName);
            _name.Focus();
            return;
        }
        if (ThemeManager.Store.List().Any(t => t.Id != _theme.Id && string.Equals(t.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            _problem.Text = string.Format(CultureInfo.CurrentCulture, Strings.Theme_NameTaken, LanguageManager.Data(name));
            _name.Focus();
            return;
        }
        _theme.Name = name;
        try
        {
            _saved(_theme);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageDialog.Show(this, string.Format(CultureInfo.CurrentCulture, Strings.Theme_SaveFailed, ex.Message), Title, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            return;
        }
        DialogResult = true;
    }

    public static string GroupName(ThemeGroup group) => group switch
    {
        ThemeGroup.Brand => Strings.Theme_Group_Brand,
        ThemeGroup.TopBar => Strings.Theme_Group_TopBar,
        ThemeGroup.Text => Strings.Theme_Group_Text,
        ThemeGroup.Backgrounds => Strings.Theme_Group_Backgrounds,
        ThemeGroup.Highlighting => Strings.Theme_Group_Highlighting,
        _ => Strings.Theme_Group_Warnings,
    };

    /// <summary>A colour's name in plain words, from Theme_Key_&lt;key&gt;.</summary>
    public static string KeyName(string key) => Strings.ResourceManager.GetString("Theme_Key_" + key, LanguageManager.Culture) ?? key;

    private static string KeyDescription(string key) => Strings.ResourceManager.GetString("Theme_Desc_" + key, LanguageManager.Culture) ?? "";

    // ---- Windows' colour dialog (comdlg32), which needs no package ----

    [StructLayout(LayoutKind.Sequential)]
    private struct ChooseColorData
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public int rgbResult;
        public IntPtr lpCustColors;
        public int Flags;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public IntPtr lpTemplateName;
    }

    private const int CcRgbInit = 0x1, CcFullOpen = 0x2;

    [DllImport("comdlg32.dll", EntryPoint = "ChooseColorW")]
    private static extern bool ChooseColorNative(ref ChooseColorData data);

    /// <summary>The dialog's sixteen custom colours, kept while vocabula runs.</summary>
    private static readonly int[] CustomColours = Enumerable.Repeat(0xFFFFFF, 16).ToArray();

    private static Color? ChooseColour(Window owner, Color current)
    {
        var custom = Marshal.AllocHGlobal(sizeof(int) * 16);
        try
        {
            Marshal.Copy(CustomColours, 0, custom, 16);
            var data = new ChooseColorData
            {
                lStructSize = Marshal.SizeOf<ChooseColorData>(),
                hwndOwner = new WindowInteropHelper(owner).Handle,
                rgbResult = current.R | current.G << 8 | current.B << 16,
                lpCustColors = custom,
                Flags = CcRgbInit | CcFullOpen,
            };
            if (!ChooseColorNative(ref data)) return null;
            Marshal.Copy(custom, CustomColours, 0, 16);
            return Color.FromRgb((byte)(data.rgbResult & 0xFF), (byte)(data.rgbResult >> 8 & 0xFF), (byte)(data.rgbResult >> 16 & 0xFF));
        }
        finally
        {
            Marshal.FreeHGlobal(custom);
        }
    }
}
