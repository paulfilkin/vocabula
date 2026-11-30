using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vocabula.Core;
using Vocabula.Terminology.Extraction;

namespace Vocabula.Ai.Extraction;

/// <summary>The AI model steps of term extraction (#16).</summary>
public enum ExtractionStep
{
    Candidates,
    Targets,
    BaseForms,
    Definitions,
}

/// <summary>How a step ended: done, stopped at the spending limit, or stopped by the person.  What it had is kept either way.</summary>
public enum StepEnd
{
    Done,
    LimitReached,
    Cancelled,
}

/// <summary>What a step did: requests sent, answers received, answers dropped because they weren't in the text, and how it ended.</summary>
public sealed record StepReport(ExtractionStep Step, int Requests, int Answers, int Dropped, StepEnd End);

/// <summary>A step's estimate before a run: requests, input and output tokens, and the cost where the model has a price (0 on this computer).</summary>
public sealed record StepEstimate(ExtractionStep Step, int Requests, long InputTokens, long OutputTokens, decimal? Cost);

/// <summary>The limits of the model steps (#16, the agreed draft).</summary>
public sealed record ExtractionModelOptions
{
    /// <summary>The most segments the model reads for candidates; each source text once, evenly through the source.</summary>
    public int MaxSegments { get; init; } = 1000;

    public int BatchSegments { get; init; } = 40;
    public int BatchCharacters { get; init; } = 6000;

    /// <summary>The most segments per term sent for its targets, and for its definition.</summary>
    public int SegmentsPerTerm { get; init; } = 5;

    public int TermsPerTargetRequest { get; init; } = 10;
    public int TermsPerBaseFormRequest { get; init; } = 50;
    public int TermsPerDefinitionRequest { get; init; } = 10;
}

