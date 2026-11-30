using System.Globalization;
using System.Text.Json.Nodes;
using Vocabula.Ai.Extraction;
using Vocabula.Resources;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ai.Tools;

/// <summary>What the extraction tools need from the application: the Extract workspace's session and its panels.</summary>
public interface IExtractHost
{
    /// <summary>The Extract workspace's extraction, shared with the tools.</summary>
    ExtractionSession Session { get; }

    /// <summary>
    /// Runs work as the workspace does (busy, progress, the cost as it goes), without asking about the spending limit:
    /// the approval card has said it.  Stop in the workspace or the Assistant pane cancels it.
    /// </summary>
    Task RunAsync(Func<IProgress<(RunStage Stage, int Done, int Total)>, CancellationToken, Task> work, CancellationToken cancel);

    /// <summary>The workspace's panels draw the session again (sources, languages, termbase, options, candidates).</summary>
    void Refresh();

    /// <summary>The Studio projects in each Studio version's projects list on this computer.</summary>
    IReadOnlyList<StudioProjectInfo> StudioProjects { get; }

    /// <summary>Whether a run or a request to the model is under way in the workspace.</summary>
    bool IsBusy { get; }

    /// <summary>The termbase a tool's session has, as the terminology tools know it, or null.</summary>
    HostTermbase? HostTermbaseOf(TtbTermbase? termbase);

    /// <summary>The Trados Cloud accounts set up, and the default one (#72).</summary>
    IReadOnlyList<Cloud.CloudAccount> CloudAccounts { get; }
    Cloud.CloudAccount? DefaultCloudAccount { get; }

    /// <summary>An account's Trados Cloud projects.</summary>
    Task<IReadOnlyList<Cloud.CloudProject>> CloudProjectsAsync(Cloud.CloudAccount account, CancellationToken cancel);

    /// <summary>Adds Trados Cloud projects as sources as the Sources panel does: their files fetched, the problems as sentences.</summary>
    Task<(IReadOnlyList<ExtractionSource> Added, IReadOnlyList<string> Problems)> AddCloudProjectsAsync(Cloud.CloudAccount account, IReadOnlyList<Cloud.CloudProject> projects, CancellationToken cancel);
}

/// <summary>
/// The Assistant's tools for term extraction (#16, TDD 12.3): they work on the Extract workspace's own extraction, so
/// what one does the other shows.  Candidates are named by their numbers in the last run.  A call that would send
/// requests to a hosted AI model asks first, with the estimate; adding to a termbase always asks; reviewing changes only
/// the workspace and is listed with Revert.  Descriptions are for the model, in English; titles and approval sentences
/// are interface strings.
/// </summary>
public sealed class ExtractTools(ITermHost terms, IExtractHost host)
{
    /// <summary>The most candidates in one list.</summary>
    public const int MaxList = 50;

    /// <summary>The most segments get_candidate gives.</summary>
    public const int MaxSegments = 10;

    /// <summary>The candidates a run returns to the model.</summary>
    public const int RunList = 25;

    private ExtractionSession Session => host.Session;

    public IReadOnlyList<AssistantTool> All() =>
    [
        GetExtraction(), AddSources(), SetExtraction(), RunExtraction(), ListCandidates(), GetCandidate(), ReviewCandidates(),
        AskModel(), AddAccepted(),
    ];

    private static ToolOutcome Error(string text) => new(text, true);

    private static string Json(JsonNode node) => node.ToJsonString();

    private static readonly JsonObject NumbersArg = Schema.Array(Schema.Integer(null), "Candidate numbers from list_candidates or run_extraction");

    // ---- Reading ----

    private AssistantTool GetExtraction() => new()
    {
        Name = "get_extraction",
        Title = () => Strings.Asst_Tool_GetExtraction,
        Description = "The term extraction in vocabula's Extract workspace now: its sources with their languages, the source and target language, the termbase it compares with and adds to, the options, whether an AI model is set up for it, and the last run's candidates counted by review state, its step reports and its cost. Call this first when the person asks about extracting terms.",
        Schema = Schema.Object(),
        Group = ToolGroups.Extraction,
        Run = (_, _) => Task.FromResult(new ToolOutcome(Json(State()))),
    };

