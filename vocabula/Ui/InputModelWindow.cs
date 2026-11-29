using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Vocabula.Core;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ui;

/// <summary>
/// An input model (#65, TDD 9.13): its name and description, and for each field the definition places on the entry,
/// each language or each term, whether new entries start with it, the value they start with, whether it must be filled
/// in and whether it is read-only.  Saving writes it in the termbase in the form Trados Studio reads, so the same model
/// can be chosen in Studio's termbase viewer.
/// </summary>
public sealed class InputModelWindow : Window
{
    private readonly OpenTermbase _open;
    private readonly TermbaseInputModel? _editing;
    private readonly Action<long?, string> _done;
    private TermbaseDefinition Def => _open.Termbase.Definition;

    private readonly TextBox _name = new() { MinWidth = 260, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _description = new() { MinWidth = 420, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button _save;
    private readonly List<Row> _rows = [];

    /// <summary>One field at one place: its controls.</summary>
    private sealed record Row(string Field, DefinitionUsage.Place Place, FieldDefinition? Definition, bool Mandatory,
        CheckBox Include, FrameworkElement Value, Func<string> Read, CheckBox Required, CheckBox ReadOnly);

    public InputModelWindow(OpenTermbase open, TermbaseInputModel? editing, Action<long?, string> done)
    {
        _open = open;
        _editing = editing;
        _done = done;
        Title = string.Format(CultureInfo.CurrentCulture, Strings.InputModel_Title, LanguageManager.Data(open.Summary.Name));
        Width = 860;
        Height = 640;
        MinWidth = 600;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        FontFamily = UiKit.Res<FontFamily>("UiFont");
        FontSize = 13;
        this.Themed(BackgroundProperty, "Surface");
        this.Themed(ForegroundProperty, "Ink");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        _save = UiKit.Button("PrimaryButton", Strings.InputModel_Save, (_, _) => Save(), icon: "Check");
        _save.MinWidth = 120;
        _save.IsDefault = true;
        var cancel = UiKit.Button("SecondaryButton", Strings.InputModel_Cancel, (_, _) => Close());
        cancel.IsCancel = true;
        cancel.MinWidth = 90;
        cancel.Margin = new Thickness(8, 0, 0, 0);

        var head = new StackPanel();
        var heading = UiKit.Text(editing is null ? Strings.InputModel_HeadingNew : Strings.InputModel_HeadingEdit, "H3");
        heading.Margin = new Thickness(0, 0, 0, 4);
        head.Children.Add(heading);
        head.Children.Add(new TextBlock { Text = Strings.InputModel_Caption, Style = UiKit.Res<Style>("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        head.Children.Add(Labelled(Strings.InputModel_Name, _name));
        head.Children.Add(Labelled(Strings.InputModel_Description, _description));

        var body = new StackPanel();
        foreach (var (level, place, label) in new[]
        {
            (Def.Structure, DefinitionUsage.Place.Entry, Strings.Def_EntryLevel),
            (Def.IndexLevel, DefinitionUsage.Place.Language, Strings.Def_LanguageLevel),
            (Def.TermLevel, DefinitionUsage.Place.Term, Strings.Def_TermLevel),
        })
            body.Children.Add(Level(level, place, label));
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        body.Children.Add(_hint);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(_save, Dock.Right);
        footer.Children.Add(cancel);
        footer.Children.Add(_save);
        if (editing is not null && editing.Id > 0)
        {
            var delete = UiKit.Button("GhostButton", Strings.InputModel_Delete, (_, _) => Delete(), icon: "Trash");
            DockPanel.SetDock(delete, Dock.Left);
            footer.Children.Add(delete);
        }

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
        HelpWindow.Prepare(this, () => HelpTopics.InputModels);

        _name.Text = editing?.Name ?? "";
        _description.Text = editing?.Description ?? "";
        _name.TextChanged += (_, _) => Changed();
        Changed();
        Loaded += (_, _) => (_name.Text.Length == 0 ? _name : _rows.FirstOrDefault()?.Include ?? (Control)_name).Focus();
    }

    private static StackPanel Labelled(string label, Control box)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(new TextBlock { Text = label, Style = UiKit.Res<Style>("Caption"), Margin = new Thickness(2, 0, 0, 4) });
        AutomationProperties.SetName(box, label);
        panel.Children.Add(box);
        return panel;
    }

    /// <summary>A level's fields under its heading, as a named group for screen readers.</summary>
    private FrameworkElement Level(StructureNode? level, DefinitionUsage.Place place, string label)
    {
        var group = new StackPanel { Margin = new Thickness(0, 6, 0, 10) };
        AutomationProperties.SetName(group, label);
        var title = UiKit.Text(label.ToUpper(CultureInfo.CurrentCulture), "Caption");
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(2, 0, 0, 6);
        group.Children.Add(title);
        var nodes = level is null ? [] : EntryValidator.FieldsAt(level).ToList();
        if (nodes.Count == 0)
        {
            var none = new TextBlock { Text = Strings.InputModel_NoFields, Margin = new Thickness(2, 0, 0, 0) };
            none.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            group.Children.Add(none);
            return group;
        }
        var box = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 8, 14, 8) };
        box.SetResourceReference(Border.BackgroundProperty, "BrandSoft");
        var grid = new Grid();
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), new GridLength(1.4, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        foreach (var node in nodes) AddRow(grid, node, place);
        box.Child = grid;
        group.Children.Add(box);
        return group;
    }

    private void AddRow(Grid grid, StructureNode node, DefinitionUsage.Place place)
    {
        var fd = Def.Field(node.Name);
        var existing = _editing?.Field(node.Name, place);
        var r = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var include = new CheckBox { Content = node.Name, IsChecked = existing is not null, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4) };
        AutomationProperties.SetName(include, string.Format(CultureInfo.CurrentCulture, Strings.InputModel_IncludeName, node.Name));
        var (value, read) = ValueControl(fd, existing?.Value ?? "", node.Name);
        value.Margin = new Thickness(0, 4, 12, 4);
        value.VerticalAlignment = VerticalAlignment.Center;
        // The definition's mandatory fields are required whatever the model says.
        var required = new CheckBox { Content = Strings.InputModel_Required, IsChecked = node.Mandatory || existing?.Required == true, IsEnabled = !node.Mandatory, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4) };
        AutomationProperties.SetName(required, string.Format(CultureInfo.CurrentCulture, Strings.InputModel_RequiredName, node.Name));
        if (node.Mandatory)
        {
            required.ToolTip = Strings.InputModel_RequiredByDefinition;
            ToolTipService.SetShowOnDisabled(required, true);
            AutomationProperties.SetHelpText(required, Strings.InputModel_RequiredByDefinition);
        }
        var readOnly = new CheckBox { Content = Strings.InputModel_ReadOnly, IsChecked = existing?.ReadOnly == true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4), ToolTip = Strings.InputModel_ReadOnlyTip };
        AutomationProperties.SetName(readOnly, string.Format(CultureInfo.CurrentCulture, Strings.InputModel_ReadOnlyName, node.Name));
        AutomationProperties.SetHelpText(readOnly, Strings.InputModel_ReadOnlyTip);