/// <summary>
/// Term extraction's AI model steps (#16, TDD 9.14): candidates, targets, base forms and draft definitions, through the
/// model chosen in Settings › Assistant, called directly rather than through the chat, at temperature 0 where the
/// model takes it.  Every answer is checked against the text in the library (<see cref="ModelChecks"/>) before it is
/// used.  The tokens and their cost are added up as replies come back (<see cref="Spent"/>), and a request isn't sent
/// once the run has reached the spending limit; a step stopped by the limit or by the person keeps what it has.
/// </summary>
public sealed class ExtractionModel(AssistantSettings settings, Func<ChatProviderOptions, IChatProvider>? factory = null,
    ExtractionModelOptions? options = null)
{
    /// <summary>Tokens estimated for each answer: a term, a translation or a base form; a definition takes more.</summary>
    internal const int AnswerTokens = 20;
    internal const int DefinitionTokens = 60;

    private readonly Func<ChatProviderOptions, IChatProvider> _factory = factory ?? ChatProviders.Create;
    private bool _noTemperature;
    private bool _noReasoningEffort;

    /// <summary>The reasoning effort asked of a reasoning model (#48): extraction's tasks are simple, and reasoning is billed as output.</summary>
    internal const string ReasoningEffort = "low";

    public ExtractionModelOptions Options { get; } = options ?? new ExtractionModelOptions();

    /// <summary>What this run has used and cost so far.</summary>
    public CostTally Spent { get; } = new();

    /// <summary>A reply came back and <see cref="Spent"/> changed.</summary>
    public event Action? SpentChanged;

    /// <summary>Whether the run has cost as much as the spending limit in Settings › Assistant.</summary>
    public bool LimitReached => settings.ExtractionLimit is { } limit && Spent.Priced && Spent.Cost >= limit;

    /// <summary>Whether an estimate is over the spending limit, so the person is asked first.</summary>
    public bool OverLimit(IEnumerable<StepEstimate> estimates) =>
        settings.ExtractionLimit is { } limit && estimates.Sum(e => e.Cost ?? 0) > limit;

    private static string Language(CultureInfo culture) => $"{culture.EnglishName} ({culture.Name})";

    private static string Json(JsonNode node) => node.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    // ---- Requests, built the same way for the estimate and the run ----

    /// <summary>One request: the message, how many answers it should bring, and what its numbers stand for.</summary>
    internal sealed record Request(string User, int Answers, IReadOnlyList<(int A, int B)> Map);

    internal List<Request> CandidateRequests(IReadOnlyList<SourceSegment> segments, CultureInfo language)
    {
        var requests = new List<Request>();
        var batch = new List<int>();
        var characters = 0;
        void Flush()
        {
            if (batch.Count == 0) return;
            var texts = new JsonObject();
            for (var i = 0; i < batch.Count; i++) texts[(i + 1).ToString(CultureInfo.InvariantCulture)] = segments[batch[i]].Source;
            requests.Add(new Request($"Language: {Language(language)}.\nSegments (JSON, number: text):\n{Json(texts)}",
                batch.Count, batch.Select(s => (s, 0)).ToList()));
            batch = [];
            characters = 0;
        }
        foreach (var s in ModelSample.ForCandidates(segments, Options.MaxSegments))
        {
            var length = segments[s].Source.Length;
            if (batch.Count >= Options.BatchSegments || batch.Count > 0 && characters + length > Options.BatchCharacters) Flush();
            batch.Add(s);
            characters += length;
        }
        Flush();
        return requests;
    }

    internal List<Request> TargetRequests(IReadOnlyList<CandidatePairing> pairings, IReadOnlyList<SourceSegment> segments,
        CultureInfo source, CultureInfo target)
    {
        var requests = new List<Request>();
        foreach (var chunk in pairings.Select((p, i) => (P: p, I: i)).Where(x => x.P.PairedSegments.Count > 0).Chunk(Math.Max(1, Options.TermsPerTargetRequest)))
        {
            var items = new JsonArray();
            var map = new List<(int, int)>();
            foreach (var (pairing, index) in chunk)
            {
                var suggested = pairing.Suggestions.Where(s => s.Methods.HasFlag(CandidateMethods.Statistics)).Select(s => (JsonNode)s.Text).ToArray();
                foreach (var s in TermPairing.SegmentsForModel(pairing, Options.SegmentsPerTerm))
                {
                    map.Add((index, s));
                    var item = new JsonObject
                    {
                        ["item"] = map.Count,
                        ["term"] = pairing.Candidate.Text,
                        ["source"] = segments[s].Source,
                        ["translation"] = segments[s].Target,
                    };
                    if (suggested.Length > 0) item["suggested"] = new JsonArray(suggested.Select(n => n!.DeepClone()).ToArray());
                    items.Add(item);
                }
            }
            if (map.Count == 0) continue;
            requests.Add(new Request($"Source language: {Language(source)}. Target language: {Language(target)}.\nItems (JSON):\n{Json(items)}",
                map.Count, map));
        }
        return requests;
    }

    /// <summary>Base forms for one language: each term's forms as the text has them.</summary>
    internal List<Request> BaseFormRequests(IReadOnlyList<IReadOnlyList<string>> terms, CultureInfo language)
    {
        var requests = new List<Request>();
        foreach (var chunk in terms.Select((forms, i) => (Forms: forms, I: i)).Chunk(Math.Max(1, Options.TermsPerBaseFormRequest)))
        {
            var items = new JsonArray();
            var map = new List<(int, int)>();
            foreach (var (forms, index) in chunk)
            {
                map.Add((index, 0));
                items.Add(new JsonObject { ["id"] = map.Count, ["forms"] = new JsonArray(forms.Select(f => (JsonNode)f).ToArray()) });
            }
            requests.Add(new Request($"Language: {Language(language)}.\nTerms (JSON):\n{Json(items)}", map.Count, map));
        }
        return requests;
    }

    internal List<Request> DefinitionRequests(IReadOnlyList<TermCandidate> terms, IReadOnlyList<SourceSegment> segments, CultureInfo language)
    {
        var requests = new List<Request>();
        foreach (var chunk in terms.Select((t, i) => (T: t, I: i)).Chunk(Math.Max(1, Options.TermsPerDefinitionRequest)))
        {
            var items = new JsonArray();
            var map = new List<(int, int)>();
            foreach (var (term, index) in chunk)
            {
                map.Add((index, 0));
                var texts = new JsonObject();
                foreach (var s in ModelSample.Spread(term.Occurrences.Select(o => o.Segment).Distinct().ToList(), Options.SegmentsPerTerm))
                    texts[s.ToString(CultureInfo.InvariantCulture)] = segments[s].Source;
                items.Add(new JsonObject { ["id"] = map.Count, ["term"] = term.Text, ["segments"] = texts });
            }
            requests.Add(new Request($"Language: {Language(language)}.\nTerms (JSON):\n{Json(items)}", map.Count, map));
        }
        return requests;
    }

    // ---- The estimate ----

    /// <summary>A step's requests, tokens and cost, from the requests it would send.</summary>
    internal StepEstimate Estimate(ExtractionStep step, IReadOnlyList<Request> requests)
    {
        var (system, tool) = Prompt(step);
        long input = requests.Sum(r => (long)ContextFit.Fixed(system, [tool]) + ContextFit.Estimate(new UserTurn(r.User)));
        long output = requests.Sum(r => (long)r.Answers * (step == ExtractionStep.Definitions ? DefinitionTokens : AnswerTokens));
        var cost = settings.IsLocal ? 0 : TokenCost.Of(new TokenUsage(input, 0, 0, output), settings.Price);
        return new StepEstimate(step, requests.Count, input, output, cost);
    }

    public StepEstimate EstimateCandidates(IReadOnlyList<SourceSegment> segments, CultureInfo language) =>
        Estimate(ExtractionStep.Candidates, CandidateRequests(segments, language));

    public StepEstimate EstimateTargets(IReadOnlyList<CandidatePairing> pairings, IReadOnlyList<SourceSegment> segments, CultureInfo source, CultureInfo target) =>
        Estimate(ExtractionStep.Targets, TargetRequests(pairings, segments, source, target));

    /// <summary>Base forms for the source terms and, when paired, their preferred translations and variants.</summary>
    public StepEstimate EstimateBaseForms(IReadOnlyList<TermCandidate> candidates, IReadOnlyList<CandidatePairing>? pairings, CultureInfo source, CultureInfo? target)
    {
        var requests = BaseFormRequests(candidates.Select(c => (IReadOnlyList<string>)c.Forms.Select(f => f.Form).ToList()).ToList(), source);
        if (pairings is not null && target is not null)
            requests.AddRange(BaseFormRequests(TargetsOf(pairings).Select(t => (IReadOnlyList<string>)t.Forms.Select(f => f.Form).ToList()).ToList(), target));
        return Estimate(ExtractionStep.BaseForms, requests);
    }

    public StepEstimate EstimateDefinitions(IReadOnlyList<TermCandidate> terms, IReadOnlyList<SourceSegment> segments, CultureInfo language) =>
        Estimate(ExtractionStep.Definitions, DefinitionRequests(terms, segments, language));

    /// <summary>
    /// An estimate before the requests can be built (targets and base forms before pairing): <paramref name="terms"/>
    /// terms, with segments of <paramref name="averageChars"/> characters (source and target together), at most
    /// <see cref="ExtractionModelOptions.SegmentsPerTerm"/> per term.  A term and its forms count about 15 tokens.
    /// </summary>
    public StepEstimate RoughEstimate(ExtractionStep step, int terms, double averageChars)
    {
        var (system, tool) = Prompt(step);
        var perRequest = step switch
        {
            ExtractionStep.Targets => Options.TermsPerTargetRequest,
            ExtractionStep.BaseForms => Options.TermsPerBaseFormRequest,
            _ => Options.TermsPerDefinitionRequest,
        };
        var requests = terms == 0 ? 0 : (terms + Math.Max(1, perRequest) - 1) / Math.Max(1, perRequest);
        long items = step == ExtractionStep.BaseForms ? terms : (long)terms * Options.SegmentsPerTerm;
        var itemTokens = step == ExtractionStep.BaseForms ? 15 : 15 + averageChars / 3;
        var input = (long)requests * ContextFit.Fixed(system, [tool]) + (long)(items * itemTokens);
        var output = (step == ExtractionStep.Definitions ? (long)terms * DefinitionTokens : items * AnswerTokens);
        var cost = settings.IsLocal ? 0 : TokenCost.Of(new TokenUsage(input, 0, 0, output), settings.Price);
        return new StepEstimate(step, requests, input, output, cost);
    }

    private static (string System, ToolSpec Tool) Prompt(ExtractionStep step) => step switch
    {
        ExtractionStep.Candidates => (ExtractionPrompts.Candidates, ExtractionPrompts.CandidatesTool),
        ExtractionStep.Targets => (ExtractionPrompts.Targets, ExtractionPrompts.TargetsTool),
        ExtractionStep.BaseForms => (ExtractionPrompts.BaseForms, ExtractionPrompts.BaseFormsTool),
        _ => (ExtractionPrompts.Definitions, ExtractionPrompts.DefinitionsTool),
    };

    private static List<TargetSuggestion> TargetsOf(IReadOnlyList<CandidatePairing> pairings) =>
        pairings.SelectMany(p => p.Preferred is { } preferred ? [preferred, .. p.Variants] : p.Variants).Distinct().ToList();

    // ---- The run ----

    /// <summary>
    /// Candidates from the model, joined with <paramref name="candidates"/> (<see cref="CandidateExtractor.AddModelTerms"/>):
    /// terms not in their segment are dropped, new ones are counted by code in every segment.
    /// </summary>
    public async Task<StepReport> FindCandidatesAsync(List<TermCandidate> candidates, IReadOnlyList<SourceSegment> segments,
        CultureInfo language, IProgress<(int Done, int Total)>? progress, CancellationToken cancel)
    {
        var found = new List<(int Segment, string Term)>();
        var (requests, end) = await RunAsync(ExtractionStep.Candidates, CandidateRequests(segments, language), progress, cancel, (request, reply) =>
        {
            foreach (var term in Items(reply, "terms"))
            {
                var number = Int(term["segment"]);
                var text = Str(term["term"]);
                // A number outside the batch is passed on as -1, which AddModelTerms counts as dropped.
                var segment = number is >= 1 && number <= request.Map.Count ? request.Map[number.Value - 1].A : -1;
                if (text is not null) found.Add((segment, text));
            }
        });
        var result = CandidateExtractor.AddModelTerms(candidates, segments, language, found, CancellationToken.None);
        return new StepReport(ExtractionStep.Candidates, requests, found.Count, result.Dropped, end);
    }

    /// <summary>Each term's target in the segments sent, checked to be in that segment's target (<see cref="TermPairing.ApplyModelTargets"/>).</summary>
    public async Task<StepReport> FindTargetsAsync(IReadOnlyList<CandidatePairing> pairings, IReadOnlyList<SourceSegment> segments,
        CultureInfo source, CultureInfo target, IProgress<(int Done, int Total)>? progress, CancellationToken cancel)
    {
        var answers = new Dictionary<int, List<(int Segment, string? Target)>>();
        var count = 0;
        var (requests, end) = await RunAsync(ExtractionStep.Targets, TargetRequests(pairings, segments, source, target), progress, cancel, (request, reply) =>
        {
            foreach (var item in Items(reply, "items"))
            {
                if (Int(item["item"]) is not { } number || number < 1 || number > request.Map.Count) continue;
                var (pairing, segment) = request.Map[number - 1];
                (answers.TryGetValue(pairing, out var list) ? list : answers[pairing] = []).Add((segment, Str(item["translation"])));
                count++;
            }
        });
        var dropped = answers.Sum(a => TermPairing.ApplyModelTargets(pairings[a.Key], segments, target, a.Value));
        return new StepReport(ExtractionStep.Targets, requests, count, dropped, end);
    }

    /// <summary>
    /// Base forms for the candidates and, when paired, their preferred translations and variants; a form not among the
    /// term's forms in the text is dropped and the most frequent form stays.
    /// </summary>
    public async Task<StepReport> FindBaseFormsAsync(IReadOnlyList<TermCandidate> candidates, IReadOnlyList<CandidatePairing>? pairings,
        CultureInfo source, CultureInfo? target, IProgress<(int Done, int Total)>? progress, CancellationToken cancel)
    {
        var targets = pairings is not null && target is not null ? TargetsOf(pairings) : [];
        var sourceRequests = BaseFormRequests(candidates.Select(c => (IReadOnlyList<string>)c.Forms.Select(f => f.Form).ToList()).ToList(), source);
        var targetRequests = target is null ? [] : BaseFormRequests(targets.Select(t => (IReadOnlyList<string>)t.Forms.Select(f => f.Form).ToList()).ToList(), target);
        var all = sourceRequests.Select(r => (Request: r, Target: false)).Concat(targetRequests.Select(r => (Request: r, Target: true))).ToList();
        int answers = 0, dropped = 0;
        var byRequest = all.ToDictionary(x => x.Request, x => x.Target);
        var (requests, end) = await RunAsync(ExtractionStep.BaseForms, all.Select(x => x.Request).ToList(), progress, cancel, (request, reply) =>
        {
            foreach (var item in Items(reply, "items"))
            {
                if (Int(item["id"]) is not { } id || id < 1 || id > request.Map.Count || Str(item["base"]) is not { } form) continue;
                answers++;
                var index = request.Map[id - 1].A;
                var used = byRequest[request] ? targets[index].UseBaseForm(form) : candidates[index].UseBaseForm(form);
                if (!used) dropped++;
            }
        });
        return new StepReport(ExtractionStep.BaseForms, requests, answers, dropped, end);
    }

    /// <summary>Draft definitions for the chosen terms, each marked as from the source only where that can be checked.</summary>
    public async Task<StepReport> DraftDefinitionsAsync(IReadOnlyList<TermCandidate> terms, IReadOnlyList<SourceSegment> segments,
        CultureInfo language, IProgress<(int Done, int Total)>? progress, CancellationToken cancel)
    {
        var requestList = DefinitionRequests(terms, segments, language);
        var sent = terms.Select(t => (IReadOnlyCollection<int>)ModelSample.Spread(t.Occurrences.Select(o => o.Segment).Distinct().ToList(), Options.SegmentsPerTerm).ToHashSet()).ToList();
        int answers = 0, model = 0;
        var (requests, end) = await RunAsync(ExtractionStep.Definitions, requestList, progress, cancel, (request, reply) =>
        {
            foreach (var item in Items(reply, "items"))
            {
                if (Int(item["id"]) is not { } id || id < 1 || id > request.Map.Count || Str(item["definition"]) is not { Length: > 0 } text) continue;
                answers++;
                var index = request.Map[id - 1].A;
                var segment = Str(item["from"]) == "source" ? Int(item["segment"]) : null;
                terms[index].UseDefinition(text, segment, sent[index]);
                // A claim of the source that can't be checked becomes the model's own; it is counted as dropped.
                if (segment is not null && terms[index].Definition?.From == DefinitionSource.Model) model++;
            }
        });
        return new StepReport(ExtractionStep.Definitions, requests, answers, model, end);
    }

    /// <summary>
    /// Sends a step's requests one after another, giving each reply to <paramref name="read"/>; stops before a request
    /// once the spending limit is reached, and when the person stops it.  Returns the requests sent and how it ended.
    /// </summary>
    private async Task<(int Requests, StepEnd End)> RunAsync(ExtractionStep step, IReadOnlyList<Request> requests,
        IProgress<(int Done, int Total)>? progress, CancellationToken cancel, Action<Request, JsonObject> read)
    {
        var (system, tool) = Prompt(step);
        var sent = 0;
        progress?.Report((0, requests.Count));
        foreach (var request in requests)
        {
            if (LimitReached) return (sent, StepEnd.LimitReached);
            JsonObject? reply;
            try
            {
                reply = await AskAsync(system, tool, request.User, cancel);
            }
            catch (OperationCanceledException)
            {
                return (sent, StepEnd.Cancelled);
            }
            sent++;
            if (reply is not null) read(request, reply);
            progress?.Report((sent, requests.Count));
        }
        return (sent, StepEnd.Done);
    }

    /// <summary>
    /// One request and its reply's arguments: the step's tool call, or JSON the model wrote as text.  Temperature 0 is
    /// sent until a service refuses it (OpenAI's reasoning models), then left out for the rest of the run; so is low
    /// reasoning effort (#48) to OpenAI and compatible services, which models that don't reason refuse.
    /// </summary>
    private async Task<JsonObject?> AskAsync(string system, ToolSpec tool, string user, CancellationToken cancel)
    {
        var options = settings.ProviderOptions(Math.Clamp(settings.MaxTokens, 1024, 64000));
        options = options with
        {
            Temperature = _noTemperature ? null : 0,
            ReasoningEffort = _noReasoningEffort || options.Provider == ModelProvider.Anthropic ? null : ReasoningEffort,
        };
        ChatReply reply;
        try
        {
            reply = await _factory(options).CompleteAsync(system, [new UserTurn(user)], [tool], cancel);
        }
        catch (ChatException ex) when (!_noReasoningEffort && options.ReasoningEffort is not null && ex.Message.Contains("reasoning", StringComparison.OrdinalIgnoreCase))
        {
            _noReasoningEffort = true;
            return await AskAsync(system, tool, user, cancel);
        }
        catch (ChatException ex) when (!_noTemperature && ex.Message.Contains("temperature", StringComparison.OrdinalIgnoreCase))
        {
            _noTemperature = true;
            return await AskAsync(system, tool, user, cancel);
        }
        var usage = TokenUsage.Of(reply);
        Spent.Add(usage, TokenCost.Of(usage, settings.PriceFor(options.Provider, options.Model)), ChatProviders.IsLocal(options.Provider, options.Endpoint));
        Log.Info($"Term extraction, {options.Model}: {reply.Usage}");
        SpentChanged?.Invoke();
        return reply.ToolCalls.FirstOrDefault(c => c.Name == tool.Name)?.Arguments ?? FromText(reply.Text);
    }

    /// <summary>JSON written as text: from the first brace to the last, or null.</summary>
    internal static JsonObject? FromText(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            return JsonNode.Parse(text[start..(end + 1)]) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IEnumerable<JsonObject> Items(JsonObject reply, string name) =>
        reply[name] is JsonArray array ? array.OfType<JsonObject>() : [];

    private static int? Int(JsonNode? node) => node switch
    {
        JsonValue v when v.TryGetValue<int>(out var i) => i,
        JsonValue v when v.TryGetValue<double>(out var d) && d == Math.Floor(d) => (int)d,
        JsonValue v when v.TryGetValue<string>(out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) => p,
        _ => null,
    };

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
