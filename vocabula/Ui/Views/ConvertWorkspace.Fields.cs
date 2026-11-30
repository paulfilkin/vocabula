using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Vocabula.Resources;
using Vocabula.Terminology.Exchange;

namespace Vocabula.Ui.Views;

/// <summary>
/// The field list in the Output panel (#83, TDD 4.6): a line saying what it holds, Fields… to edit it, and the files read
/// when the list of files changes, what is new in them added to it.  The list is kept with the choices and presets.
/// </summary>
public sealed partial class ConvertWorkspace
{
    private readonly TextBlock _fieldsState = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) };
    private FieldList _fieldList = new();
    private CancellationTokenSource? _surveying;
    private bool _surveyPartial;

    private FrameworkElement FieldsSection()
    {
        var section = new StackPanel();
        section.Children.Add(Heading(Strings.Cnv_Fields, 12));
        section.Children.Add(Note(Strings.Cnv_FieldsHint));
        AutomationProperties.SetLiveSetting(_fieldsState, AutomationLiveSetting.Polite);
        section.Children.Add(_fieldsState);
        var edit = UiKit.Button("SecondaryButton", Strings.Cnv_FieldsButton, (_, _) => EditFields(), icon: "Edit");
        edit.HorizontalAlignment = HorizontalAlignment.Left;
        section.Children.Add(edit);
        return section;
    }

    /// <summary>The Fields window on the list; OK keeps its changes.</summary>
    private void EditFields()
    {
        var window = new ConvertFieldsWindow(_fieldList) { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() != true) return;
        _fieldList = window.Result;
        FieldsChanged();
    }

    private void FieldsChanged()
    {
        _settings.Convert.Current = Choices();
        _settings.Save();
        ShowFieldsState();
    }

    private void ShowFieldsState()
    {
        var languages = _fieldList.Rows.Count(r => r.Kind == FieldKind.Language);
        var fields = _fieldList.Rows.Count - languages;
        var ignored = _fieldList.Rows.Count(r => r.Ignore);
        _fieldsState.Text = _fieldList.IsEmpty ? Strings.Cnv_FieldsEmpty
            : string.Format(CultureInfo.CurrentCulture, Strings.Cnv_FieldsSummary, languages, fields, ignored)
              + (_surveyPartial ? " " + string.Format(CultureInfo.CurrentCulture, Strings.Cnv_FieldsPartial, Converter.SurveyLimit.ToString("N0", CultureInfo.CurrentCulture)) : "");
    }

    /// <summary>The files changed: read them, a moment later, in the background, and add what is new in them to the list.</summary>
    private async void SurveyFiles() => await SurveyAsync();

    private async Task SurveyAsync()
    {
        _surveying?.Cancel();
        var cancel = _surveying = new CancellationTokenSource();
        var files = Files;
        if (files.Count == 0) { _surveyPartial = false; ShowFieldsState(); return; }
        _fieldsState.Text = Strings.Cnv_FieldsReading;
        try
        {
            await Task.Delay(300, cancel.Token);
            var work = Path.Combine(Path.GetTempPath(), "Vocabula", "Convert");
            var options = new ConvertOptions { Fields = _fieldList.Copy(), Sheet = new SheetOptions(Separator: _settings.Convert.Current.SheetSeparator) };
            var survey = await Task.Run(() => Converter.Survey(files, work, cancel.Token, options), cancel.Token);
            if (cancel.IsCancellationRequested) return;
            _surveyPartial = survey.Partial;
            if (_fieldList.AddFound(survey) > 0) FieldsChanged();
            else ShowFieldsState();
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>--convert-fields: the files added and read, and the Fields window on the list, for check pictures (#83).</summary>
    internal async Task<ConvertFieldsWindow> FieldsForCheck(IEnumerable<string> files)
    {
        Add(files);
        await SurveyAsync();
        return new ConvertFieldsWindow(_fieldList) { Owner = Window.GetWindow(this) };
    }
}
