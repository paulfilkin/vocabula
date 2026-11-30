using System.Globalization;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ai.Extraction;

/// <summary>The Extract workspace's run options, kept in settings.json under <c>Extract</c> (#16).</summary>
public sealed class ExtractOptions
{
    public int MinFrequency { get; set; } = 2;
    public int MaxWords { get; set; } = 5;
    public PairingSegments Segments { get; set; } = PairingSegments.TranslatedOrLocked;
    public bool ModelCandidates { get; set; } = true;
    public bool ModelTargets { get; set; } = true;
    public bool ModelBaseForms { get; set; } = true;

    /// <summary>The most segments the model reads for candidates.</summary>
    public int ModelSegments { get; set; } = 1000;

    /// <summary>How many of the best candidates a run sends for targets and base forms.</summary>
    public int ModelTerms { get; set; } = 200;

    /// <summary>The Sources panel's steps open (#29): the sources, the languages and termbase, the options.</summary>
    public bool SourcesOpen { get; set; } = true;
    public bool LanguagesOpen { get; set; } = true;
    public bool OptionsOpen { get; set; }

    /// <summary>The Add sources window's tab shown last (#29): "studio", "cloud" or "files".</summary>
    public string AddTab { get; set; } = "studio";

    /// <summary>Fields chosen last time for adding, by field name; empty for none.</summary>
    public string ContextField { get; set; } = "";
    public string DefinitionField { get; set; } = "";
    public string StatusField { get; set; } = "";
    public string StatusValue { get; set; } = "";

    /// <summary>
    /// The person's stop words (#47), by two-letter language code in lower case: words added to the language's list and
    /// words taken out of it.  A language with no list of its own changes the frequent short words of its sources.
    /// </summary>
    public Dictionary<string, StopWordChanges> StopWords { get; set; } = [];

    /// <summary>The extraction file open when vocabula closed, reopened at start; empty for the one kept in the autosave (#49).</summary>
    public string Current { get; set; } = "";

    /// <summary>The extraction files opened or saved last, newest first (#49).</summary>
    public List<string> Recent { get; set; } = [];
}

/// <summary>A language's stop words as the person changed them (#47), in lower case.</summary>
public sealed class StopWordChanges
{
    public List<string> Added { get; set; } = [];
    public List<string> Removed { get; set; } = [];
}

/// <summary>A source added to the Extract workspace: a file or a Studio project, with the languages it has.</summary>
public sealed class ExtractionSource
{
    private ExtractionSource(string path, SourceKind kind, string name, IReadOnlyList<string> sourceLanguages, IReadOnlyList<string> targetLanguages, StudioProject? project, Cloud.CloudProjectCopy? cloud = null)
    {
        Cloud = cloud;
        Path = path;
        Kind = kind;
        Name = name;
        SourceLanguages = sourceLanguages;
        TargetLanguages = targetLanguages;
        Project = project;
    }

    public string Path { get; }
    public SourceKind Kind { get; }
    public string Name { get; }

    /// <summary>The languages the source can be read in; empty for a document, whose language the person chooses.</summary>
    public IReadOnlyList<string> SourceLanguages { get; }

    /// <summary>The languages its translations are in; empty for a document.</summary>
    public IReadOnlyList<string> TargetLanguages { get; }

    public StudioProject? Project { get; }

    /// <summary>A Trados Cloud project's files on this computer (#72); its <see cref="Path"/> is the project's address.</summary>
    public Cloud.CloudProjectCopy? Cloud { get; }

    /// <summary>A Trados Cloud project fetched for extraction (<see cref="Vocabula.Cloud.CloudProjects.FetchAsync"/>).</summary>
    public static ExtractionSource FromCloud(Cloud.CloudProjectCopy project) =>
        new(project.Address, SourceKind.CloudProject, project.Name, [project.SourceLanguage], project.TargetLanguages, null, project);

    /// <summary>Opens a file or project and reads its languages (a TMX is read through for them).</summary>
    public static ExtractionSource Open(string path)
    {
        var kind = SourceFiles.KindOf(path);
        var name = System.IO.Path.GetFileName(path);
        switch (kind)
        {
            case SourceKind.StudioProject or SourceKind.StudioPackage:
                var project = StudioProject.Open(path);
                return new(path, kind, project.Name, [project.SourceLanguage], project.TargetLanguages, project);
            case SourceKind.Sdlxliff:
                var (source, target) = SdlxliffReader.Languages(path);
                return new(path, kind, name, [source], target is null ? [] : [target], null);
            case SourceKind.Tmx:
                // Any language of a multilingual file can be the source or the target.
                var languages = TmxReader.Languages(path);
                return new(path, kind, name, languages, languages, null);
            case SourceKind.Document:
                SourceFiles.MustExist(path);
                return new(path, kind, name, [], [], null);
            default:
                throw new SourceException(SourceError.NotASource, path);
        }
    }

    /// <summary>Whether the source can be read in this language (a document can be read in any).</summary>
    public bool Has(string source) => Kind == SourceKind.Document || SourceLanguages.Contains(source, StringComparer.OrdinalIgnoreCase);

