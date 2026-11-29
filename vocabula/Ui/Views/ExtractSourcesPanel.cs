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
/// The Extract workspace's Sources panel (#16): three folding sections for where sources come from (Trados Studio
/// projects from each Studio version's projects list, Trados Cloud projects (#72), files and folders), each remembered
/// open or folded; then the sources chosen, each with its kind, the languages and the termbase, the run options, the
/// estimate, Run and the progress with the cost so far.
/// </summary>
public sealed partial class ExtractSourcesPanel : ContentControl
{
    private readonly ExtractWorkspace _workspace;
    private readonly OpenTermbases _termbases;

    /// <summary>Opens Settings on a page ("Assistant", "TradosCloud").</summary>
    private readonly Action<string> _openSettings;
    private Expander? _studioExpander, _cloudExpander, _filesExpander;
    private ExtractionSession Session => _workspace.Session;
    private ExtractOptions Options => _workspace.Session.Options;

    private readonly TextBox _projectSearch = new();
    private readonly ListBox _projects = new() { MaxHeight = 220, MinHeight = 60 };
    private readonly StackPanel _sources = new();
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
    private readonly TextBlock _estimate = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _progress = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _cost = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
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

        // Where sources come from, one folding section each (#72), open or folded as left.
        var studio = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        studio.Children.Add(Note(Strings.Ex_StudioProjectsHint));
        _projectSearch.Margin = new Thickness(0, 6, 0, 4);
        AutomationProperties.SetName(_projectSearch, Strings.Ex_SearchProjects);
        _projectSearch.ToolTip = Strings.Ex_SearchProjects;
        _projectSearch.TextChanged += (_, _) => FillProjects();
        studio.Children.Add(_projectSearch);
        AutomationProperties.SetName(_projects, Strings.Ex_StudioProjects);
        studio.Children.Add(_projects);
        var addProjects = UiKit.Button("SecondaryButton", Strings.Ex_AddProjects, (_, _) => AddTickedProjects(), icon: "Plus");
        addProjects.HorizontalAlignment = HorizontalAlignment.Left;
        addProjects.Margin = new Thickness(0, 6, 0, 0);
        studio.Children.Add(addProjects);
        _studioExpander = Section(Strings.Ex_StudioProjects, studio, Options.StudioOpen, open => Options.StudioOpen = open, 0);
        page.Children.Add(_studioExpander);

        _cloudExpander = Section(Strings.Ex_CloudProjects, CloudSection(), Options.CloudOpen, open =>
        {
            Options.CloudOpen = open;
            if (open && !_cloudLoaded) _ = LoadCloudProjects();
        }, 10);
        page.Children.Add(_cloudExpander);

        var filesPage = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        filesPage.Children.Add(Note(Strings.Ex_FilesHint));
        var add = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var files = UiKit.Button("SecondaryButton", Strings.Ex_AddFiles, (_, _) => AddFiles(), icon: "Plus");
        files.Margin = new Thickness(0, 0, 8, 6);
        var folder = UiKit.Button("SecondaryButton", Strings.Ex_AddFolder, (_, _) => AddFolder(), icon: "Open");
        folder.Margin = new Thickness(0, 0, 8, 6);
        add.Children.Add(files);
        add.Children.Add(folder);
        filesPage.Children.Add(add);
        _filesExpander = Section(Strings.Ex_FilesAndFolders, filesPage, Options.FilesOpen, open => Options.FilesOpen = open, 10);
        page.Children.Add(_filesExpander);

        // The sources chosen.
        page.Children.Add(Heading(Strings.Ex_ChosenSources, 16));
        page.Children.Add(_sources);

        // Languages and termbase.
        page.Children.Add(Heading(Strings.Ex_SourceLanguage, 14));
        AutomationProperties.SetName(_source, Strings.Ex_SourceLanguage);
        _source.SelectionChanged += (_, _) => { if (!_quiet) LanguagesChanged(); };
        page.Children.Add(_source);
        page.Children.Add(Heading(Strings.Ex_TargetLanguage, 10));
        AutomationProperties.SetName(_target, Strings.Ex_TargetLanguage);
        _target.SelectionChanged += (_, _) => { if (!_quiet) LanguagesChanged(); };
        page.Children.Add(_target);
        page.Children.Add(Heading(Strings.Ex_Termbase, 10));
        AutomationProperties.SetName(_termbase, Strings.Ex_Termbase);
        _termbase.SelectionChanged += (_, _) =>
        {
            if (_quiet) return;
            _noneChosen = ChosenTermbase is null;
            TermbaseChanged();
        };
        page.Children.Add(_termbase);
        page.Children.Add(Note(Strings.Ex_TermbaseHint));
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
        page.Children.Add(_noTermbase);

