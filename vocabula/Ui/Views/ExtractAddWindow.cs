using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Vocabula.Ai.Extraction;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Ui.Views;

/// <summary>
/// Add accepted to termbase (#16): how many accepted candidates become entries, and which of the termbase's fields get
/// the context sentence (a term-level text field), the draft definition (an entry- or language-level text field) and a
/// status (a term-level field, with a value from its picklist or typed).  The choices are kept for next time.
/// </summary>
public sealed class ExtractAddWindow : Window
{
    private readonly ExtractionSession _session;
    private readonly ComboBox _context = new();
    private readonly ComboBox _definition = new();
    private readonly ComboBox _status = new();
    private readonly ComboBox _statusValue = new() { IsEditable = true };
    private readonly TermbaseDefinition _def;

    public ExtractAddWindow(OpenTermbase open, ExtractionSession session)
    {
        _session = session;
        _def = open.Termbase.Definition;
        Title = Strings.Ex_AddTitle;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Themed(BackgroundProperty, "Surface");
        ThemeManager.ApplyTitleBar(this);
        LanguageManager.Prepare(this);

        var accepted = session.Rows.Where(r => r.State == ReviewState.Accepted).ToList();
        var known = accepted.Count(r => r.KnownOnly);
        var page = new StackPanel { Margin = new Thickness(20) };
        page.Children.Add(new TextBlock
        {
            Text = string.Format(CultureInfo.CurrentCulture, Strings.Ex_AddIntro, accepted.Count - known, LanguageManager.Data(open.Summary.Name), known),
            TextWrapping = TextWrapping.Wrap,
        }.Themed(TextBlock.ForegroundProperty, "Ink"));

        var termFields = Fields(_def.TermLevel);
        var entryFields = Fields(_def.Structure).Concat(Fields(_def.IndexLevel)).Distinct().ToList();
        var options = session.Options;
        Row(page, Strings.Ex_AddContextField, _context, TextFields(termFields), options.ContextField);
        Row(page, Strings.Ex_AddDefinitionField, _definition, TextFields(entryFields), options.DefinitionField);
        Row(page, Strings.Ex_AddStatusField, _status, termFields.Where(f => f.Type is FieldType.Text or FieldType.Picklist).ToList(), options.StatusField);
        page.Children.Add(Label(Strings.Ex_AddStatusValue));
        AutomationProperties.SetName(_statusValue, Strings.Ex_AddStatusValue);
        page.Children.Add(_statusValue);
        _status.SelectionChanged += (_, _) => FillValues(null);
        FillValues(options.StatusValue);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var add = UiKit.Button("PrimaryButton", Strings.Ex_AddButton, (_, _) => { Keep(); DialogResult = true; });
        add.IsDefault = true;
        add.IsEnabled = accepted.Count > known;
        var cancel = UiKit.Button("SecondaryButton", Strings.Ed_Cancel, (_, _) => DialogResult = false);
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(add);
        buttons.Children.Add(cancel);
        page.Children.Add(buttons);
        Content = page;
    }

    private List<FieldDefinition> Fields(StructureNode? level) =>
        level?.Children.Where(c => c.Level == StructureLevel.Field)
            .Select(c => _def.Fields.FirstOrDefault(f => f.Name == c.Name)).OfType<FieldDefinition>().ToList() ?? [];

    private static List<FieldDefinition> TextFields(IEnumerable<FieldDefinition> fields) => fields.Where(f => f.Type == FieldType.Text).ToList();

    private static TextBlock Label(string text) =>
        new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4) }.Themed(TextBlock.ForegroundProperty, "Ink");

    private static void Row(StackPanel page, string label, ComboBox box, IReadOnlyList<FieldDefinition> fields, string chosen)
    {
        page.Children.Add(Label(label));
        box.Items.Add(new ComboBoxItem { Content = Strings.Ex_FieldNone, Tag = "" });
        foreach (var f in fields) box.Items.Add(new ComboBoxItem { Content = f.Name, Tag = f.Name });
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == chosen) ?? box.Items[0];
        AutomationProperties.SetName(box, label);
        page.Children.Add(box);
    }

    private static string Chosen(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    /// <summary>The status values: the chosen field's picklist, or what was typed.</summary>
    private void FillValues(string? value)
    {
        var typed = value ?? _statusValue.Text;
        _statusValue.Items.Clear();
        var field = _def.Fields.FirstOrDefault(f => f.Name == Chosen(_status));
        foreach (var v in field?.Picklist ?? []) _statusValue.Items.Add(v);
        _statusValue.IsEnabled = field is not null;
        _statusValue.Text = field?.Type == FieldType.Picklist && field.Picklist.Count > 0 && !field.Picklist.Contains(typed) ? field.Picklist[0] : typed;
    }

    private void Keep()
    {
        var options = _session.Options;
        options.ContextField = Chosen(_context);
        options.DefinitionField = Chosen(_definition);
        options.StatusField = Chosen(_status);
        options.StatusValue = SourceFiles.Clean(_statusValue.Text);
    }
}