    /// <summary>The source's segments in a language, with translations in <paramref name="target"/> where it has them.</summary>
    public IEnumerable<SourceSegment> Segments(string source, string? target)
    {
        var hasTarget = target is not null && TargetLanguages.Contains(target, StringComparer.OrdinalIgnoreCase);
        return Kind switch
        {
            SourceKind.StudioProject or SourceKind.StudioPackage => Project!.Segments(hasTarget ? TargetLanguages.First(t => string.Equals(t, target, StringComparison.OrdinalIgnoreCase)) : null),
            SourceKind.Sdlxliff => hasTarget ? SdlxliffReader.Read(Path) : SdlxliffReader.Read(Path).Select(s => s with { Target = null }),
            SourceKind.Tmx => TmxReader.Read(Path, source, hasTarget ? target : null),
            SourceKind.CloudProject => Cloud!.Segments(hasTarget ? target : null),
            _ => DocumentReader.Read(Path),
        };
    }
}

/// <summary>Where a candidate stands in review.</summary>
public enum ReviewState
{
    None,
    Accepted,
    Rejected,
    /// <summary>Added to the termbase.</summary>
    Added,
}

/// <summary>
/// A candidate as the Extract workspace shows it: the candidate, its pairing, where it stands in review, the term and
/// target as the person edited them, and the candidates merged into it.
/// </summary>
public sealed class CandidateRow(TermCandidate candidate, CandidatePairing? pairing)
{
    public TermCandidate Candidate { get; } = candidate;
    public CandidatePairing? Pairing { get; set; } = pairing;

    /// <summary>The candidate's number in its run, by rank from 1, for the Assistant's tools; kept until the next run.</summary>
    public int Number { get; init; }
    public ReviewState State { get; set; }

    /// <summary>The term as the person edited it, or null.</summary>
    public string? EditedTerm { get; set; }

    /// <summary>The target as the person edited it, or null.</summary>
    public string? EditedTarget { get; set; }

    /// <summary>Candidates merged into this one: their terms go into the entry as synonyms.</summary>
    public List<CandidateRow> Merged { get; } = [];

    public string Term => EditedTerm ?? Candidate.Entry;
    public string? Target => EditedTarget ?? Pairing?.Preferred?.Entry;

    /// <summary>Already in the termbase, and not translated differently there.</summary>
    public bool KnownOnly => Candidate.Known is not null && Pairing?.DifferentFromTermbase != true;
}

/// <summary>The review at one moment: each row with its state, edits and merged rows, in the list's order.</summary>
public sealed record ReviewSnapshot(IReadOnlyList<(CandidateRow Row, ReviewState State, string? Term, string? Target, List<CandidateRow> Merged)> Rows);

/// <summary>Which part of a run is under way, for the progress line.</summary>
public enum RunStage
{
    Reading,
    Candidates,
    ModelCandidates,
    Pairing,
    ModelTargets,
    ModelBaseForms,
    Definitions,
}

/// <summary>
/// One extraction in the Extract workspace (#16): the sources, the languages, the termbase to compare with and add to,
/// a run (reading, statistics, the model steps, pairing) and its candidates under review.  Nothing here is WPF, so the
/// tests drive it as the workspace does.  Results are kept until the next run or until vocabula closes.
/// </summary>
public sealed class ExtractionSession(AssistantSettings assistant, ExtractOptions options, Func<ChatProviderOptions, IChatProvider>? factory = null)
{
    private List<SourceSegment> _segments = [];
    private string _readFor = "";

    public List<ExtractionSource> Sources { get; } = [];
    public ExtractOptions Options { get; } = options;

    public string? SourceLanguage { get; set; }

    /// <summary>The target language, or null for a single-language run.</summary>
    public string? TargetLanguage { get; set; }

    /// <summary>The termbase to compare with and add to, or null.</summary>
    public TtbTermbase? Termbase { get; set; }

    public IReadOnlyList<SourceSegment> Segments => _segments;
    public List<CandidateRow> Rows { get; } = [];

    /// <summary>The model of the last run or request, with what it has cost; null before one.</summary>
    public ExtractionModel? Model
    {
        get => _model;
        private set
        {
            // What the model it replaces used stays in the extraction's total (#49).
            if (_model is not null && !ReferenceEquals(_model, value))
            {
                _spentBefore += _model.Spent.Usage;
                _costBefore += _model.Spent.Cost;
            }
            _model = value;
        }
    }

    private ExtractionModel? _model;
    private TokenUsage _spentBefore;
    private decimal _costBefore;
    private bool _readAgain;

    /// <summary>What the AI model has used and cost in this extraction in all, across runs and saves (#49).</summary>
    public (TokenUsage Usage, decimal Cost) SpentInAll =>
        (_spentBefore + (_model?.Spent.Usage ?? default), _costBefore + (_model?.Spent.Cost ?? 0));

    /// <summary>The file the extraction is kept in, or null for one not saved to a file of its own (#49).</summary>
    public string? FilePath { get; set; }

    /// <summary>The sources changed since the extraction was saved; the next run reads them again (#49).</summary>
    public IReadOnlyList<string> ChangedSources { get; private set; } = [];