    private JsonObject State()
    {
        var o = Session.Options;
        var tb = host.HostTermbaseOf(Session.Termbase);
        var json = new JsonObject
        {
            ["sources"] = new JsonArray(Session.Sources.Select(s => (JsonNode)new JsonObject
            {
                ["name"] = s.Name,
                ["kind"] = s.Kind.ToString(),
                ["source_languages"] = new JsonArray(s.SourceLanguages.Select(l => (JsonNode)l).ToArray()),
                ["target_languages"] = new JsonArray(s.TargetLanguages.Select(l => (JsonNode)l).ToArray()),
            }).ToArray()),
            ["source_language"] = Session.SourceLanguage,
            ["target_language"] = Session.TargetLanguage,
            ["languages_available"] = new JsonObject
            {
                ["source"] = new JsonArray(Session.SourceLanguages.Select(l => (JsonNode)l).ToArray()),
                ["target"] = new JsonArray(Session.TargetLanguages.Select(l => (JsonNode)l).ToArray()),
            },
            ["termbase"] = tb is null ? null : new JsonObject { ["id"] = tb.Id, ["name"] = tb.Name },
            ["options"] = new JsonObject
            {
                ["min_frequency"] = o.MinFrequency,
                ["max_words"] = o.MaxWords,
                ["segments"] = o.Segments == PairingSegments.ApprovedOnly ? "approved_only" : "translated_or_locked",
                ["model_candidates"] = o.ModelCandidates,
                ["model_targets"] = o.ModelTargets,
                ["model_base_forms"] = o.ModelBaseForms,
                ["model_segments"] = o.ModelSegments,
                ["model_terms"] = o.ModelTerms,
            },
            ["model_ready"] = Session.ModelReady,
        };
        if (Session.Rows.Count > 0)
        {
            json["run"] = new JsonObject
            {
                ["segments"] = Session.Segments.Count,
                ["candidates"] = Session.Rows.Count,
                ["not_reviewed"] = Session.Rows.Count(r => r.State == ReviewState.None),
                ["accepted"] = Session.Rows.Count(r => r.State == ReviewState.Accepted),
                ["rejected"] = Session.Rows.Count(r => r.State == ReviewState.Rejected),
                ["added"] = Session.Rows.Count(r => r.State == ReviewState.Added),
                ["in_termbase"] = Session.Rows.Count(r => r.KnownOnly),
            };
            json["reports"] = new JsonArray(Session.Reports.Select(r => (JsonNode)ExtractionTexts.Report(r)).ToArray());
        }
        if (Session.Model is { } model && TokenCost.Line(model.Spent, "") is { Length: > 0 } cost) json["cost"] = cost;
        return json;
    }

    private static JsonObject Row(CandidateRow r) => new()
    {
        ["number"] = r.Number,
        ["term"] = r.Term,
        ["translation"] = r.Target,
        ["state"] = r.State.ToString().ToLowerInvariant(),
        ["occurrences"] = r.Candidate.Frequency,
        ["documents"] = r.Candidate.Documents,
        ["score"] = Math.Round(r.Candidate.CValue, 1),
        ["found_by"] = r.Candidate.Methods switch { CandidateMethods.Model => "model", CandidateMethods.Statistics => "statistics", _ => "both" },
        ["in_termbase"] = r.Candidate.Known is not null,
        ["translated_more_than_one_way"] = r.Pairing?.DifferentTranslations == true,
        ["different_from_termbase"] = r.Pairing?.DifferentFromTermbase == true,
    };