        // Options, folded until opened.
        var options = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        options.Children.Add(Heading(Strings.Ex_MinFrequency, 4));
        options.Children.Add(_minFrequency);
        options.Children.Add(Heading(Strings.Ex_MaxWords, 8));
        options.Children.Add(_maxWords);
        options.Children.Add(Heading(Strings.Ex_SegmentsCount, 8));
        _segments.Items.Add(new ComboBoxItem { Content = Strings.Ex_SegmentsTranslated, Tag = PairingSegments.TranslatedOrLocked });
        _segments.Items.Add(new ComboBoxItem { Content = Strings.Ex_SegmentsApproved, Tag = PairingSegments.ApprovedOnly });
        AutomationProperties.SetName(_segments, Strings.Ex_SegmentsCount);
        options.Children.Add(_segments);
        options.Children.Add(Heading(Strings.Ex_Model, 12));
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
        var noModelText = new TextBlock { Text = Strings.Ex_NoModel, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }.Themed(TextBlock.ForegroundProperty, "Ink");
        var setUp = UiKit.Button("GhostButton", Strings.Opt_Title, (_, _) => _openSettings("Assistant"));
        DockPanel.SetDock(setUp, Dock.Right);
        _noModel = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 6, 6),
            Margin = new Thickness(0, 8, 0, 0),
            Child = new DockPanel { Children = { setUp, noModelText } },
        }.Themed(Border.BackgroundProperty, "WarningSoft").Themed(Border.BorderBrushProperty, "Warning");
        options.Children.Add(_noModel);
        foreach (var (box, name) in new[] { (_minFrequency, Strings.Ex_MinFrequency), (_maxWords, Strings.Ex_MaxWords), (_modelSegments, Strings.Ex_ModelSegments), (_modelTerms, Strings.Ex_ModelTerms) })
        {
            AutomationProperties.SetName(box, name);
            box.LostKeyboardFocus += (_, _) => OptionsChanged();
        }
        _segments.SelectionChanged += (_, _) => { if (!_quiet) OptionsChanged(); };
        page.Children.Add(new Expander { Header = Strings.Ex_Options, Content = options, Margin = new Thickness(0, 14, 0, 0) });

        // The estimate, Run and the progress.
        page.Children.Add(_estimate.Themed(TextBlock.ForegroundProperty, "Muted"));
        _run = UiKit.Button("PrimaryButton", Strings.Ex_Run, (_, _) => RunOrStop(), icon: "Extract");
        _run.HorizontalAlignment = HorizontalAlignment.Left;
        _run.Margin = new Thickness(0, 10, 0, 0);
        Shortcuts.Show(_run, "Extract.Run", Strings.Ex_RunTip);
        page.Children.Add(_run);
        page.Children.Add(_progress.Themed(TextBlock.ForegroundProperty, "Ink"));
        page.Children.Add(_cost.Themed(TextBlock.ForegroundProperty, "Muted"));

        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = page, Focusable = false };

        ShowOptions();
        LoadProjects();
        FillSources();
        _termbases.Items.CollectionChanged += (_, _) => FillTermbases();
        FillTermbases();
        workspace.BusyChanged += ShowBusy;
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            ShowModelState();
            UpdateEstimate();
            if (_cloudExpander?.IsExpanded == true && !_cloudLoaded) _ = LoadCloudProjects();
        };
    }

    /// <summary>A folding section with its heading; its state is kept in the run options.</summary>
    private Expander Section(string title, FrameworkElement body, bool open, Action<bool> keep, double above)
    {
        var heading = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Ink");
        var expander = new Expander { Header = heading, Content = body, IsExpanded = open, Margin = new Thickness(0, above, 0, 0) };
        AutomationProperties.SetName(expander, title);
        expander.Expanded += (_, _) => { keep(true); _workspace.Settings.Save(); };
        expander.Collapsed += (_, _) => { keep(false); _workspace.Settings.Save(); };
        return expander;
    }

    private static TextBlock Heading(string text, double above) =>
        new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, above, 0, 4), TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "Ink");

    private static TextBlock Note(string text) =>
        new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }.Themed(TextBlock.ForegroundProperty, "Muted");

    /// <summary>The panel drawn again from the session: sources, termbase, languages, options and the estimate.</summary>
    public void FromSession()
    {
        FillSources();
        FillTermbases();
        ShowOptions();
        UpdateEstimate();
    }

    /// <summary>The Studio projects on this computer, as listed in the panel.</summary>
    public IReadOnlyList<StudioProjectInfo> StudioProjectList => _allProjects;

    // ---- Studio projects ----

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
        FillProjects();
    }

    private void FillProjects()
    {
        _projects.Items.Clear();
        var filter = _projectSearch.Text.Trim();
        foreach (var p in _allProjects.Where(p => filter.Length == 0 || p.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
        {
            var name = new TextBlock { Text = p.Name, TextTrimming = TextTrimming.CharacterEllipsis }.InDirection(LanguageManager.DirectionOfText(p.Name, LanguageManager.Direction));
            var box = new CheckBox { Content = name, Tag = p.Path, ToolTip = p.Path };
            AutomationProperties.SetName(box, p.Name);
            _projects.Items.Add(new ListBoxItem { Content = box, Padding = new Thickness(4, 2, 4, 2) });
        }
        if (_projects.Items.Count == 0)
            _projects.Items.Add(new ListBoxItem { Content = UiKit.Text(_allProjects.Count == 0 ? Strings.Ex_NoStudio : Strings.Ex_NoProjectsMatch, "Caption"), IsEnabled = false });
    }

    private void AddTickedProjects()
    {
        var ticked = _projects.Items.OfType<ListBoxItem>().Select(i => i.Content).OfType<CheckBox>().Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToList();
        AddPaths(ticked);
        foreach (var box in _projects.Items.OfType<ListBoxItem>().Select(i => i.Content).OfType<CheckBox>()) box.IsChecked = false;
    }

    // ---- Files and folders ----

    private void AddFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Strings.Ex_AddFiles, Filter = Strings.Ex_FileFilter, Multiselect = true, CheckFileExists = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) AddPaths(dialog.FileNames);
    }

    private void AddFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Strings.Ex_FolderTitle };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var found = StudioProjects.Scan(dialog.FolderName).ToList();
        if (found.Count == 0)
        {
            MessageDialog.Show(Window.GetWindow(this), string.Format(Strings.Ex_NoProjectsInFolder, LanguageManager.Data(dialog.FolderName)), Strings.Ws_Extract,
                MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        AddPaths(found);
    }

    /// <summary>Adds files or projects not added already; one that can't be read is said, and the others still go in.</summary>
    public void AddPaths(IEnumerable<string> paths)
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
            MessageDialog.Show(Window.GetWindow(this), string.Join("\n\n", problems), Strings.Ws_Extract, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
    }

    private void SourcesChanged()
    {
        Session.Forget();
        FillSources();
        FillLanguages();
    }

    private void FillSources()
    {
        _sources.Children.Clear();
        if (Session.Sources.Count == 0)
        {
            _sources.Children.Add(Note(Strings.Ex_NoSources));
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
            // A Studio project whose files aren't beside it reads nothing from them (#9).
            if (source.MissingFiles > 0)
                text.Children.Add(Note(string.Format(CultureInfo.CurrentCulture, Strings.Ex_FilesMissing, source.MissingFiles, source.FileCount)).Themed(TextBlock.ForegroundProperty, "Warning"));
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
        Fill(_source, sources, Session.SourceLanguage, null);
        Session.SourceLanguage = (_source.SelectedItem as ComboBoxItem)?.Tag as string;
        var targets = Session.TargetLanguages.ToList();
        Fill(_target, targets, Session.TargetLanguage ?? (_singleChosen ? null : targets.FirstOrDefault()), Strings.Ex_NoTarget);
        Session.TargetLanguage = (_target.SelectedItem as ComboBoxItem)?.Tag as string;
        _quiet = false;
        UpdateEstimate();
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

    private void ShowBusy()
    {
        var busy = _workspace.IsBusy;
        _run.Content = busy ? UiKit.IconText("Stop", Strings.Ex_Stop) : UiKit.IconText("Extract", Strings.Ex_Run);
        AutomationProperties.SetName(_run, busy ? Strings.Ex_Stop : Strings.Ex_Run);
        foreach (var box in new Control[] { _source, _target, _termbase, _projects, _cloudProjects }) box.IsEnabled = !busy;
        if (Session.Model is { } model)
        {
            model.SpentChanged -= ShowCost;
            if (busy) model.SpentChanged += ShowCost;
        }
        ShowCost();
        if (!busy) UpdateEstimate();
    }

    /// <summary>What the run has cost so far, as replies come back.</summary>
    private void ShowCost()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ShowCost);
            return;
        }
        var line = Session.Model is { } model ? TokenCost.Line(model.Spent, _workspace.Settings.Assistant.Currency) : "";
        _cost.Text = line.Length > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.Ex_RunCost, line) : "";
    }

    /// <summary>The progress line: the stage, with requests done for a model step; null clears it.</summary>
    public void ShowProgress(RunStage? stage, int done, int total)
    {
        // The model is made when the run starts: follow its cost from then.
        if (stage is not null && Session.Model is { } model)
        {
            model.SpentChanged -= ShowCost;
            model.SpentChanged += ShowCost;
        }
        _progress.Text = stage switch
        {
            null => "",
            RunStage.Reading => Strings.Ex_StageReading,
            RunStage.Candidates => Strings.Ex_StageCandidates,
            RunStage.Pairing => Strings.Ex_StagePairing,
            RunStage.ModelCandidates => string.Format(CultureInfo.CurrentCulture, Strings.Ex_StageModelCandidates, done, total),
            RunStage.ModelTargets => string.Format(CultureInfo.CurrentCulture, Strings.Ex_StageModelTargets, done, total),
            RunStage.ModelBaseForms => string.Format(CultureInfo.CurrentCulture, Strings.Ex_StageModelBaseForms, done, total),
            _ => string.Format(CultureInfo.CurrentCulture, Strings.Ex_StageDefinitions, done, total),
        };
    }
}
