using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Vocabula.Ai;
using Vocabula.Ai.Extraction;
using Vocabula.Resources;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Ui.Views;

/// <summary>
/// The Extract workspace (TDD 4.5, #16): three folding panels side by side, as in the Termbases workspace.  Sources:
/// Studio projects, files and folders, the languages, the termbase, the run options, the estimate and Run.  Candidates:
/// the candidates found, for review.  Context: the chosen candidate's forms, translations and segments.  One
/// <see cref="ExtractionSession"/> holds the sources and the results until the next run or until vocabula closes.
/// </summary>
public sealed class ExtractWorkspace : ContentControl
{
    private readonly FoldPanel _sourcesPanel, _candidatesPanel, _contextPanel;
    private readonly Action<string> _status;
    private CancellationTokenSource? _cancel;

    /// <param name="openSettings">Opens Settings on a page ("Assistant", "TradosCloud").</param>
    public ExtractWorkspace(OpenTermbases termbases, AppSettings settings, Action<string> status, Action<string> openSettings,
        Action<OpenTermbase, Terminology.Storage.BatchUndo, string> offerUndo)
    {
        Focusable = false;
        _status = status;
        Settings = settings;
        Session = new ExtractionSession(settings.Assistant, settings.Extract);
        Sources = new ExtractSourcesPanel(this, termbases, openSettings);
        Context = new ExtractContextPanel(this);
        Candidates = new ExtractCandidatesPanel(this, offerUndo);

        _sourcesPanel = new FoldPanel { Key = "Sources", Title = Strings.Ex_Sources, Icon = "Open", Side = FoldSide.Start, Size = new GridLength(340), MinSize = 280, CanRemove = true, Body = Sources };
        _candidatesPanel = new FoldPanel { Key = "Candidates", Title = Strings.Ex_Candidates, Icon = "Extract", Side = FoldSide.Start, MinSize = 420, CanRemove = true, Body = Candidates };
        _contextPanel = new FoldPanel { Key = "Context", Title = Strings.Ex_Context, Icon = "Info", Side = FoldSide.End, Size = new GridLength(380), MinSize = 280, CanRemove = true, Body = Context };
        Layout = new FoldLayout(settings, "Extract") { Margin = new Thickness(12) };
        Layout.SetPanels(_sourcesPanel, _candidatesPanel, _contextPanel);
        Content = Layout;

        // The workspace's shortcuts, from the table (TDD 4.4), after the focused control has had the key.
        KeyDown += (_, e) => Shortcuts.Run(e,
        [
            ("Extract.Run", () => Sources.RunOrStop()),
            ("Extract.Accept", () => Candidates.SetState(ReviewState.Accepted)),
            ("Extract.Reject", () => Candidates.SetState(ReviewState.Rejected)),
            ("Extract.RejectStop", () => Candidates.RejectAsStopWords()),
            ("Extract.RunModel", () => Sources.RunModel()),
            ("Extract.Edit", () => Candidates.Edit()),
            ("Extract.Merge", () => Candidates.Merge()),
            ("Extract.Filter", () => { Bring(_candidatesPanel); Candidates.FocusFilter(); }),
            ("Extract.AskModel", async () => await Candidates.AskModel(definitions: false)),
            ("Extract.Definitions", async () => await Candidates.AskModel(definitions: true)),
            ("Extract.Add", () => Candidates.AddAccepted()),
        ]);
    }

    public AppSettings Settings { get; }

    /// <summary>The termbase chosen in the Termbases workspace, which Extract starts with; set by the main window.</summary>
    public Func<OpenTermbase?>? CurrentTermbase { get; set; }

    /// <summary>Open a termbase with the file dialog, as the Termbases workspace does; set by the main window.</summary>
    public Func<Task>? OpenTermbase { get; set; }

    /// <summary>The New termbase window, starting with these languages; set by the main window.</summary>
    public Action<IReadOnlyList<string>>? NewTermbase { get; set; }

    public ExtractionSession Session { get; }
    public ExtractSourcesPanel Sources { get; }
    public ExtractCandidatesPanel Candidates { get; }
    public ExtractContextPanel Context { get; }
    public FoldLayout Layout { get; }

    /// <summary>Whether a run or a request to the model is under way.</summary>
    public bool IsBusy => _cancel is not null;

    /// <summary>A run or a request started or ended: the panels' buttons follow.</summary>
    public event Action? BusyChanged;

    /// <summary>The progress of the operation under way or done last, which the Sources panel's card shows (#28).</summary>
    public RunProgress Progress { get; } = new();