    private AssistantTool ListCandidates() => new()
    {
        Name = "list_candidates",
        Title = () => Strings.Asst_Tool_ListCandidates,
        Description = $"Candidates of the last extraction run, best first by default, up to {MaxList} at a time (offset for more). Filter by text in the term or translation, and by state: all, not_reviewed, accepted, rejected, added. Terms already in the termbase and not translated differently are left out unless include_in_termbase is true.",
        Schema = Schema.Object(
            ("filter", Schema.String(null), false),
            ("state", Schema.String(null, "all", "not_reviewed", "accepted", "rejected", "added"), false),
            ("include_in_termbase", Schema.Boolean(null), false),
            ("sort", Schema.String(null, "score", "occurrences", "documents", "term"), false),
            ("offset", Schema.Integer(null), false),
            ("limit", Schema.Integer(null), false)),
        Group = ToolGroups.Extraction,
        Check = _ => NoRun(),
        Run = (args, _) =>
        {
            if (NoRun() is { } none) return Task.FromResult(none);
            var filter = args.Str("filter") ?? "";
            var state = args.Str("state") ?? "all";
            var known = args.Bool("include_in_termbase", false);
            var rows = Session.Rows.Where(r =>
                (filter.Length == 0 || r.Term.Contains(filter, StringComparison.CurrentCultureIgnoreCase) || (r.Target ?? "").Contains(filter, StringComparison.CurrentCultureIgnoreCase))
                && (known || !r.KnownOnly)
                && state switch
                {
                    "not_reviewed" => r.State == ReviewState.None,
                    "accepted" => r.State == ReviewState.Accepted,
                    "rejected" => r.State == ReviewState.Rejected,
                    "added" => r.State == ReviewState.Added,
                    _ => true,
                });
            rows = (args.Str("sort") ?? "score") switch
            {
                "occurrences" => rows.OrderByDescending(r => r.Candidate.Frequency),
                "documents" => rows.OrderByDescending(r => r.Candidate.Documents),
                "term" => rows.OrderBy(r => r.Term, StringComparer.CurrentCultureIgnoreCase),
                _ => rows.OrderBy(r => r.Number),
            };
            var list = rows.ToList();
            var offset = Math.Max(0, args.Int("offset", 0));
            var limit = Math.Clamp(args.Int("limit", MaxList), 1, MaxList);
            var page = list.Skip(offset).Take(limit).ToList();
            return Task.FromResult(new ToolOutcome(Json(new JsonObject
            {
                ["total"] = list.Count,
                ["offset"] = offset,
                ["candidates"] = new JsonArray(page.Select(r => (JsonNode)Row(r)).ToArray()),
            }), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_CandidatesListed, page.Count, list.Count)));
        },
    };

    private ToolOutcome? NoRun() => Session.Rows.Count == 0
        ? Error("There are no candidates: the extraction hasn't been run. Add sources (add_extraction_sources), set the languages (set_extraction) and call run_extraction.")
        : null;

    private AssistantTool GetCandidate() => new()
    {
        Name = "get_candidate",
        Title = () => Strings.Asst_Tool_GetCandidate,
        Description = $"One candidate in full: its forms in the text with counts, its translations with their logDice scores and the segments each is used in, whether it is in the termbase and with which translations, its draft definition, and up to {MaxSegments} of its segments with their translations.",
        Schema = Schema.Object(("number", Schema.Integer("Candidate number"), true)),
        Group = ToolGroups.Extraction,
        Check = args => NoRun() ?? (Session.Row(args.Int("number", 0)) is null ? NoCandidate(args.Int("number", 0)) : null),
        Run = (args, _) =>
        {
            if (Session.Row(args.Int("number", 0)) is not { } r) return Task.FromResult(NoRun() ?? NoCandidate(args.Int("number", 0)));
            var json = Row(r);
            json["base_form_from_model"] = r.Candidate.BaseForm is not null;
            json["forms"] = new JsonArray(r.Candidate.Forms.Select(f => (JsonNode)new JsonObject { ["form"] = f.Form, ["count"] = f.Count }).ToArray());
            if (r.Merged.Count > 0) json["synonyms"] = new JsonArray(r.Merged.Select(m => (JsonNode)m.Term).ToArray());
            if (r.Pairing is { } p)
            {
                json["translations"] = new JsonArray(p.Suggestions.Select(s => (JsonNode)new JsonObject
                {
                    ["translation"] = s.Entry,
                    ["log_dice"] = s.LogDice is { } d ? Math.Round(d, 1) : null,
                    ["segments"] = s.Segments.Count,
                    ["found_by"] = s.Methods.HasFlag(CandidateMethods.Memory) ? "translation_memory" : s.Methods switch { CandidateMethods.Model => "model", CandidateMethods.Statistics => "statistics", _ => "both" },
                    ["preferred"] = s == p.Preferred,
                }).ToArray());
                json["segments_without_translation"] = p.Unmatched.Count;
                if (p.KnownTargets.Count > 0) json["termbase_translations"] = new JsonArray(p.KnownTargets.Select(t => (JsonNode)t.Text).ToArray());
            }
            if (r.Candidate.Known is { } known) json["termbase_term"] = known.Text;
            if (r.Candidate.Definition is { } d)
                json["draft_definition"] = new JsonObject { ["text"] = d.Text, ["from"] = d.From == DefinitionSource.Source ? "source" : "model" };
            json["segments"] = new JsonArray(r.Candidate.Occurrences.Select(o => o.Segment).Distinct().Take(MaxSegments).Select(s => (JsonNode)new JsonObject
            {
                ["document"] = Session.Segments[s].Document,
                ["source"] = Session.Segments[s].Source,
                ["translation"] = Session.Segments[s].Target,
            }).ToArray());
            return Task.FromResult(new ToolOutcome(Json(json), Summary: AssistantText.Data(r.Term)));
        },
    };

    private static ToolOutcome NoCandidate(int number) =>
        Error($"There is no candidate {number}. Use list_candidates for the numbers.");

    // ---- Setting up ----

    private AssistantTool AddSources() => new()
    {
        Name = "add_extraction_sources",
        Title = () => Strings.Asst_Tool_AddSources,
        Description = "Add sources to the extraction: paths of files (Studio .sdlproj, .sdlppx, .sdlrpx, .sdlxliff, .tmx, .txt, .docx, .xlsx, .pptx, .htm, .html, .xml) or of folders (searched for Studio projects), Trados Studio projects by name from the projects lists on this computer, and Trados Cloud projects by name (their files are downloaded, or kept from before when unchanged; cloud_account names the account, the default one when left out). remove takes sources out by name. Only use paths and names the person gave or get_extraction listed.",
        Schema = Schema.Object(
            ("paths", Schema.Array(Schema.String(null), null), false),
            ("studio_projects", Schema.Array(Schema.String(null), "Project names"), false),
            ("cloud_projects", Schema.Array(Schema.String(null), "Trados Cloud project names"), false),
            ("cloud_account", Schema.String("Trados Cloud account name"), false),
            ("remove", Schema.Array(Schema.String(null), "Source names"), false)),
        Group = ToolGroups.Extraction,
        Check = args => Busy(),
        Run = async (args, cancel) =>
        {
            if (Busy() is { } busy) return busy;
            var problems = new List<string>();
            foreach (var name in args.Strings("remove"))
                if (Session.Sources.RemoveAll(s => string.Equals(s.Name, name, StringComparison.CurrentCultureIgnoreCase)) == 0)
                    problems.Add($"No source is called {name}.");
            var paths = new List<string>();
            foreach (var given in args.Strings("paths"))
            {
                if (Directory.Exists(given)) paths.AddRange(StudioProjects.Scan(given));
                else paths.Add(given);
            }
            foreach (var name in args.Strings("studio_projects"))
            {
                var found = host.StudioProjects.Where(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)).ToList();
                if (found.Count == 0) problems.Add($"No Studio project is called {name}. The projects: {string.Join(", ", host.StudioProjects.Select(p => p.Name).Take(40))}.");
                paths.AddRange(found.Select(p => p.Path));
            }
            var added = 0;
            // Trados Cloud projects (#72), by name in the account.
            if (args.Strings("cloud_projects") is { Count: > 0 } cloudNames)
            {
                var accountName = args.Str("cloud_account");
                var account = accountName is null ? host.DefaultCloudAccount
                    : host.CloudAccounts.FirstOrDefault(a => string.Equals(a.Name.Trim(), accountName, StringComparison.CurrentCultureIgnoreCase));
                if (account is null)
                    problems.Add(host.CloudAccounts.Count == 0
                        ? "No Trados Cloud account is set up. The person adds one in Settings › Trados Cloud."
                        : $"There is no Trados Cloud account {accountName}. The accounts: {string.Join(", ", host.CloudAccounts.Select(a => a.Name))}.");
                else
                {
                    try
                    {
                        var all = await host.CloudProjectsAsync(account, cancel);
                        var wanted = new List<Cloud.CloudProject>();
                        foreach (var name in cloudNames)
                        {
                            var found = all.Where(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)).ToList();
                            if (found.Count == 0) problems.Add($"No Trados Cloud project is called {name}. The newest projects: {string.Join(", ", all.Select(p => p.Name).Take(40))}.");
                            wanted.AddRange(found.Take(1));
                        }
                        if (wanted.Count > 0)
                        {
                            var (cloudAdded, cloudProblems) = await host.AddCloudProjectsAsync(account, wanted, cancel);
                            added += cloudAdded.Count;
                            problems.AddRange(cloudProblems);
                        }
                    }
                    catch (Cloud.CloudException ex)
                    {
                        problems.Add(ex.Message);
                    }
                }
            }
            foreach (var path in paths)
            {
                if (Session.Sources.Any(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
                try
                {
                    Session.Sources.Add(ExtractionSource.Open(path));
                    added++;
                }
                catch (SourceException ex)
                {
                    problems.Add(ex.Message);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
                {
                    problems.Add($"{Path.GetFileName(path)} can't be read: {ex.Message}");
                }
            }
            Session.Forget();
            host.Refresh();
            var json = State();
            if (problems.Count > 0) json["problems"] = new JsonArray(problems.Select(p => (JsonNode)p).ToArray());
            return new ToolOutcome(Json(json), problems.Count > 0 && added == 0 && args.Strings("remove").Count == 0,
                string.Format(CultureInfo.CurrentCulture, Strings.Asst_SourcesAdded, added, Session.Sources.Count));
        },
    };

    private ToolOutcome? Busy() => host.IsBusy ? Error("The Extract workspace is busy with a run. Wait for it, or ask the person to stop it.") : null;

    private AssistantTool SetExtraction() => new()
    {
        Name = "set_extraction",
        Title = () => Strings.Asst_Tool_SetExtraction,
        Description = "Set the extraction's source language and target language (a code from get_extraction's languages_available; target none for one language), the termbase to compare with and add to (an id from list_termbases, or none), and options: min_frequency (fewest occurrences, 2), max_words (most words in a term, 5), segments (which Studio segments count for translations: translated_or_locked or approved_only), model_candidates, model_targets and model_base_forms (the AI model's steps), model_segments (most segments the model reads, 1000) and model_terms (best candidates sent for translations and base forms, 200). Only what is given changes.",
        Schema = Schema.Object(
            ("source_language", Schema.String(null), false),
            ("target_language", Schema.String(null), false),
            ("termbase", Schema.String(null), false),
            ("min_frequency", Schema.Integer(null), false),
            ("max_words", Schema.Integer(null), false),
            ("segments", Schema.String(null, "translated_or_locked", "approved_only"), false),
            ("model_candidates", Schema.Boolean(null), false),
            ("model_targets", Schema.Boolean(null), false),
            ("model_base_forms", Schema.Boolean(null), false),
            ("model_segments", Schema.Integer(null), false),
            ("model_terms", Schema.Integer(null), false)),
        Group = ToolGroups.Extraction,
        Check = args => Busy() ?? SetProblem(args),
        Run = (args, _) =>
        {
            if ((Busy() ?? SetProblem(args)) is { } problem) return Task.FromResult(problem);
            if (args.Str("source_language") is { } source) Session.SourceLanguage = Session.SourceLanguages.FirstOrDefault(l => l.Equals(source, StringComparison.OrdinalIgnoreCase)) ?? source;
            if (args.Str("target_language") is { } target)
                Session.TargetLanguage = target.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : Session.TargetLanguages.First(l => l.Equals(target, StringComparison.OrdinalIgnoreCase));
            if (args.Str("termbase") is { } tb)
                Session.Termbase = tb.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : terms.Termbases.First(t => t.Id == tb || t.Name.Equals(tb, StringComparison.CurrentCultureIgnoreCase)).Termbase;
            var o = Session.Options;
            o.MinFrequency = Math.Clamp(args.Int("min_frequency", o.MinFrequency), 1, 1000);
            o.MaxWords = Math.Clamp(args.Int("max_words", o.MaxWords), 1, 6);
            if (args.Str("segments") is { } segments) o.Segments = segments == "approved_only" ? PairingSegments.ApprovedOnly : PairingSegments.TranslatedOrLocked;
            o.ModelCandidates = args.Bool("model_candidates", o.ModelCandidates);
            o.ModelTargets = args.Bool("model_targets", o.ModelTargets);
            o.ModelBaseForms = args.Bool("model_base_forms", o.ModelBaseForms);
            o.ModelSegments = Math.Clamp(args.Int("model_segments", o.ModelSegments), 1, 1_000_000);
            o.ModelTerms = Math.Clamp(args.Int("model_terms", o.ModelTerms), 0, 1_000_000);
            Session.Forget();
            host.Refresh();
            return Task.FromResult(new ToolOutcome(Json(State()), Summary: Strings.Asst_ExtractionSet));
        },
    };

    private ToolOutcome? SetProblem(JsonObject args)
    {
        if (args.Str("source_language") is { } source && Session.SourceLanguages.Count > 0 && !Session.Sources.Any(s => s.Kind == SourceKind.Document)
            && !Session.SourceLanguages.Contains(source, StringComparer.OrdinalIgnoreCase))
            return Error($"The sources have no language {source}. They have: {string.Join(", ", Session.SourceLanguages)}.");
        if (args.Str("target_language") is { } target && !target.Equals("none", StringComparison.OrdinalIgnoreCase)
            && !Session.Sources.SelectMany(s => s.TargetLanguages).Contains(target, StringComparer.OrdinalIgnoreCase))
            return Error($"The sources have no target language {target}. They have: {string.Join(", ", Session.TargetLanguages)}, or none.");
        if (args.Str("termbase") is { } tb && !tb.Equals("none", StringComparison.OrdinalIgnoreCase)
            && !terms.Termbases.Any(t => t.Id == tb || t.Name.Equals(tb, StringComparison.CurrentCultureIgnoreCase)))
            return Error($"There is no open termbase {tb}. Use list_termbases for the ids.");
        return null;
    }

    // ---- Running ----

    /// <summary>Whether a run as set up now would send requests to a hosted AI model, which costs money.</summary>
    private bool RunCosts() =>
        Session.ModelReady && !Session.ModelIsLocal
        && (Session.Options.ModelCandidates || Session.Options.ModelTargets || Session.Options.ModelBaseForms);

    private AssistantTool RunExtraction() => new()
    {
        Name = "run_extraction",
        Title = () => Strings.Asst_Tool_RunExtraction,
        Description = $"Run the extraction as set up: candidates by statistics and, when switched on and set up, the AI model's candidates, translations and base forms. It replaces the last run's candidates and review. Returns the counts and the best {RunList} candidates. With a hosted AI model the person is shown the estimate and asked first.",
        Schema = Schema.Object(),
        Group = ToolGroups.Extraction,
        Costs = _ => RunCosts(),
        Check = _ => Busy() ?? RunProblem(),
        Describe = _ => RunDescription(),
        Run = async (_, cancel) =>
        {
            if ((Busy() ?? RunProblem()) is { } problem) return problem;
            try
            {
                await host.RunAsync((progress, token) => Session.RunAsync(progress, token), cancel);
            }
            finally
            {
                host.Refresh();
            }
            var json = State();
            json["best"] = new JsonArray(Session.Rows.Where(r => !r.KnownOnly).Take(RunList).Select(r => (JsonNode)Row(r)).ToArray());
            return new ToolOutcome(Json(json), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Ex_Done, Session.Rows.Count, Session.Segments.Count));
        },
    };

    private ToolOutcome? RunProblem()
    {
        if (Session.Sources.Count == 0) return Error("The extraction has no sources: add some with add_extraction_sources.");
        if (Session.SourceLanguage is null) return Error("No source language is set: set one with set_extraction.");
        return null;
    }

    /// <summary>The card's sentence: the sources, and the estimate (with the spending limit when it is over).</summary>
    private string RunDescription()
    {
        IReadOnlyList<StepEstimate> estimates;
        try
        {
            Session.Read();
            estimates = Session.EstimateRun();
        }
        catch (SourceException ex)
        {
            return ex.Message;
        }
        return string.Format(CultureInfo.CurrentCulture, Strings.Asst_Desc_RunExtraction, Session.Sources.Count) + " " + EstimateLine(estimates);
    }

    private string EstimateLine(IReadOnlyList<StepEstimate> estimates)
    {
        var settings = Session.AssistantSettings;
        var line = ExtractionTexts.Estimate(estimates, settings);
        if (settings.ExtractionLimit is { } limit && estimates.Sum(e => e.Cost ?? 0) > limit)
            line += " " + string.Format(CultureInfo.CurrentCulture, Strings.Asst_Desc_OverLimit, TokenCost.Amount(limit, settings.Currency));
        return line;
    }

    // ---- Review ----

    private AssistantTool ReviewCandidates() => new()
    {
        Name = "review_candidates",
        Title = () => Strings.Asst_Tool_ReviewCandidates,
        Description = "Review candidates by number: accept, reject, or clear (back to not reviewed); edit a candidate's term or translation; merge several candidates into the first given (the others' terms become its synonyms). Review only as the person asks; don't accept or reject on your own judgement without saying so.",
        Schema = Schema.Object(
            ("accept", NumbersArg, false),
            ("reject", NumbersArg, false),
            ("clear", NumbersArg, false),
            ("edits", Schema.Array(Schema.Nested(null,
                ("number", Schema.Integer(null), true),
                ("term", Schema.String(null), false),
                ("translation", Schema.String(null), false)), null), false),
            ("merge", NumbersArg, false)),
        Group = ToolGroups.Extraction,
        Check = args => Busy() ?? NoRun() ?? ReviewProblem(args),
        Run = (args, _) =>
        {
            if ((Busy() ?? NoRun() ?? ReviewProblem(args)) is { } problem) return Task.FromResult(problem);
            var before = Session.Snapshot();
            var changed = 0;
            void Mark(string name, ReviewState state)
            {
                foreach (var n in args.Ints(name))
                    if (Session.Row(n) is { State: not ReviewState.Added } r && r.State != state)
                    {
                        r.State = state;
                        changed++;
                    }
            }
            Mark("accept", ReviewState.Accepted);
            Mark("reject", ReviewState.Rejected);
            Mark("clear", ReviewState.None);
            if (args["edits"] is JsonArray edits)
            {
                foreach (var edit in edits.OfType<JsonObject>())
                {
                    if (Session.Row(edit.Int("number", 0)) is not { } r) continue;
                    if (edit.Str("term") is { } term && SourceFiles.Clean(term) is { Length: > 0 } t) r.EditedTerm = t == r.Candidate.Entry ? null : t;
                    if (edit.Str("translation") is { } translation)
                    {
                        var clean = SourceFiles.Clean(translation);
                        r.EditedTarget = clean == (r.Pairing?.Preferred?.Entry ?? "") ? null : clean;
                    }
                    changed++;
                }
            }
            var merge = args.Ints("merge");
            if (merge.Count >= 2)
            {
                Session.Merge(merge.Select(n => Session.Row(n)!).ToList());
                changed += merge.Count;
            }
            host.Refresh();
            var json = new JsonObject
            {
                ["accepted"] = Session.Rows.Count(r => r.State == ReviewState.Accepted),
                ["rejected"] = Session.Rows.Count(r => r.State == ReviewState.Rejected),
                ["not_reviewed"] = Session.Rows.Count(r => r.State == ReviewState.None),
            };
            var line = string.Format(CultureInfo.CurrentCulture, Strings.Asst_Chg_Reviewed, changed);
            return Task.FromResult(new ToolOutcome(Json(json), Summary: line)
            {
                Changed = changed > 0 ? line : null,
                Undo = changed > 0 ? () =>
                {
                    Session.Restore(before);
                    host.Refresh();
                    return null;
                } : null,
            });
        },
    };

    private ToolOutcome? ReviewProblem(JsonObject args)
    {
        var numbers = args.Ints("accept").Concat(args.Ints("reject")).Concat(args.Ints("clear")).Concat(args.Ints("merge"))
            .Concat((args["edits"] as JsonArray)?.OfType<JsonObject>().Select(e => e.Int("number", 0)) ?? []).ToList();
        if (numbers.Count == 0) return Error("Nothing to review: give accept, reject, clear, edits or merge.");
        var missing = numbers.Where(n => Session.Row(n) is null).Distinct().ToList();
        if (missing.Count > 0) return Error($"There are no candidates {string.Join(", ", missing)} (merged ones are part of the first). Use list_candidates for the numbers.");
        if (args.Ints("merge") is { Count: 1 }) return Error("merge needs two or more candidates.");
        return null;
    }

    // ---- The AI model on chosen candidates ----

    private AssistantTool AskModel() => new()
    {
        Name = "ask_model_about_candidates",
        Title = () => Strings.Asst_Tool_AskModel,
        Description = "Ask the extraction's AI model about candidates by number: for translations and base forms (what: translations), or for draft definitions (what: definitions). Every answer is checked against the text. With a hosted AI model the person is shown the estimate and asked first.",
        Schema = Schema.Object(
            ("numbers", NumbersArg, true),
            ("what", Schema.String(null, "translations", "definitions"), true)),
        Group = ToolGroups.Extraction,
        Costs = _ => !Session.ModelIsLocal,
        Check = args => Busy() ?? NoRun() ?? AskProblem(args),
        Describe = args =>
        {
            var rows = Rows(args);
            var definitions = args.Str("what") == "definitions";
            var estimate = EstimateLine(Session.EstimateFor(rows, definitions));
            return string.Format(CultureInfo.CurrentCulture, definitions ? Strings.Asst_Desc_AskDefinitions : Strings.Asst_Desc_AskTranslations, rows.Count) + " " + estimate;
        },
        Run = async (args, cancel) =>
        {
            if ((Busy() ?? NoRun() ?? AskProblem(args)) is { } problem) return problem;
            var rows = Rows(args);
            var definitions = args.Str("what") == "definitions";
            var reports = new List<StepReport>();
            try
            {
                await host.RunAsync(async (progress, token) =>
                {
                    if (definitions) reports.Add(await Session.DraftDefinitionsAsync(rows, progress, token));
                    else reports.AddRange(await Session.AskAboutAsync(rows, progress, token));
                }, cancel);
            }
            finally
            {
                host.Refresh();
            }
            var json = new JsonObject
            {
                ["reports"] = new JsonArray(reports.Select(r => (JsonNode)ExtractionTexts.Report(r)).ToArray()),
                ["candidates"] = new JsonArray(rows.Select(r =>
                {
                    var row = Row(r);
                    if (r.Candidate.Definition is { } d) row["draft_definition"] = new JsonObject { ["text"] = d.Text, ["from"] = d.From == DefinitionSource.Source ? "source" : "model" };
                    return (JsonNode)row;
                }).ToArray()),
            };
            return new ToolOutcome(Json(json), Summary: string.Join("  ", reports.Select(ExtractionTexts.Report)));
        },
    };

    private List<CandidateRow> Rows(JsonObject args) => args.Ints("numbers").Select(Session.Row).OfType<CandidateRow>().Distinct().ToList();

    private ToolOutcome? AskProblem(JsonObject args)
    {
        if (!Session.ModelReady) return Error("No AI model is set up for the extraction. The person sets one up in Settings › Assistant.");
        var numbers = args.Ints("numbers");
        if (numbers.Count == 0) return Error("Give numbers: the candidates to ask about.");
        var missing = numbers.Where(n => Session.Row(n) is null).ToList();
        if (missing.Count > 0) return Error($"There are no candidates {string.Join(", ", missing)}. Use list_candidates for the numbers.");
        if (args.Str("what") is not ("translations" or "definitions")) return Error("what is translations or definitions.");
        return null;
    }

    // ---- Adding ----

    private AssistantTool AddAccepted() => new()
    {
        Name = "add_accepted_to_termbase",
        Title = () => Strings.Asst_Tool_AddAccepted,
        Description = "Add the accepted candidates to the extraction's termbase as new entries: the term and its merged synonyms in the source language, the translation in the target language. context_field, definition_field and status_field name the termbase's fields for the first context sentence, the draft definition and a status (with status_value); left out, the ones chosen last time are used, \"\" for none. Candidates already in the termbase and not translated differently are left out. Always asks the person.",
        Schema = Schema.Object(
            ("context_field", Schema.String(null), false),
            ("definition_field", Schema.String(null), false),
            ("status_field", Schema.String(null), false),
            ("status_value", Schema.String(null), false)),
        Changes = true,
        AlwaysAsks = true,
        Group = ToolGroups.Extraction,
        Check = args => Busy() ?? NoRun() ?? AddProblem(),
        Describe = args => string.Format(CultureInfo.CurrentCulture, Strings.Asst_Desc_AddAccepted,
            Session.Rows.Count(r => r.State == ReviewState.Accepted && !r.KnownOnly), AssistantText.Data(host.HostTermbaseOf(Session.Termbase)?.Name)),
        Run = (args, _) =>
        {
            if ((Busy() ?? NoRun() ?? AddProblem()) is { } problem) return Task.FromResult(problem);
            var o = Session.Options;
            if (args.Str("context_field") is { } context) o.ContextField = context;
            if (args.Str("definition_field") is { } definition) o.DefinitionField = definition;
            if (args.Str("status_field") is { } status) o.StatusField = status;
            if (args.Str("status_value") is { } value) o.StatusValue = value;
            var t = host.HostTermbaseOf(Session.Termbase)!;
            var entries = Session.EntriesToAdd();
            if (entries.Count == 0) return Task.FromResult(Error("No accepted candidate is left to add."));
            var (ids, undo) = t.Termbase.AddEntries(entries.Select(e => e.Entry).ToList(), terms.UserName);
            foreach (var (row, _) in entries) row.State = ReviewState.Added;
            terms.AfterWrite(t);
            host.Refresh();
            var line = string.Format(CultureInfo.CurrentCulture, Strings.Asst_Chg_AddedFromExtraction, ids.Count, AssistantText.Data(t.Name));
            var added = entries.Select(e => e.Row).ToList();
            return Task.FromResult(new ToolOutcome(Json(new JsonObject { ["added"] = new JsonArray(ids.Select(i => (JsonNode)i).ToArray()) }),
                Summary: line)
            {
                Changed = line,
                Undo = () =>
                {
                    try
                    {
                        t.Termbase.UndoBatch(undo, terms.UserName);
                        foreach (var row in added) row.State = ReviewState.Accepted;
                        terms.AfterWrite(t);
                        host.Refresh();
                        return null;
                    }
                    catch (Exception ex) when (ex is TermbaseException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        return AssistantText.Describe(ex);
                    }
                },
                Show = new EntryList(string.Format(CultureInfo.CurrentCulture, Strings.Asst_AddedHeading, ids.Count),
                    ids.Select((id, i) => new EntryRow(t.Id, t.Name, id, added[i].Term, "")).ToList()),
            });
        },
    };

    private ToolOutcome? AddProblem()
    {
        if (host.HostTermbaseOf(Session.Termbase) is not { } t) return Error("The extraction has no termbase: set one with set_extraction.");
        if (t.Termbase.ReadOnly) return Error($"{t.Name} is open read-only.");
        if (Session.IndexFor(Session.SourceLanguage) is null) return Error($"{t.Name} has no language for {Session.SourceLanguage}.");
        if (!Session.Rows.Any(r => r.State == ReviewState.Accepted && !r.KnownOnly)) return Error("No candidate is accepted (or all accepted ones are in the termbase already): accept some with review_candidates.");
        return null;
    }
}