    /// <summary>Whether there is anything to lose: candidates, or sources added.</summary>
    public bool HasWork => Rows.Count > 0 || Sources.Count > 0;

    /// <summary>New extraction (#49): no sources, languages, termbase, candidates, file or cost.</summary>
    public void Clear()
    {
        Sources.Clear();
        Rows.Clear();
        Reports.Clear();
        _segments = [];
        _readFor = "";
        _model = null;
        _spentBefore = default;
        _costBefore = 0;
        _readAgain = false;
        Plan = [];
        SourceLanguage = TargetLanguage = null;
        Termbase = null;
        FilePath = null;
        ChangedSources = [];
    }

    /// <summary>
    /// An extraction opened (#49): its segments as they were read, its rows, and what it had cost.  The sources and
    /// languages are set first, so the segments count as read for them; sources changed since are read again by the
    /// next run.
    /// </summary>
    internal void Restore(List<SourceSegment> segments, IEnumerable<CandidateRow> rows, TokenUsage spent, decimal cost, IReadOnlyList<string> changed)
    {
        _segments = segments;
        _readFor = ReadKey();
        Rows.Clear();
        Rows.AddRange(rows);
        Reports.Clear();
        Plan = [];
        _model = null;
        _spentBefore = spent;
        _costBefore = cost;
        ChangedSources = changed;
        _readAgain = changed.Count > 0;
        Recompare();
    }

    /// <summary>Known terms and translations compared again with the termbase as it is now (after opening, or choosing another).</summary>
    public void Recompare()
    {
        var all = Rows.SelectMany(r => r.Merged.Prepend(r)).ToList();
        MarkKnown(all.Select(r => r.Candidate).ToList(), SourceCulture);
        if (TargetCulture is { } target) CompareTargets(all.Select(r => r.Pairing).OfType<CandidatePairing>().ToList(), target);
    }

    /// <summary>What each model step did in the last run.</summary>
    public List<StepReport> Reports { get; } = [];

    /// <summary>The Assistant's settings: the model, its prices, the currency and the spending limit.</summary>
    public AssistantSettings AssistantSettings => assistant;

    /// <summary>Whether the model is on this computer, so its requests cost nothing.</summary>
    public bool ModelIsLocal => assistant.IsLocal;

    /// <summary>Whether a model can be used: one is chosen, and it has a key or is on this computer.</summary>
    public bool ModelReady => assistant.HasKey && assistant.Model.Trim().Length > 0;

    /// <summary>The languages the sources can be read in, the source languages of bilingual files first.</summary>
    public IReadOnlyList<string> SourceLanguages => Distinct(Sources.SelectMany(s => s.SourceLanguages));