    // A step of the operation under way was written to the status bar.
    private bool _stageInStatus;

    /// <summary>The stage under way as one line (null at the end), for the Assistant's busy line while one of its tools runs (#28).</summary>
    public event Action<string?>? StageChanged;

    public void SetStatus(string text) => _status(text);

    /// <summary>--extract-stop-words: the Stop words window on the source language, for check pictures (#47).</summary>
    internal Window StopWordsWindowForCheck() => new ExtractStopWordsWindow(Session, Session.SourceCulture) { Owner = UiKit.OwnerOf(this) };

    /// <summary>
    /// Stop words… (#47): the source language's list to review; OK keeps it in settings and takes out of the list the
    /// candidates not yet reviewed that now start or end with a stop word.
    /// </summary>
    public void EditStopWords()
    {
        if (Session.SourceLanguage is null || IsBusy) return;
        var culture = Session.SourceCulture;
        var window = new ExtractStopWordsWindow(Session, culture) { Owner = UiKit.OwnerOf(this) };
        if (window.ShowDialog() != true) return;
        Session.SetStopWords(culture, window.Words);
        Settings.Save();
        var gone = Session.RemoveStopWordRows();
        Refresh();
        Sources.ShowStopWords();
        if (gone > 0) SetStatus(string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Ex_StopWordsDone, gone));
    }

    private void Bring(FoldPanel panel)
    {
        Layout.SetShown(panel, true, focus: false);
        if (panel.IsFolded) panel.SetFolded(false, byPerson: true);
    }

    /// <summary>Menu › Panels: shows a panel (open, with the focus in it) or removes it.</summary>
    public void SetPanelShown(FoldPanel panel, bool shown)
    {
        if (!shown)
        {
            Layout.SetShown(panel, false);
            return;
        }
        Bring(panel);
        Dispatcher.BeginInvoke(panel.FocusInside, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>The candidate chosen in the list changed: the context follows.</summary>
    public void ShowCandidate(CandidateRow? row) => Context.Show(row);

    /// <summary>The list changed (a run, a merge, an edit): the candidates and the context are drawn again.</summary>
    public void Refresh()
    {
        Candidates.Rebuild();
        Context.Show(Candidates.Current);
    }

    /// <summary>
    /// Runs work that may call the model: Stop cancels it, the cost so far shows as it goes, and a run over the spending
    /// limit asks first (<paramref name="estimates"/>).  Returns false when the person declined or it failed.
    /// </summary>
    public async Task<bool> Busy(IReadOnlyList<StepEstimate> estimates, Func<IProgress<(RunStage Stage, int Done, int Total)>, CancellationToken, Task> work)
    {
        if (IsBusy) return false;
        var assistant = Settings.Assistant;
        if (assistant.ExtractionLimit is { } limit && estimates.Sum(e => e.Cost ?? 0) > limit)
        {
            var text = string.Format(CultureInfo.CurrentCulture, Strings.Ex_OverLimitAsk,
                TokenCost.Amount(estimates.Sum(e => e.Cost ?? 0), assistant.Currency), TokenCost.Amount(limit, assistant.Currency));
            if (MessageDialog.Show(Window.GetWindow(this), text, Strings.Ws_Extract, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return false;
        }
        _cancel = new CancellationTokenSource();
        BusyChanged?.Invoke();
        var progress = Begin(estimates);
        try
        {
            await work(progress, _cancel.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            SetStatus(Strings.Ex_Stopped);
            return false;
        }
        catch (SourceException ex)
        {
            MessageDialog.Show(Window.GetWindow(this), SourceText(ex), Strings.Ws_Extract, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            return false;
        }
        catch (ChatException ex)
        {
            MessageDialog.Show(Window.GetWindow(this), ex.Message, Strings.Ws_Extract, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
            return false;
        }
        finally
        {
            End();
        }
    }

    public void Stop() => _cancel?.Cancel();

    /// <summary>An operation starts: the card starts again, and each stage reported goes to it, the status bar and the Assistant.</summary>
    private IProgress<(RunStage Stage, int Done, int Total)> Begin(IReadOnlyList<StepEstimate>? estimates)
    {
        Progress.Start(DateTime.UtcNow, estimates, Session.Model);
        Sources.ShowProgress();
        return new Progress<(RunStage Stage, int Done, int Total)>(p =>
        {
            // A run makes its model when it starts; the card follows the one in use.
            Progress.Follow(Session.Model);
            Progress.Report(Session.Plan, p.Stage, p.Done, p.Total);
            Sources.ShowProgress();
            var line = ExtractionTexts.StageLine(p.Stage, p.Done, p.Total);
            // The status bar follows the steps while the workspace, and so the card, is out of view.
            if (!IsVisible)
            {
                SetStatus(line);
                _stageInStatus = true;
            }
            StageChanged?.Invoke(line);
        });
    }

    /// <summary>An operation ended: the card keeps it as a summary, stopped if Stop was chosen.</summary>
    private void End()
    {
        Progress.Follow(Session.Model);
        var stopped = _cancel?.IsCancellationRequested == true;
        Progress.Finish(DateTime.UtcNow, stopped);
        // A step left in the status bar gives way to how the operation ended (a run then says what it found).
        if (_stageInStatus) SetStatus(stopped ? Strings.Ex_Stopped : Strings.Ex_CardFinished);
        _stageInStatus = false;
        _cancel?.Dispose();
        _cancel = null;
        BusyChanged?.Invoke();
        Sources.ShowProgress();
        StageChanged?.Invoke(null);
        ShowReports();
    }

    /// <summary>
    /// Runs work for one of the Assistant's tools (#16, TDD 12.3) as Run does (busy, progress, the cost as it goes), with
    /// Stop in the workspace or the Assistant pane cancelling it.  Errors go back to the tool, not to a message box; the
    /// spending limit isn't asked about, as the approval card said it.
    /// </summary>
    public async Task RunForTool(Func<IProgress<(RunStage Stage, int Done, int Total)>, CancellationToken, Task> work, CancellationToken cancel)
    {
        if (IsBusy) throw new InvalidOperationException("The Extract workspace is busy.");
        _cancel = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        BusyChanged?.Invoke();
        var progress = Begin(null);
        try
        {
            await work(progress, _cancel.Token);
        }
        finally
        {
            End();
        }
    }

    /// <summary>The panels draw the session again after a tool changed it.</summary>
    public void FromSession()
    {
        Sources.FromSession();
        Refresh();
    }

    /// <summary>What the model steps did, in the status bar: dropped answers and the spending limit.</summary>
    private void ShowReports()
    {
        if (Session.Model is not { } model) return;
        if (model.LimitReached && Settings.Assistant.ExtractionLimit is { } limit)
            SetStatus(string.Format(CultureInfo.CurrentCulture, Strings.Ex_LimitReached, TokenCost.Amount(limit, Settings.Assistant.Currency)));
    }

    /// <summary>A source that can't be read, in words: the code's string with its values.</summary>
    public static string SourceText(SourceException ex)
    {
        var format = Strings.ResourceManager.GetString("SrcErr_" + ex.Error, Strings.Culture) ?? ex.Message;
        return string.Format(CultureInfo.CurrentCulture, format, ex.Values.Select(v => (object)LanguageManager.Data(v)).ToArray());
    }

    /// <summary>An estimate in words (<see cref="ExtractionTexts.Estimate"/>).</summary>
    public string EstimateText(IReadOnlyList<StepEstimate> estimates) => ExtractionTexts.Estimate(estimates, Settings.Assistant);

    /// <summary>
    /// --extract and --extract-select, for check pictures: a source added, the statistics run, and a candidate chosen.
    /// The model steps are left out.
    /// </summary>
    internal async Task RunForCheck(string path, string? select, string? source = null)
    {
        // The project lists are read when the workspace opens; sources can be added once that is done.
        for (var i = 0; IsBusy && i < 300; i++) await Task.Delay(100);
        Sources.AddPaths([path]);
        // --source: the source language, by code, when the sources offer it.
        if (source is not null && Session.SourceLanguages.Concat(Session.Termbase?.Indexes.Select(i => i.Locale) ?? []).FirstOrDefault(l => l.Equals(source, StringComparison.OrdinalIgnoreCase)) is { } language)
        {
            Session.SourceLanguage = language;
            Session.Forget();
            Sources.FromSession();
        }
        var options = Session.Options;
        var (candidates, targets, forms) = (options.ModelCandidates, options.ModelTargets, options.ModelBaseForms);
        options.ModelCandidates = options.ModelTargets = options.ModelBaseForms = false;
        try
        {
            await Busy([], (progress, cancel) => Session.RunAsync(progress, cancel));
        }
        finally
        {
            (options.ModelCandidates, options.ModelTargets, options.ModelBaseForms) = (candidates, targets, forms);
        }
        Refresh();
        if (select is not null) Candidates.Select(select);
    }
}