        var row = new Row(node.Name, place, fd, node.Mandatory, include, value, read, required, readOnly);
        _rows.Add(row);
        void Enable()
        {
            var on = include.IsChecked == true;
            value.IsEnabled = on && fd?.Type != FieldType.Multimedia;
            required.IsEnabled = on && !node.Mandatory;
            readOnly.IsEnabled = on;
            Changed();
        }
        include.Checked += (_, _) => Enable();
        include.Unchecked += (_, _) => Enable();
        Enable();

        foreach (var (control, column) in new (FrameworkElement, int)[] { (include, 0), (value, 1), (required, 2), (readOnly, 3) })
        {
            Grid.SetRow(control, r);
            Grid.SetColumn(control, column);
            grid.Children.Add(control);
        }
    }

    /// <summary>The control for a field's starting value, by its type, and how to read it back as stored.</summary>
    private (FrameworkElement Control, Func<string> Read) ValueControl(FieldDefinition? fd, string value, string name)
    {
        var label = string.Format(CultureInfo.CurrentCulture, Strings.InputModel_ValueName, name);
        switch (fd?.Type)
        {
            case FieldType.Picklist:
            {
                // None first: the field starts empty (MultiTerm and Studio then start a picklist on its first value).
                var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 160 };
                combo.Items.Add(new ComboBoxItem { Content = Strings.InputModel_NoValue, Tag = "" });
                foreach (var v in fd.Picklist) combo.Items.Add(new ComboBoxItem { Content = v, Tag = v });
                combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == value) ?? combo.Items[0];
                AutomationProperties.SetName(combo, label);
                return (combo, () => (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? "");
            }
            case FieldType.Boolean:
            {
                var check = new CheckBox { IsChecked = FieldValues.IsTrue(value), Content = Strings.Ed_Yes };
                AutomationProperties.SetName(check, label);
                return (check, () => check.IsChecked == true ? FieldValues.BooleanTrue : "");
            }
            case FieldType.Date:
            {
                var picker = new DatePicker { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 160, Language = System.Windows.Markup.XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag) };
                if (FieldValues.TryParseDate(value, out var d)) picker.SelectedDate = d;
                AutomationProperties.SetName(picker, label);
                // A date not changed keeps its text, as in the editor.
                return (picker, () => picker.SelectedDate is { } s ? FieldValues.TryParseDate(value, out var was) && was.Date == s.Date ? value : FieldValues.FormatDate(s) : "");
            }
            default:
            {
                var box = new TextBox { Text = value, HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 160 };
                AutomationProperties.SetName(box, label);
                return (box, () => box.Text.Trim());
            }
        }
    }

    /// <summary>The fields chosen, as the model will hold them.</summary>
    private List<InputModelField> Fields() =>
        _rows.Where(r => r.Include.IsChecked == true)
            .Select(r => new InputModelField(r.Field, r.Place, r.Read(), Required: r.Required.IsChecked == true && !r.Mandatory, ReadOnly: r.ReadOnly.IsChecked == true))
            .ToList();

    private void Changed()
    {
        var hasFields = _rows.Any(r => r.Include.IsChecked == true);
        _save.IsEnabled = hasFields && _name.Text.Trim().Length > 0;
        _hint.Text = _rows.Count == 0 ? Strings.InputModel_NoFieldsAtAll : hasFields ? "" : Strings.InputModel_ChooseField;
        _hint.Visibility = _hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Save()
    {
        var fields = Fields();
        if (fields.Count == 0 || _name.Text.Trim().Length == 0) return;
        try
        {
            var name = _name.Text.Trim();
            var id = _open.Termbase.SaveInputModel(_editing is { Id: > 0 } e ? e.Id : null, name, _description.Text.Trim(), fields);
            Log.Info($"Saved input model {id} ({fields.Count} fields) in {System.IO.Path.GetFileName(_open.Path)}.");
            _done(id, name);
            Close();
        }
        catch (TermbaseException ex)
        {
            MessageDialog.Show(this, LibraryText.Describe(ex), Strings.App_Name, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            _name.Focus();
            _name.SelectAll();
        }
    }

    private void Delete()
    {
        if (_editing is null) return;
        var question = string.Format(CultureInfo.CurrentCulture, Strings.InputModel_DeleteQuestion, LanguageManager.Data(_editing.Name));
        if (MessageDialog.Show(this, question, Strings.App_Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _open.Termbase.DeleteInputModel(_editing.Id);
        Log.Info($"Deleted input model {_editing.Id} in {System.IO.Path.GetFileName(_open.Path)}.");
        _done(null, _editing.Name);
        Close();
    }
}