    public IReadOnlyList<string> TargetLanguages =>
        Distinct(Sources.SelectMany(s => s.TargetLanguages).Where(t => !string.Equals(t, SourceLanguage, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The languages a new termbase for these sources starts with: their source languages, then their targets.</summary>
    public IReadOnlyList<string> LanguagesForNewTermbase => Distinct(Sources.SelectMany(s => s.SourceLanguages.Concat(s.TargetLanguages)));

    private static List<string> Distinct(IEnumerable<string> codes) => codes.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public CultureInfo SourceCulture => Culture(SourceLanguage);
    public CultureInfo? TargetCulture => TargetLanguage is null ? null : Culture(TargetLanguage);

    private static CultureInfo Culture(string? code) =>
        code is null ? CultureInfo.InvariantCulture : MultiTermLocales.ToCulture(code) ?? CultureInfo.InvariantCulture;

    // ---- Reading ----

    /// <summary>Reads the sources' segments in the languages chosen; kept until the sources or languages change.</summary>
    public IReadOnlyList<SourceSegment> Read(CancellationToken cancel = default)
    {
        var key = ReadKey();
        if (key == _readFor) return _segments;
        var segments = new List<SourceSegment>();
        if (SourceLanguage is { } source)
        {
            foreach (var s in Sources.Where(s => s.Has(source)))
            {
                foreach (var segment in s.Segments(source, TargetLanguage))
                {
                    cancel.ThrowIfCancellationRequested();
                    segments.Add(segment);
                }
            }
        }
        _segments = segments;
        _readFor = key;
        return segments;
    }

    private string ReadKey() => $"{SourceLanguage}|{TargetLanguage}|{string.Join("|", Sources.Select(s => s.Path))}";

    /// <summary>The sources or languages changed: the segments are read again before the next estimate or run.</summary>
    public void Forget() => _readFor = "";

    // ---- Estimates ----

    /// <summary>
    /// The run's estimate for the model steps switched on, from the segments read: candidates exactly, targets and base
    /// forms for <see cref="ExtractOptions.ModelTerms"/> terms from the segments' average length.
    /// </summary>
    public List<StepEstimate> EstimateRun()
    {
        if (!ModelReady) return [];
        var model = NewModel();
        var estimates = new List<StepEstimate>();
        if (Options.ModelCandidates) estimates.Add(model.EstimateCandidates(_segments, SourceCulture));
        var terms = Math.Max(0, Options.ModelTerms);
        if (TargetLanguage is not null && Options.ModelTargets && terms > 0)
            estimates.Add(model.RoughEstimate(ExtractionStep.Targets, terms, AverageLength()));
        if (Options.ModelBaseForms && terms > 0)
            estimates.Add(model.RoughEstimate(ExtractionStep.BaseForms, TargetLanguage is null ? terms : terms * 2, 0));
        return estimates;
    }

    private double AverageLength() =>
        _segments.Count == 0 ? 0 : _segments.Average(s => s.Source.Length + (s.Target?.Length ?? 0));

    /// <summary>The estimate for asking the model about chosen rows: targets (when paired) and base forms, or definitions.</summary>
    public List<StepEstimate> EstimateFor(IReadOnlyList<CandidateRow> rows, bool definitions)
    {
        if (!ModelReady || rows.Count == 0) return [];
        var model = NewModel();
        var candidates = rows.Select(r => r.Candidate).ToList();
        if (definitions) return [model.EstimateDefinitions(candidates, _segments, SourceCulture)];
        var estimates = new List<StepEstimate>();
        var pairings = rows.Select(r => r.Pairing).OfType<CandidatePairing>().ToList();
        if (TargetCulture is { } target && pairings.Count > 0) estimates.Add(model.EstimateTargets(pairings, _segments, SourceCulture, target));
        estimates.Add(model.EstimateBaseForms(candidates, pairings.Count > 0 ? pairings : null, SourceCulture, TargetCulture));
        return estimates;
    }

    private ExtractionModel NewModel() => new(assistant, factory, new ExtractionModelOptions { MaxSegments = Math.Max(1, Options.ModelSegments) });

    // ---- The run ----

    /// <summary>The steps of the operation under way or done last, in order (#28); set as each operation starts.</summary>
    public IReadOnlyList<RunStage> Plan { get; private set; } = [];

    /// <summary>
    /// The steps a run will take as the sources and options stand: reading and the statistics always; the model's
    /// candidates, targets and base forms when a model is ready and the step is on (targets only with a target
    /// language, targets and base forms only when terms are sent); pairing with a target language.  In the order
    /// <see cref="RunAsync"/> takes them.
    /// </summary>
    public IReadOnlyList<RunStage> PlannedRun()
    {
        var model = ModelReady;
        var sent = Options.ModelTerms > 0;
        var plan = new List<RunStage> { RunStage.Reading, RunStage.Candidates };
        if (model && Options.ModelCandidates) plan.Add(RunStage.ModelCandidates);
        if (TargetLanguage is not null) plan.Add(RunStage.Pairing);
        if (model && sent && TargetLanguage is not null && Options.ModelTargets) plan.Add(RunStage.ModelTargets);
        if (model && sent && Options.ModelBaseForms) plan.Add(RunStage.ModelBaseForms);
        return plan;
    }

    /// <summary>The steps asking about chosen rows takes: targets when some rows are paired in a bilingual run, then base forms.</summary>
    public IReadOnlyList<RunStage> PlannedAsk(IReadOnlyList<CandidateRow> rows) =>
        TargetLanguage is not null && rows.Any(r => r.Pairing is not null) ? [RunStage.ModelTargets, RunStage.ModelBaseForms] : [RunStage.ModelBaseForms];

    /// <summary>
    /// A run: the segments, candidates by statistics, then (with a model ready and switched on) the model's candidates,
    /// the termbase's known terms marked, pairing, and the model's targets and base forms for the best
    /// <see cref="ExtractOptions.ModelTerms"/>.  The heavy steps run off the interface thread.  Stop during reading or
    /// the statistics ends the run with nothing; a model step stopped by Stop or by the spending limit ends the model's
    /// part of the run, and the rest (marking known terms, pairing) goes on with what there is.
    /// </summary>
    public async Task RunAsync(IProgress<(RunStage Stage, int Done, int Total)>? progress, CancellationToken cancel)
    {
        Plan = PlannedRun();
        // The review so far, to carry over to the candidates found again (#49).
        var reviewed = Rows.SelectMany(r => r.Merged.Prepend(r))
            .Where(r => r.State != ReviewState.None || r.EditedTerm is not null || r.EditedTarget is not null)
            .GroupBy(r => r.Candidate.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        Rows.Clear();
        Reports.Clear();
        if (_readAgain)
        {
            // Sources changed since the extraction was saved are read again now.
            Forget();
            _readAgain = false;
            ChangedSources = [];
        }
        // Translation memory matches (#64) belong to the run they were looked up for.
        _segments.RemoveAll(MemoryLookup.IsMatch);
        var source = SourceCulture;
        var target = TargetCulture;
        progress?.Report((RunStage.Reading, 0, 0));
        var segments = await Task.Run(() => Read(cancel), cancel);
        // Nothing to read in the source language (#9): no statistics, and nothing is sent to the model.
        if (segments.Count == 0) return;

        progress?.Report((RunStage.Candidates, 0, 0));
        var candidateOptions = new CandidateOptions
        {
            MinFrequency = Math.Max(1, Options.MinFrequency),
            MaxWords = Math.Clamp(Options.MaxWords, 1, 6),
            StopWords = StopWordsFor(source),
        };
        var candidates = await Task.Run(() => CandidateExtractor.Extract(segments, source, candidateOptions, cancel), cancel);

        Model = ModelReady && (Options.ModelCandidates || Options.ModelTargets || Options.ModelBaseForms) ? NewModel() : null;
        var stopped = false;
        if (Model is not null && Options.ModelCandidates)
            stopped = Ended(await Model.FindCandidatesAsync(candidates, segments, source, Stage(progress, RunStage.ModelCandidates), cancel));

        MarkKnown(candidates, source);
        List<CandidatePairing>? pairings = null;
        if (target is not null)
        {
            progress?.Report((RunStage.Pairing, 0, 0));
            var pairingOptions = new PairingOptions { Segments = Options.Segments, MaxWords = candidateOptions.MaxWords };
            pairings = await Task.Run(() => TermPairing.Pair(segments, candidates, target, pairingOptions, CancellationToken.None));
            CompareTargets(pairings, target);
        }

        var best = Math.Max(0, Options.ModelTerms);
        if (Model is not null && !stopped && pairings is not null && target is not null && Options.ModelTargets && best > 0)
            stopped = Ended(await Model.FindTargetsAsync(pairings.Take(best).ToList(), segments, source, target, Stage(progress, RunStage.ModelTargets), cancel));
        if (Model is not null && !stopped && Options.ModelBaseForms && best > 0)
            Ended(await Model.FindBaseFormsAsync(candidates.Take(best).ToList(), pairings?.Take(best).ToList(), source, target, Stage(progress, RunStage.ModelBaseForms), cancel));
        if (pairings is not null) CompareTargets(pairings, target!);

        for (var i = 0; i < candidates.Count; i++)
        {
            var row = new CandidateRow(candidates[i], pairings?[i]) { Number = i + 1 };
            if (reviewed.TryGetValue(candidates[i].Key, out var before))
            {
                row.State = before.State;
                row.EditedTerm = before.EditedTerm;
                row.EditedTarget = before.EditedTarget;
            }
            Rows.Add(row);
        }
    }

    /// <summary>Keeps a step's report; true when it ended the model's part of the run (the limit, or Stop).</summary>
    private bool Ended(StepReport report)
    {
        Reports.Add(report);
        return report.End != StepEnd.Done;
    }

    private static IProgress<(int Done, int Total)>? Stage(IProgress<(RunStage Stage, int Done, int Total)>? progress, RunStage stage) =>
        progress is null ? null : new Progress<(int Done, int Total)>(p => progress.Report((stage, p.Done, p.Total)));

    /// <summary>The termbase's index for a language: the same code, or else the same language.</summary>
    public TermIndex? IndexFor(string? code)
    {
        if (Termbase is null || code is null) return null;
        var culture = Culture(code);
        return Termbase.Indexes.FirstOrDefault(i => string.Equals(i.Locale, code, StringComparison.OrdinalIgnoreCase)
                   || MultiTermLocales.ToCulture(i.Locale)?.Name.Equals(culture.Name, StringComparison.OrdinalIgnoreCase) == true)
            ?? Termbase.Indexes.FirstOrDefault(i => MultiTermLocales.ToCulture(i.Locale)?.TwoLetterISOLanguageName == culture.TwoLetterISOLanguageName);
    }

    private void MarkKnown(List<TermCandidate> candidates, CultureInfo source)
    {
        if (IndexFor(SourceLanguage) is { } index) CandidateExtractor.MarkKnown(candidates, Termbase!.TermList(index.Id).SearchIndex(matchAccents: false));
    }

    private void CompareTargets(List<CandidatePairing> pairings, CultureInfo target)
    {
        if (IndexFor(TargetLanguage) is { } index) TermPairing.CompareWithTermbase(pairings, Termbase!.TermList(index.Id));
    }

    // ---- Stop words (#47) ----

    private static string LanguageKey(CultureInfo culture) => culture.TwoLetterISOLanguageName.ToLowerInvariant();

    /// <summary>
    /// The list a language's changes are made to: its own list, or without one the short words found in many of the
    /// segments read (none before a run).
    /// </summary>
    public IReadOnlySet<string> StopWordBaseline(CultureInfo culture) =>
        Terminology.Extraction.StopWords.HasList(culture)
            ? Terminology.Extraction.StopWords.For(culture)
            : Terminology.Extraction.StopWords.Frequent(_segments.Select(s => s.Source).ToList(), culture);

    /// <summary>The person's changes to a language's list, or none.</summary>
    public StopWordChanges StopWordChangesFor(CultureInfo culture) =>
        Options.StopWords.TryGetValue(LanguageKey(culture), out var changes) ? changes : new StopWordChanges();

    /// <summary>The stop words a run uses for a language: the baseline with the person's changes.</summary>
    public IReadOnlySet<string> StopWordsFor(CultureInfo culture)
    {
        var changes = StopWordChangesFor(culture);
        return Terminology.Extraction.StopWords.Apply(StopWordBaseline(culture), changes.Added, changes.Removed, culture);
    }

    /// <summary>
    /// Keeps a language's stop words as the person left them: what is not in the baseline as added, what the baseline
    /// has and they took out as removed.  No changes leaves no entry.
    /// </summary>
    public void SetStopWords(CultureInfo culture, IEnumerable<string> words)
    {
        var baseline = StopWordBaseline(culture);
        var wanted = words.Select(w => Terminology.Extraction.StopWords.Normalise(w, culture)).Where(w => w.Length > 0).ToHashSet(StringComparer.Ordinal);
        var changes = new StopWordChanges
        {
            Added = [.. wanted.Where(w => !baseline.Contains(w)).Order(StringComparer.Create(culture, false))],
            Removed = [.. baseline.Where(w => !wanted.Contains(w)).Order(StringComparer.Create(culture, false))],
        };
        if (changes.Added.Count == 0 && changes.Removed.Count == 0) Options.StopWords.Remove(LanguageKey(culture));
        else Options.StopWords[LanguageKey(culture)] = changes;
    }

    /// <summary>
    /// Reject as stop words: the words of the rows become stop words of the source language, the rows are rejected,
    /// and the candidates not yet reviewed that now start or end with a stop word leave the list.  Returns how many left.
    /// </summary>
    public int RejectAsStopWords(IReadOnlyList<CandidateRow> rows)
    {
        var culture = SourceCulture;
        var words = rows.SelectMany(r => Terminology.Extraction.StopWords.WordsOf(r.Candidate.Text, culture)).ToList();
        if (words.Count == 0) return 0;
        SetStopWords(culture, StopWordsFor(culture).Concat(words));
        foreach (var row in rows) row.State = ReviewState.Rejected;
        return RemoveStopWordRows();
    }

    /// <summary>
    /// Takes out of the list the candidates not yet reviewed that start or end with one of the source language's stop
    /// words as they now stand, as a run with them would; reviewed ones stay.  Returns how many left.
    /// </summary>
    public int RemoveStopWordRows()
    {
        var culture = SourceCulture;
        var stop = StopWordsFor(culture);
        return Rows.RemoveAll(r => r.State == ReviewState.None && Terminology.Extraction.StopWords.StartsOrEnds(r.Candidate.Text, stop, culture));
    }

    // ---- The AI model on the current list (#47) ----

    /// <summary>Whether the AI model steps can run on the list as it stands: a run was made, a model is ready and a step is on.</summary>
    public bool CanRunModel => ModelReady && Rows.Count > 0 && _segments.Count > 0 && PlannedModelRun().Count > 0;

    /// <summary>
    /// The steps the AI model takes on the current list: its candidates (then pairing them, with a target language),
    /// and targets and base forms for the best rows not rejected; those switched on in Options.
    /// </summary>
    public IReadOnlyList<RunStage> PlannedModelRun()
    {
        var plan = new List<RunStage>();
        var sent = Options.ModelTerms > 0;
        if (Options.ModelCandidates)
        {
            plan.Add(RunStage.ModelCandidates);
            if (TargetLanguage is not null) plan.Add(RunStage.Pairing);
        }
        if (sent && TargetLanguage is not null && Options.ModelTargets) plan.Add(RunStage.ModelTargets);
        if (sent && Options.ModelBaseForms) plan.Add(RunStage.ModelBaseForms);
        return plan;
    }

    /// <summary>The rows the AI model is asked about: the best <see cref="ExtractOptions.ModelTerms"/> not rejected or added.</summary>
    private List<CandidateRow> ModelRows() =>
        Rows.Where(r => r.State is not (ReviewState.Rejected or ReviewState.Added)).Take(Math.Max(0, Options.ModelTerms)).ToList();

    /// <summary>The estimate for the AI model steps on the current list.</summary>
    public List<StepEstimate> EstimateModelRun()
    {
        if (!ModelReady || Rows.Count == 0) return [];
        var model = NewModel();
        var estimates = new List<StepEstimate>();
        if (Options.ModelCandidates) estimates.Add(model.EstimateCandidates(_segments, SourceCulture));
        var rows = ModelRows();
        if (rows.Count == 0 || Options.ModelTerms <= 0) return estimates;
        var pairings = rows.Select(r => r.Pairing).OfType<CandidatePairing>().ToList();
        if (TargetCulture is { } target && Options.ModelTargets && pairings.Count > 0)
            estimates.Add(model.EstimateTargets(pairings, _segments, SourceCulture, target));
        if (Options.ModelBaseForms)
            estimates.Add(model.EstimateBaseForms(rows.Select(r => r.Candidate).ToList(), pairings.Count > 0 ? pairings : null, SourceCulture, TargetCulture));
        return estimates;
    }

    /// <summary>
    /// The AI model steps on the list as it stands, for a list made by statistics alone and cleaned of stop words: the
    /// sources aren't read again and the review is kept.  The model's candidates join the list (new ones are paired);
    /// then targets and base forms for the best rows not rejected.  Stop or the spending limit ends it with what there is.
    /// </summary>
    public async Task RunModelAsync(IProgress<(RunStage Stage, int Done, int Total)>? progress, CancellationToken cancel)
    {
        Plan = PlannedModelRun();
        Reports.Clear();
        var source = SourceCulture;
        var target = TargetCulture;
        var segments = _segments;
        Model = NewModel();
        var stopped = false;
        if (Options.ModelCandidates)
        {
            var byCandidate = Rows.ToDictionary(r => r.Candidate);
            var candidates = Rows.Select(r => r.Candidate).ToList();
            stopped = Ended(await Model.FindCandidatesAsync(candidates, segments, source, Stage(progress, RunStage.ModelCandidates), cancel));
            var fresh = candidates.Where(c => !byCandidate.ContainsKey(c)).ToList();
            if (fresh.Count > 0)
            {
                MarkKnown(fresh, source);
                List<CandidatePairing>? pairings = null;
                if (target is not null)
                {
                    progress?.Report((RunStage.Pairing, 0, 0));
                    var pairingOptions = new PairingOptions { Segments = Options.Segments, MaxWords = Math.Clamp(Options.MaxWords, 1, 6) };
                    pairings = await Task.Run(() => TermPairing.Pair(segments, fresh, target, pairingOptions, CancellationToken.None));
                    CompareTargets(pairings, target);
                }
                var next = Rows.Max(r => r.Number) + 1;
                for (var i = 0; i < fresh.Count; i++) byCandidate[fresh[i]] = new CandidateRow(fresh[i], pairings?[i]) { Number = next++ };
            }
            // The list in the new ranking.
            Rows.Clear();
            Rows.AddRange(candidates.Where(byCandidate.ContainsKey).Select(c => byCandidate[c]));
        }

        var rows = ModelRows();
        var sent = rows.Select(r => r.Pairing).OfType<CandidatePairing>().ToList();
        if (!stopped && target is not null && Options.ModelTargets && sent.Count > 0)
            stopped = Ended(await Model.FindTargetsAsync(sent, segments, source, target, Stage(progress, RunStage.ModelTargets), cancel));
        if (!stopped && Options.ModelBaseForms && rows.Count > 0)
            Ended(await Model.FindBaseFormsAsync(rows.Select(r => r.Candidate).ToList(), sent.Count > 0 ? sent : null, source, target, Stage(progress, RunStage.ModelBaseForms), cancel));
        if (target is not null && sent.Count > 0) CompareTargets(sent, target);
    }

    // ---- Asking the model about chosen rows ----

    /// <summary>Targets (when paired) and base forms for the rows chosen in review.</summary>
    public async Task<List<StepReport>> AskAboutAsync(IReadOnlyList<CandidateRow> rows, IProgress<(RunStage Stage, int Done, int Total)>? progress, CancellationToken cancel)
    {
        Plan = PlannedAsk(rows);
        Model ??= NewModel();
        var reports = new List<StepReport>();
        var pairings = rows.Select(r => r.Pairing).OfType<CandidatePairing>().ToList();
        if (TargetCulture is { } target && pairings.Count > 0)
        {
            var report = await Model.FindTargetsAsync(pairings, _segments, SourceCulture, target, Stage(progress, RunStage.ModelTargets), cancel);
            reports.Add(report);
            if (report.End != StepEnd.Done) return reports;
            CompareTargets(pairings, target);
        }
        reports.Add(await Model.FindBaseFormsAsync(rows.Select(r => r.Candidate).ToList(), pairings.Count > 0 ? pairings : null,
            SourceCulture, TargetCulture, Stage(progress, RunStage.ModelBaseForms), cancel));
        return reports;
    }

    /// <summary>
    /// Translation memory matches for rows (#64): the accepted matches become segments at the end, the rows are paired
    /// on them (a row keeps its pairing when the matches give it no translation), and, when <paramref name="useModel"/>
    /// and a model is ready, the model's targets step runs on the rows paired with matches.  Returns the model's report,
    /// or null when it didn't run, and how many rows got a translation.
    /// </summary>
    public async Task<(StepReport? Report, int Translated)> AddMemoryMatchesAsync(IReadOnlyList<CandidateRow> rows,
        IReadOnlyList<(TermCandidate Candidate, MemoryMatch Match)> accepted, bool useModel, IProgress<(RunStage Stage, int Done, int Total)>? progress,
        CancellationToken cancel)
    {
        if (TargetCulture is not { } target || accepted.Count == 0) return (null, 0);
        var matches = MemoryLookup.AddMatches(_segments, accepted);
        var looked = rows.Where(r => matches.ContainsKey(r.Candidate)).ToList();
        var options = new PairingOptions { Segments = Options.Segments, MaxWords = Math.Clamp(Options.MaxWords, 1, 6) };
        var pairings = await Task.Run(() => MemoryLookup.Pair(_segments, looked.Select(r => r.Candidate).ToList(), matches, target, options, cancel), cancel);
        for (var i = 0; i < looked.Count; i++)
            if (looked[i].Pairing is not { Preferred: not null } || pairings[i].Preferred is not null) looked[i].Pairing = pairings[i];
        StepReport? report = null;
        var forModel = looked.Select(r => r.Pairing).OfType<CandidatePairing>().Where(p => p.PairedSegments.Count > 0).ToList();
        if (useModel && ModelReady && forModel.Count > 0)
        {
            Plan = [RunStage.ModelTargets];
            Model ??= NewModel();
            report = await Model.FindTargetsAsync(forModel, _segments, SourceCulture, target, Stage(progress, RunStage.ModelTargets), cancel);
            Reports.Add(report);
            MemoryLookup.Mark(forModel, _segments);
        }
        CompareTargets(looked.Select(r => r.Pairing).OfType<CandidatePairing>().ToList(), target);
        return (report, looked.Count(r => r.Pairing?.Preferred is not null));
    }

    /// <summary>Draft definitions for the rows chosen.</summary>
    public async Task<StepReport> DraftDefinitionsAsync(IReadOnlyList<CandidateRow> rows, IProgress<(RunStage Stage, int Done, int Total)>? progress, CancellationToken cancel)
    {
        Plan = [RunStage.Definitions];
        Model ??= NewModel();
        return await Model.DraftDefinitionsAsync(rows.Select(r => r.Candidate).ToList(), _segments, SourceCulture, Stage(progress, RunStage.Definitions), cancel);
    }

    // ---- Review ----

    /// <summary>The row with a number, or null.</summary>
    public CandidateRow? Row(int number) => Rows.FirstOrDefault(r => r.Number == number);

    /// <summary>The review as it stands (the rows, their states, edits and merges), for putting it back.</summary>
    public ReviewSnapshot Snapshot() => new([.. Rows.Select(r => (r, r.State, r.EditedTerm, r.EditedTarget, r.Merged.ToList()))]);

    /// <summary>Puts the review back as it was when the snapshot was taken.</summary>
    public void Restore(ReviewSnapshot snapshot)
    {
        Rows.Clear();
        foreach (var (row, state, term, target, merged) in snapshot.Rows)
        {
            row.State = state;
            row.EditedTerm = term;
            row.EditedTarget = target;
            row.Merged.Clear();
            row.Merged.AddRange(merged);
            Rows.Add(row);
        }
    }

    /// <summary>Merges rows into the first: the others' terms become its synonyms, and they leave the list.</summary>
    public CandidateRow? Merge(IReadOnlyList<CandidateRow> rows)
    {
        if (rows.Count < 2) return rows.FirstOrDefault();
        var keep = rows[0];
        foreach (var other in rows.Skip(1))
        {
            keep.Merged.Add(other);
            keep.Merged.AddRange(other.Merged);
            other.Merged.Clear();
            Rows.Remove(other);
        }
        return keep;
    }

    /// <summary>
    /// The entries for the accepted rows: the source term and its merged synonyms, the target when there is one, and
    /// the fields chosen: the first context at the source term, the draft definition, and the status at each term.
    /// Fields the definition doesn't place there are left out.  Rows already in the termbase without a different
    /// translation aren't added.
    /// </summary>
    public List<(CandidateRow Row, Entry Entry)> EntriesToAdd()
    {
        var result = new List<(CandidateRow, Entry)>();
        if (Termbase is null || IndexFor(SourceLanguage) is not { } sourceIndex) return result;
        var targetIndex = IndexFor(TargetLanguage);
        var definition = Termbase.Definition;
        var termFields = definition.TermLevel?.Children.Where(c => c.Level == StructureLevel.Field).Select(c => c.Name).ToHashSet() ?? [];
        var entryFields = definition.Structure.Children.Where(c => c.Level == StructureLevel.Field).Select(c => c.Name).ToHashSet();
        var indexFields = definition.IndexLevel?.Children.Where(c => c.Level == StructureLevel.Field).Select(c => c.Name).ToHashSet() ?? [];
        foreach (var row in Rows.Where(r => r.State == ReviewState.Accepted && !r.KnownOnly))
        {
            var entry = Entry.New();
            var source = entry.AddLanguage(sourceIndex.Name, sourceIndex.Locale);
            var term = source.AddTerm(row.Term);
            foreach (var synonym in row.Merged.Select(m => m.Term).Where(t => t != row.Term).Distinct()) AddStatus(source.AddTerm(synonym));
            AddStatus(term);
            if (Options.ContextField.Length > 0 && termFields.Contains(Options.ContextField) && row.Candidate.Occurrences.FirstOrDefault() is { } first)
                term.AddField(Options.ContextField, _segments[first.Segment].Source);
            if (Options.DefinitionField.Length > 0 && row.Candidate.Definition is { } draft)
            {
                if (indexFields.Contains(Options.DefinitionField)) source.AddField(Options.DefinitionField, draft.Text);
                else if (entryFields.Contains(Options.DefinitionField)) entry.AddField(Options.DefinitionField, draft.Text);
            }
            if (targetIndex is not null && row.Target is { Length: > 0 } targetText)
                AddStatus(entry.AddLanguage(targetIndex.Name, targetIndex.Locale).AddTerm(targetText));
            result.Add((row, entry));
        }
        return result;

        void AddStatus(TermGroup t)
        {
            if (Options.StatusField.Length > 0 && Options.StatusValue.Length > 0 && termFields.Contains(Options.StatusField))
                t.AddField(Options.StatusField, Options.StatusValue);
        }
    }
}
