using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Vocabula.Ai;
using Vocabula.Ai.Extraction;
using Vocabula.Resources;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Languages;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Extract workspace's Sources panel (#16, #29): three numbered steps, each folding to a one-line summary and
/// remembered open or folded: 1 the sources chosen, each with its kind and languages, and Add sources… (the
/// <see cref="ExtractSourcesWindow"/>, with Trados Studio projects, Trados Cloud projects (#72) and files); 2 the
/// languages and the termbase; 3 the run options, in two groups (candidates and the AI model).  Below them, never
/// scrolled away, the estimate, Run and the progress with the cost so far.
/// </summary>
public sealed partial class ExtractSourcesPanel : ContentControl
{
    private readonly ExtractWorkspace _workspace;
    private readonly OpenTermbases _termbases;

    /// <summary>Opens Settings on a page ("Assistant", "TradosCloud").</summary>
    private readonly Action<string> _openSettings;
    private readonly Expander _sourcesStep, _languagesStep, _optionsStep;
    private readonly TextBlock _sourcesSummary = Summary(), _languagesSummary = Summary(), _optionsSummary = Summary();
    private ExtractionSession Session => _workspace.Session;
    private ExtractOptions Options => _workspace.Session.Options;

    private readonly StackPanel _sources = new();
    private readonly Button _addSources;
    private readonly ComboBox _source = new();
    private readonly ComboBox _target = new();
    private readonly ComboBox _termbase = new();
    // With no termbase chosen: why one is needed, and Open or New termbase.
    private readonly Border _noTermbase = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 6, 0, 0) };
    // The person chose None themselves, so the Termbases workspace's termbase isn't put back.
    private bool _noneChosen;
    private readonly TextBox _minFrequency = new() { Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _maxWords = new() { Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ComboBox _segments = new();
    private readonly CheckBox _modelCandidates = new() { Content = Strings.Ex_ModelCandidates };
    private readonly CheckBox _modelTargets = new() { Content = Strings.Ex_ModelTargets };
    private readonly CheckBox _modelBaseForms = new() { Content = Strings.Ex_ModelBaseForms };
    private readonly TextBox _modelSegments = new() { Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _modelTerms = new() { Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _modelOptions = new();
    private readonly Border _noModel;
    private readonly TextBlock _estimate = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _projectName = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _projectNote = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
    // Stop words (#47): the source language's list in a line, and the AI model run on the current list.
    private readonly TextBlock _stopWords = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _runModel;
    private readonly ExtractProgressCard _card;
    private readonly Button _run;
    private List<StudioProjectInfo> _allProjects = [];
    private bool _quiet;

    /// <summary>The person chose a single-language run; until then a bilingual source's first target is taken.</summary>
    private bool _singleChosen;

    public ExtractSourcesPanel(ExtractWorkspace workspace, OpenTermbases termbases, Action<string> openSettings)
    {
        _workspace = workspace;
        _termbases = termbases;
        _openSettings = openSettings;
        Focusable = false;
        var page = new StackPanel { Margin = new Thickness(14, 10, 14, 14) };

        // The extraction (#49): its name, New, Open and Save as, and what opening it found.
        var newExtraction = UiKit.IconButton("Plus", Strings.Exn_New, (_, _) => _workspace.NewExtraction());
        var openExtraction = UiKit.IconButton("Open", Strings.Exn_Open, async (s, _) => await _workspace.ChooseExtraction(s as UIElement));
        var saveExtraction = UiKit.IconButton("Upload", Strings.Exn_SaveAs, async (_, _) => await _workspace.SaveAs());
        Shortcuts.Show(newExtraction, "Extract.New", Strings.Exn_New);
        Shortcuts.Show(openExtraction, "Extract.Open", Strings.Exn_Open);
        Shortcuts.Show(saveExtraction, "Extract.SaveAs", Strings.Exn_SaveAs);
        var projectButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { newExtraction, openExtraction, saveExtraction } };
        DockPanel.SetDock(projectButtons, Dock.Right);
        _projectName.Themed(TextBlock.ForegroundProperty, "Ink");
        page.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 6), Children = { projectButtons, _projectName } });
        _projectNote.Themed(TextBlock.ForegroundProperty, "Warning");
        page.Children.Add(_projectNote);

        // 1 Sources: those chosen, and Add sources… for more.
        var sources = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        sources.Children.Add(_sources);
        _addSources = UiKit.Button("SecondaryButton", Strings.Ex_AddSources, (_, _) => ShowAddWindow(), icon: "Plus");
        _addSources.HorizontalAlignment = HorizontalAlignment.Left;
        _addSources.Margin = new Thickness(0, 6, 0, 0);
        sources.Children.Add(_addSources);
        _sourcesStep = Step(1, Strings.Ex_Sources, sources, _sourcesSummary, Options.SourcesOpen, open => Options.SourcesOpen = open, 0);
        page.Children.Add(_sourcesStep);

        // 2 Languages and termbase.
        var languages = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
        languages.Children.Add(Heading(Strings.Ex_SourceLanguage, 4));
        AutomationProperties.SetName(_source, Strings.Ex_SourceLanguage);
        _source.SelectionChanged += (_, _) => { if (!_quiet) LanguagesChanged(); };
        languages.Children.Add(_source);
        languages.Children.Add(Heading(Strings.Ex_TargetLanguage, 10));
        AutomationProperties.SetName(_target, Strings.Ex_TargetLanguage);
        _target.SelectionChanged += (_, _) => { if (!_quiet) LanguagesChanged(); };
        languages.Children.Add(_target);
        languages.Children.Add(Heading(Strings.Ex_Termbase, 10));
        AutomationProperties.SetName(_termbase, Strings.Ex_Termbase);
        _termbase.SelectionChanged += (_, _) =>
        {
            if (_quiet) return;
            _noneChosen = ChosenTermbase is null;
            TermbaseChanged();
        };
        languages.Children.Add(_termbase);
        languages.Children.Add(Note(Strings.Ex_TermbaseHint));
        var prompt = new StackPanel();
        prompt.Children.Add(new TextBlock { Text = Strings.Ex_NoTermbasePrompt, TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Ink"));
        var openOne = UiKit.Button("SecondaryButton", Strings.Ex_OpenTermbase, async (_, _) => await OpenOne(), icon: "Open");
        var newOne = UiKit.Button("SecondaryButton", Strings.Ex_NewTermbase, (_, _) => NewOne(), icon: "Plus");
        openOne.Margin = new Thickness(0, 8, 8, 0);
        newOne.Margin = new Thickness(0, 8, 0, 0);
        prompt.Children.Add(new WrapPanel { Children = { openOne, newOne } });
        _noTermbase.Child = prompt;
        _noTermbase.SetResourceReference(Border.BackgroundProperty, "BrandSoft");
        AutomationProperties.SetName(_noTermbase, Strings.Ex_NoTermbasePrompt);
        languages.Children.Add(_noTermbase);
        _languagesStep = Step(2, Strings.Ex_StepLanguages, languages, _languagesSummary, Options.LanguagesOpen, open => Options.LanguagesOpen = open, 12);
        page.Children.Add(_languagesStep);

        // 3 Options: what makes a candidate, then what the AI model does.
        var options = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
        options.Children.Add(Group(Strings.Ex_Candidates, 4));
        options.Children.Add(Heading(Strings.Ex_MinFrequency, 6));
        options.Children.Add(_minFrequency);
        options.Children.Add(Heading(Strings.Ex_MaxWords, 8));
        options.Children.Add(_maxWords);
        options.Children.Add(Heading(Strings.Ex_StopWords, 8));
        var editStop = UiKit.Button("GhostButton", Strings.Ex_StopWordsEdit, (_, _) => _workspace.EditStopWords());
        DockPanel.SetDock(editStop, Dock.Right);
        options.Children.Add(new DockPanel { Children = { editStop, _stopWords.Themed(TextBlock.ForegroundProperty, "Muted") } });
        options.Children.Add(Heading(Strings.Ex_SegmentsCount, 8));
        _segments.Items.Add(new ComboBoxItem { Content = Strings.Ex_SegmentsTranslated, Tag = PairingSegments.TranslatedOrLocked });
        _segments.Items.Add(new ComboBoxItem { Content = Strings.Ex_SegmentsApproved, Tag = PairingSegments.ApprovedOnly });
        AutomationProperties.SetName(_segments, Strings.Ex_SegmentsCount);
        options.Children.Add(_segments);
        options.Children.Add(Group(Strings.Ex_Model, 16));
        var noModelText = new TextBlock { Text = Strings.Ex_NoModel, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }.Themed(TextBlock.ForegroundProperty, "Ink");
        var setUp = UiKit.Button("GhostButton", Strings.Opt_Title, (_, _) => _openSettings("Assistant"));
        DockPanel.SetDock(setUp, Dock.Right);
        _noModel = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 6, 6),
            Margin = new Thickness(0, 6, 0, 2),
            Child = new DockPanel { Children = { setUp, noModelText } },
        }.Themed(Border.BackgroundProperty, "WarningSoft").Themed(Border.BorderBrushProperty, "Warning");
        options.Children.Add(_noModel);
        foreach (var box in new[] { _modelCandidates, _modelTargets, _modelBaseForms })
        {
            box.Margin = new Thickness(0, 4, 0, 0);
            box.Click += (_, _) => OptionsChanged();
            _modelOptions.Children.Add(box);
        }
        _modelOptions.Children.Add(Heading(Strings.Ex_ModelSegments, 8));
        _modelOptions.Children.Add(_modelSegments);
        _modelOptions.Children.Add(Heading(Strings.Ex_ModelTerms, 8));
        _modelOptions.Children.Add(_modelTerms);
        options.Children.Add(_modelOptions);
        foreach (var (box, name) in new[] { (_minFrequency, Strings.Ex_MinFrequency), (_maxWords, Strings.Ex_MaxWords), (_modelSegments, Strings.Ex_ModelSegments), (_modelTerms, Strings.Ex_ModelTerms) })
        {
            AutomationProperties.SetName(box, name);
            box.LostKeyboardFocus += (_, _) => OptionsChanged();
        }
        _segments.SelectionChanged += (_, _) => { if (!_quiet) OptionsChanged(); };
        _optionsStep = Step(3, Strings.Ex_Options, options, _optionsSummary, Options.OptionsOpen, open => Options.OptionsOpen = open, 12);
        page.Children.Add(_optionsStep);

        // The estimate, Run and the progress, below the steps and never scrolled away.
        var footer = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };
        footer.Children.Add(_estimate.Themed(TextBlock.ForegroundProperty, "Muted"));
        _run = UiKit.Button("PrimaryButton", Strings.Ex_Run, (_, _) => RunOrStop(), icon: "Extract");
        _run.HorizontalAlignment = HorizontalAlignment.Left;
        _run.Margin = new Thickness(0, 10, 0, 0);
        Shortcuts.Show(_run, "Extract.Run", Strings.Ex_RunTip);
        // The AI model steps on the list as it stands, after a run by statistics (#47).
        _runModel = UiKit.Button("SecondaryButton", Strings.Ex_RunModel, (_, _) => RunModel(), icon: "Assistant");
        _runModel.Margin = new Thickness(8, 10, 0, 0);
        Shortcuts.Show(_runModel, "Extract.RunModel", Strings.Ex_RunModelTip);
        footer.Children.Add(new WrapPanel { Children = { _run, _runModel } });
        // The progress card: the steps of the operation under way or done last, the time, the tokens and the cost (#28).
        _card = new ExtractProgressCard(workspace, openSettings);
        footer.Children.Add(_card);
        AutomationProperties.SetLiveSetting(_fetchState, AutomationLiveSetting.Polite);
        footer.Children.Add(_fetchState.Themed(TextBlock.ForegroundProperty, "Muted"));
        // An empty line takes no room, so the footer is only as tall as what it says.
        foreach (var line in new[] { _estimate, _fetchState }) HideWhenEmpty(line);
        var foot = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = footer }.Themed(Border.BorderBrushProperty, "Border");
        DockPanel.SetDock(foot, Dock.Bottom);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = page, Focusable = false };
        Content = new DockPanel { LastChildFill = true, Children = { foot, scroll } };

        ShowOptions();
        LoadProjects();
        FillSources();
        _termbases.Items.CollectionChanged += (_, _) => FillTermbases();
        FillTermbases();
        OpenWhatNeedsDoing();
        workspace.BusyChanged += ShowBusy;
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            ShowModelState();
            UpdateEstimate();
        };
    }

    /// <summary>
    /// A numbered step: its number, title and, while folded, the summary of what it holds.  Open or folded is kept in the
    /// run options.
    /// </summary>
    private Expander Step(int number, string title, FrameworkElement body, TextBlock summary, bool open, Action<bool> keep, double above)
    {
        var badge = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 8, 0),
            Child = new TextBlock
            {
                Text = number.ToString(CultureInfo.CurrentCulture),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            }.Themed(TextBlock.ForegroundProperty, "Brand"),
        }.Themed(Border.BackgroundProperty, "BrandSoft");
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Ink"));
        words.Children.Add(summary);
        var heading = new DockPanel();
        DockPanel.SetDock(badge, Dock.Left);
        heading.Children.Add(badge);
        heading.Children.Add(words);
        var expander = new Expander { Header = heading, Content = body, IsExpanded = open, Margin = new Thickness(0, above, 0, 0) };
        AutomationProperties.SetName(expander, title);
        summary.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        expander.Expanded += (_, _) => { summary.Visibility = Visibility.Collapsed; keep(true); _workspace.Settings.Save(); };
        expander.Collapsed += (_, _) => { summary.Visibility = Visibility.Visible; keep(false); _workspace.Settings.Save(); };
        return expander;
    }

    /// <summary>The line is collapsed while its text is empty, and shown again when it has some.</summary>
    private static void HideWhenEmpty(TextBlock line)
    {
        void Show() => line.Visibility = string.IsNullOrEmpty(line.Text) ? Visibility.Collapsed : Visibility.Visible;
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock)).AddValueChanged(line, (_, _) => Show());
        Show();
    }

    private static TextBlock Summary() =>
        new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) }.Themed(TextBlock.ForegroundProperty, "Muted");

    private static TextBlock Heading(string text, double above) =>
        new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, above, 0, 4), TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Ink");

    /// <summary>A group's heading inside a step: the section label style, as the other panels' groups.</summary>
    private static TextBlock Group(string text, double above)
    {
        var t = new TextBlock { Text = text, Style = UiKit.Res<Style>("SectionLabel"), Margin = new Thickness(0, above, 0, 0), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level3);
        return t;
    }

    private static TextBlock Note(string text) =>
        new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }.Themed(TextBlock.ForegroundProperty, "Muted");

    /// <summary>Opens a step that needs something: Sources with none chosen, Languages with no source language or termbase.</summary>
    private void OpenWhatNeedsDoing()
    {
        if (Session.Sources.Count == 0) _sourcesStep.IsExpanded = true;
        else if (Session.SourceLanguage is null || (Session.Termbase is null && !_noneChosen)) _languagesStep.IsExpanded = true;
    }

    /// <summary>The panel drawn again from the session: sources, termbase, languages, options and the estimate.</summary>
    public void FromSession()
    {
        FillSources();
        FillTermbases();
        ShowOptions();
        UpdateEstimate();
    }

    /// <summary>The Studio projects on this computer, as offered in the Add sources window.</summary>
    public IReadOnlyList<StudioProjectInfo> StudioProjectList => _allProjects;

    private void LoadProjects()
    {
        try
        {
            _allProjects = StudioProjects.Installed().SelectMany(l => l.Projects.Where(p => p.Exists)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _allProjects = [];
        }
    }

    // ---- Sources ----

    /// <summary>Add sources…: the window with Studio projects, Trados Cloud projects and files; what it adds is listed here.</summary>
    private void ShowAddWindow()
    {
        if (_workspace.IsBusy) return;
        var window = new ExtractSourcesWindow(this, _workspace, _openSettings) { Owner = UiKit.OwnerOf(this) };
        window.ShowDialog();
    }

    /// <summary>The Add sources window for check pictures, on a tab ("studio", "cloud", "files"); shown, not as a dialog.</summary>
    internal ExtractSourcesWindow AddWindowForCheck(string tab)
    {
        var window = new ExtractSourcesWindow(this, _workspace, _openSettings) { Owner = UiKit.OwnerOf(this) };
        window.ShowTab(tab);
        return window;
    }

    /// <summary>
    /// Adds files or projects not added already; one that can't be read is said (in a message over <paramref name="owner"/>,
    /// or the main window), and the others still go in.
    /// </summary>
    public void AddPaths(IEnumerable<string> paths, Window? owner = null)
    {
        if (_workspace.IsBusy) return;
        var problems = new List<string>();
        foreach (var path in paths)
        {
            if (Session.Sources.Any(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                Session.Sources.Add(ExtractionSource.Open(path));
            }
            catch (SourceException ex)
            {
                problems.Add(ExtractWorkspace.SourceText(ex));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                problems.Add(ExtractWorkspace.SourceText(new SourceException(SourceError.Unreadable, path, ex.Message)));
            }
        }
        SourcesChanged();
        if (problems.Count > 0)
            MessageDialog.Show(owner ?? Window.GetWindow(this), string.Join("\n\n", problems), Strings.Ws_Extract, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
    }

    private void SourcesChanged()
    {
        Session.Forget();
        FillSources();
        FillLanguages();
        OpenWhatNeedsDoing();
    }

    private void FillSources()
    {
        _sources.Children.Clear();
        _sourcesSummary.Text = Session.Sources.Count == 0
            ? Strings.Ex_NoSourcesYet
            : string.Join(", ", Session.Sources.Select(s => LanguageManager.Data(s.Name)));
        if (Session.Sources.Count == 0)
        {
            _sources.Children.Add(Note(Strings.Ex_NoSourcesYet));
            return;
        }
        foreach (var source in Session.Sources.ToList())
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 4) };
            var remove = UiKit.IconButton("Close", string.Format(Strings.Ex_Remove, source.Name), (_, _) =>
            {
                if (_workspace.IsBusy) return;
                Session.Sources.Remove(source);
                SourcesChanged();
            }, 14);
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = source.Name, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = source.Path }
                .InDirection(LanguageManager.DirectionOfText(source.Name, LanguageManager.Direction)).Themed(TextBlock.ForegroundProperty, "Ink"));
            text.Children.Add(Note(SourceLine(source)));
            row.Children.Add(text);
            _sources.Children.Add(row);
        }
    }

    /// <summary>A source's kind and languages: "Studio project · en-GB → de-DE, fr-FR".</summary>
    private static string SourceLine(ExtractionSource source)
    {
        var kind = source.Kind switch
        {
            SourceKind.StudioProject => Strings.Ex_KindProject,
            SourceKind.StudioPackage => Strings.Ex_KindPackage,
            SourceKind.Sdlxliff => "SDLXLIFF",
            SourceKind.Tmx => "TMX",
            SourceKind.CloudProject => Strings.Ex_KindCloudProject,
            _ => Strings.Ex_KindDocument,
        };
        // The codes read left to right in any interface; the kind is in the interface's language.
        if (source.Kind == SourceKind.Tmx) return $"{kind} · {LanguageManager.Data(string.Join(", ", source.SourceLanguages))}";
        if (source.SourceLanguages.Count == 0) return kind;
        return source.TargetLanguages.Count == 0
            ? $"{kind} · {LanguageManager.Data(source.SourceLanguages[0])}"
            : $"{kind} · {LanguageManager.Data($"{source.SourceLanguages[0]} → {string.Join(", ", source.TargetLanguages)}")}";
    }

    // ---- Languages and termbase ----

    /// <summary>
    /// The language choices: the sources' languages, and for documents (whose language isn't in the file) the termbase's
    /// languages too.  The choices made stay when they are still there.
    /// </summary>
    private void FillLanguages()
    {
        _quiet = true;
        var sources = Session.SourceLanguages.ToList();
        if (Session.Sources.Any(s => s.Kind == SourceKind.Document) && Session.Termbase is { } tb)
            sources.AddRange(tb.Indexes.Select(i => i.Locale).Where(l => !sources.Contains(l, StringComparer.OrdinalIgnoreCase)));
        // An opened extraction's languages stay while its candidates are there, though a source is missing (#49).
        if (Session.Rows.Count > 0 && Session.SourceLanguage is { } kept && !sources.Contains(kept, StringComparer.OrdinalIgnoreCase)) sources.Insert(0, kept);
        Fill(_source, sources, Session.SourceLanguage, null);
        Session.SourceLanguage = (_source.SelectedItem as ComboBoxItem)?.Tag as string;
        var targets = Session.TargetLanguages.ToList();
        var fromSources = targets.FirstOrDefault();
        // Documents have no targets: the termbase's other languages can be the target, for translation memory
        // lookups (#64); none is chosen for them unless chosen.
        if (Session.Sources.Any(s => s.Kind == SourceKind.Document) && Session.Termbase is { } termbase)
            targets.AddRange(termbase.Indexes.Select(i => i.Locale)
                .Where(l => !targets.Contains(l, StringComparer.OrdinalIgnoreCase) && !string.Equals(l, Session.SourceLanguage, StringComparison.OrdinalIgnoreCase)));
        if (Session.Rows.Count > 0 && Session.TargetLanguage is { } keptTarget && !targets.Contains(keptTarget, StringComparer.OrdinalIgnoreCase)) targets.Insert(0, keptTarget);
        Fill(_target, targets, Session.TargetLanguage ?? (_singleChosen ? null : fromSources), Strings.Ex_NoTarget);
        Session.TargetLanguage = (_target.SelectedItem as ComboBoxItem)?.Tag as string;
        _quiet = false;
        ShowLanguagesSummary();
        UpdateEstimate();
    }

    /// <summary>"en-GB → fr-FR · Extraction Test", or what is still to choose.</summary>
    private void ShowLanguagesSummary()
    {
        var termbase = Session.Termbase is not null && ChosenTermbase is { } open ? LanguageManager.Data(open.Summary.Name) : Strings.Ex_NoTermbaseChosen;
        if (Session.SourceLanguage is not { } source)
        {
            _languagesSummary.Text = $"{Strings.Ex_NoLanguageChosen} · {termbase}";
            return;
        }
        var languages = Session.TargetLanguage is { } target ? $"{source} → {target}" : source;
        _languagesSummary.Text = $"{LanguageManager.Data(languages)} · {termbase}";
    }

    private static void Fill(ComboBox box, IReadOnlyList<string> codes, string? chosen, string? none)
    {
        box.Items.Clear();
        if (none is not null) box.Items.Add(new ComboBoxItem { Content = none, Tag = null });
        foreach (var code in codes)
        {
            var culture = MultiTermLocales.ToCulture(code);
            box.Items.Add(new ComboBoxItem { Content = LanguageFlag.WithName(code, culture is null ? code : $"{culture.DisplayName} ({code})"), Tag = code });
        }
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, chosen, StringComparison.OrdinalIgnoreCase))
            ?? box.Items.OfType<ComboBoxItem>().ElementAtOrDefault(none is not null && codes.Count > 0 ? 1 : 0);
    }

    private void LanguagesChanged()
    {
        Session.SourceLanguage = (_source.SelectedItem as ComboBoxItem)?.Tag as string;
        Session.TargetLanguage = (_target.SelectedItem as ComboBoxItem)?.Tag as string;
        _singleChosen = Session.TargetLanguage is null;
        // A target the same as the source isn't one.
        if (string.Equals(Session.SourceLanguage, Session.TargetLanguage, StringComparison.OrdinalIgnoreCase)) Session.TargetLanguage = null;
        Session.Forget();
        FillLanguages();
    }

    private void FillTermbases()
    {
        _quiet = true;
        // The termbase chosen in the Termbases workspace, unless the person chose None here.
        var chosen = Session.Termbase ?? (_noneChosen ? null : _workspace.CurrentTermbase?.Invoke()?.Termbase);
        _termbase.Items.Clear();
        _termbase.Items.Add(new ComboBoxItem { Content = Strings.Ex_NoTermbase, Tag = null });
        foreach (var t in _termbases.Items) _termbase.Items.Add(new ComboBoxItem { Content = t.Summary.Name, Tag = t });
        _termbase.SelectedItem = _termbase.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as OpenTermbase)?.Termbase == chosen) ?? _termbase.Items[0];
        _quiet = false;
        TermbaseChanged();
    }

    private void TermbaseChanged()
    {
        Session.Termbase = ((_termbase.SelectedItem as ComboBoxItem)?.Tag as OpenTermbase)?.Termbase;
        _noTermbase.Visibility = Session.Termbase is null ? Visibility.Visible : Visibility.Collapsed;
        FillLanguages();
    }

    /// <summary>Open termbase…: the file dialog, then the termbase opened is the one chosen here.</summary>
    private async Task OpenOne()
    {
        if (_workspace.OpenTermbase is not { } open) return;
        var before = _termbases.Items.ToList();
        await open();
        ChooseAdded(before);
    }

    /// <summary>New termbase…: the New termbase window with the sources' languages, then the new termbase is chosen here.</summary>
    private void NewOne()
    {
        if (_workspace.NewTermbase is not { } create) return;
        var before = _termbases.Items.ToList();
        create(Session.LanguagesForNewTermbase);
        ChooseAdded(before);
    }

    private void ChooseAdded(List<OpenTermbase> before)
    {
        if (_termbases.Items.FirstOrDefault(t => !before.Contains(t)) is not { } added) return;
        _noneChosen = false;
        _quiet = true;
        _termbase.SelectedItem = _termbase.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag == added);
        _quiet = false;
        TermbaseChanged();
    }

    /// <summary>The open termbase chosen, for adding.</summary>
    public OpenTermbase? ChosenTermbase => (_termbase.SelectedItem as ComboBoxItem)?.Tag as OpenTermbase;

    // ---- Options ----

    private void ShowOptions()
    {
        _quiet = true;
        _minFrequency.Text = Options.MinFrequency.ToString(CultureInfo.CurrentCulture);
        _maxWords.Text = Options.MaxWords.ToString(CultureInfo.CurrentCulture);
        _segments.SelectedItem = _segments.Items.OfType<ComboBoxItem>().First(i => (PairingSegments)i.Tag == Options.Segments);
        _modelCandidates.IsChecked = Options.ModelCandidates;
        _modelTargets.IsChecked = Options.ModelTargets;
        _modelBaseForms.IsChecked = Options.ModelBaseForms;
        _modelSegments.Text = Options.ModelSegments.ToString(CultureInfo.CurrentCulture);
        _modelTerms.Text = Options.ModelTerms.ToString(CultureInfo.CurrentCulture);
        _quiet = false;
        ShowModelState();
        ShowStopWords();
    }

    /// <summary>
    /// The extraction's name (its file's, or New extraction) and, after opening, the sources it couldn't find or that
    /// changed since it was saved (#49).
    /// </summary>
    public void ShowProject(IReadOnlyList<string>? missing = null, IReadOnlyList<string>? changed = null)
    {
        _projectName.Text = Session.FilePath is { } path ? LanguageManager.Data(System.IO.Path.GetFileNameWithoutExtension(path)) : Strings.Exn_NewName;
        _projectName.ToolTip = Session.FilePath is { } shown ? new TextBlock { Text = shown }.LeftToRight() : null;
        var lines = new List<string>();
        if (missing is { Count: > 0 }) lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.Exn_Missing, LanguageManager.Data(string.Join(", ", missing))));
        if (changed is { Count: > 0 }) lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.Exn_Changed, LanguageManager.Data(string.Join(", ", changed))));
        _projectNote.Text = string.Join("\n", lines);
        _projectNote.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The source language's stop words in a line: how many, and how many are the person's (#47).</summary>
    public void ShowStopWords()
    {
        if (Session.SourceLanguage is null)
        {
            _stopWords.Text = Strings.Ex_StopWordsNone;
            return;
        }
        var culture = Session.SourceCulture;
        var changes = Session.StopWordChangesFor(culture);
        _stopWords.Text = string.Format(CultureInfo.CurrentCulture, Strings.Ex_StopWordsSummary,
            LanguageManager.Data(culture.DisplayName), Session.StopWordsFor(culture).Count, changes.Added.Count);
    }

    private static int Number(TextBox box, int fallback, int min, int max) =>
        int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var n) ? Math.Clamp(n, min, max) : fallback;

    private void OptionsChanged()
    {
        Options.MinFrequency = Number(_minFrequency, Options.MinFrequency, 1, 1000);
        Options.MaxWords = Number(_maxWords, Options.MaxWords, 1, 6);
        Options.Segments = (_segments.SelectedItem as ComboBoxItem)?.Tag is PairingSegments s ? s : PairingSegments.TranslatedOrLocked;
        Options.ModelCandidates = _modelCandidates.IsChecked == true;
        Options.ModelTargets = _modelTargets.IsChecked == true;
        Options.ModelBaseForms = _modelBaseForms.IsChecked == true;
        Options.ModelSegments = Number(_modelSegments, Options.ModelSegments, 1, 1_000_000);
        Options.ModelTerms = Number(_modelTerms, Options.ModelTerms, 0, 1_000_000);
        ShowOptions();
        _workspace.Settings.Save();
        UpdateEstimate();
    }

    /// <summary>The model options when a model is set up; otherwise the note that the run uses statistics only.</summary>
    private void ShowModelState()
    {
        _modelOptions.IsEnabled = Session.ModelReady;
        _noModel.Visibility = Session.ModelReady ? Visibility.Collapsed : Visibility.Visible;
        var model = Session.ModelReady && (Options.ModelCandidates || Options.ModelTargets || Options.ModelBaseForms);
        _optionsSummary.Text = model ? Strings.Ex_OptionsWithModel : Strings.Ex_OptionsStatistics;
    }

    // ---- The estimate and the run ----

    /// <summary>The estimate for a run as the options stand, after reading the sources once in the background.</summary>
    public async void UpdateEstimate()
    {
        if (_workspace.IsBusy) return;
        if (Session.Sources.Count == 0 || Session.SourceLanguage is null)
        {
            _estimate.Text = "";
            _run.IsEnabled = false;
            return;
        }
        // The sources are read first, with or without a model, so a run with nothing to read isn't offered (#9).
        _run.IsEnabled = false;
        _estimate.Text = Strings.Ex_Estimating;
        try
        {
            await Task.Run(() => Session.Read());
            if (Session.Segments.Count == 0)
            {
                _estimate.Text = Strings.Ex_NothingToRead;
                return;
            }
            _run.IsEnabled = true;
            _estimate.Text = Session.ModelReady ? _workspace.EstimateText(Session.EstimateRun()) : Strings.Ex_EstimateNone;
            _workspace.Changed();
            ShowStopWords();
            ShowRunModel();
        }
        catch (SourceException ex)
        {
            _estimate.Text = ExtractWorkspace.SourceText(ex);
        }
    }

    /// <summary>Run, or Stop while a run is under way.</summary>
    public async void RunOrStop()
    {
        if (_workspace.IsBusy)
        {
            _workspace.Stop();
            return;
        }
        if (Session.Sources.Count == 0 || Session.SourceLanguage is null) return;
        OptionsChanged();
        List<StepEstimate> estimates = [];
        try
        {
            await Task.Run(() => Session.Read());
            estimates = Session.EstimateRun();
        }
        catch (SourceException ex)
        {
            MessageDialog.Show(Window.GetWindow(this), ExtractWorkspace.SourceText(ex), Strings.Ws_Extract, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            return;
        }
        var done = await _workspace.Busy(estimates, (progress, cancel) => Session.RunAsync(progress, cancel));
        _workspace.Refresh();
        if (done)
            _workspace.SetStatus(Session.Segments.Count == 0
                ? Strings.Ex_NothingToRead
                : string.Format(CultureInfo.CurrentCulture, Strings.Ex_Done, Session.Rows.Count, Session.Segments.Count));
    }

    /// <summary>Run the AI model is offered after a run, with a model set up and a model step on (#47).</summary>
    private void ShowRunModel()
    {
        _runModel.Visibility = Session.CanRunModel ? Visibility.Visible : Visibility.Collapsed;
        _runModel.IsEnabled = !_workspace.IsBusy;
        _runModel.ToolTip = Session.CanRunModel
            ? Strings.Ex_RunModelTip + "\n" + _workspace.EstimateText(Session.EstimateModelRun())
            : Strings.Ex_RunModelTip;
    }

    /// <summary>
    /// Run the AI model (#47): the AI model steps switched on in Options on the candidates as they stand, keeping the
    /// review, without reading the sources again.
    /// </summary>
    public async void RunModel()
    {
        if (_workspace.IsBusy || !Session.CanRunModel) return;
        OptionsChanged();
        var done = await _workspace.Busy(Session.EstimateModelRun(), (progress, cancel) => Session.RunModelAsync(progress, cancel));
        _workspace.Refresh();
        if (done) _workspace.SetStatus(string.Format(CultureInfo.CurrentCulture, Strings.Ex_Done, Session.Rows.Count, Session.Segments.Count));
    }

    private void ShowBusy()
    {
        var busy = _workspace.IsBusy;
        _run.Content = busy ? UiKit.IconText("Stop", Strings.Ex_Stop) : UiKit.IconText("Extract", Strings.Ex_Run);
        AutomationProperties.SetName(_run, busy ? Strings.Ex_Stop : Strings.Ex_Run);
        foreach (var box in new Control[] { _source, _target, _termbase, _addSources }) box.IsEnabled = !busy;
        ShowRunModel();
        if (!busy) UpdateEstimate();
    }

    private ExtractionModel? _followed;

    /// <summary>
    /// The progress card drawn again (#28): when an operation starts, at each stage and at the end, and as the model's
    /// replies come back with their tokens and cost.
    /// </summary>
    public void ShowProgress()
    {
        // The model is made when a run starts: follow its spending from then.
        if (!ReferenceEquals(_followed, Session.Model))
        {
            if (_followed is not null) _followed.SpentChanged -= _card.Refresh;
            _followed = Session.Model;
            if (_followed is not null) _followed.SpentChanged += _card.Refresh;
        }
        _card.Refresh();
    }
}
