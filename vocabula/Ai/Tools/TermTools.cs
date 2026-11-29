using System.Globalization;
using System.Text.Json.Nodes;
using Vocabula.Resources;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ai.Tools;

/// <summary>
/// vocabula's own tools for the Assistant and for other programs (TDD 12): reading, searching and showing entries here;
/// changing them in TermTools.Change.cs; checking them in TermTools.Check.cs.  Descriptions are for the model, in
/// English, each rule said once (LLM_Assistant_Approach 3); titles and approval sentences are for the person, from the
/// resources.  Every call looks the termbase and entry up again by id, so a closed termbase or a deleted entry is never
/// written to.
/// </summary>
public sealed partial class TermTools(ITermHost host)
{
    /// <summary>The most hits a search draws for the person; the model is given fewer.</summary>
    public const int MaxHits = 200;

    /// <summary>The most hits given to the model in a search's result; the pane draws them all.</summary>
    public const int HitsForModel = 30;

    /// <summary>Every tool, in the order they are sent (fixed, so the start of every request is the same).</summary>
    public IReadOnlyList<AssistantTool> All() =>
    [
        ListTermbases(), GetTermbase(), SearchTerms(), ListEntries(), GetEntry(), ShowEntry(), ReadHelp(),
        .. ChangeTools(),
        .. CheckTools(),
    ];

    // ---- Shared argument schemas ----

    private static readonly JsonObject TermbaseArg = Schema.String("Termbase id from list_termbases. Leave out for the termbase chosen in the Terms panel.");
    private static readonly JsonObject EntryArg = Schema.Integer("Entry number");
    private static readonly JsonObject LanguageArg = Schema.String("Language name or code, as get_termbase lists them");

    // ---- Finding termbases, languages and entries; a wrong one is refused with the tool that gives the right one ----

    /// <summary>
    /// The termbase an argument names: its id, its name or file name (as small models pass), or with none the one chosen
    /// in the Terms panel, or the only one open.
    /// </summary>
    internal (HostTermbase? Termbase, string? Problem) Find(JsonObject args)
    {
        var all = host.Termbases;
        if (all.Count == 0) return (null, "No termbase is open in vocabula. The person opens one in the Termbases panel.");
        var given = args.Str("termbase");
        if (given is null)
        {
            if (host.Chosen is { } chosen) return (chosen, null);
            if (all.Count == 1) return (all[0], null);
            return (null, "Several termbases are open and none is chosen: give termbase, an id from list_termbases.");
        }
        var match = all.FirstOrDefault(t => string.Equals(t.Id, given, StringComparison.OrdinalIgnoreCase))
            ?? all.SingleOrDefaultOrNull(t => string.Equals(t.Name, given, StringComparison.CurrentCultureIgnoreCase))
            ?? all.SingleOrDefaultOrNull(t => string.Equals(Path.GetFileNameWithoutExtension(t.Path), given, StringComparison.CurrentCultureIgnoreCase));
        return match is null
            ? (null, $"There is no open termbase {given}. Use list_termbases for the ids.")
            : (match, null);
    }

    /// <summary>A language of a termbase by name or code ("English", "EN-GB"), or null.</summary>
    internal static TermIndex? Language(TtbTermbase termbase, string? given)
    {
        if (given is null) return null;
        return termbase.Indexes.FirstOrDefault(i => string.Equals(i.Name, given, StringComparison.OrdinalIgnoreCase))
            ?? termbase.Indexes.FirstOrDefault(i => string.Equals(i.Locale, given, StringComparison.OrdinalIgnoreCase))
            ?? termbase.Indexes.FirstOrDefault(i => i.Locale.Split('-')[0].Equals(given, StringComparison.OrdinalIgnoreCase));
    }

    private static string NoLanguage(HostTermbase t, string given) =>
        $"{t.Name} has no language {given}. Its languages: {string.Join(", ", t.Termbase.Indexes.Select(i => $"{i.Name} ({i.Locale})"))}.";

    private static string NoEntry(HostTermbase t, int entry) =>
        $"There is no entry {entry} in {t.Name}. Use search_terms or list_entries to find entry numbers.";

    private static ToolOutcome Error(string text) => new(text, true);

    private static string Json(JsonNode node) => node.ToJsonString();

    // ---- list_termbases ----

    private AssistantTool ListTermbases() => new()
    {
        Name = "list_termbases",
        Title = () => Strings.Asst_Tool_ListTermbases,
        Description = "The termbases open in vocabula: id, name, entries, languages with their term counts, and whether one is read-only or an .sdltb (worked on as a copy until saved).",
        Schema = Schema.Object(),
        Run = (_, _) =>
        {
            var list = new JsonArray();
            foreach (var t in host.Termbases)
            {
                var counts = t.Termbase.TermCounts();
                var item = new JsonObject
                {
                    ["id"] = t.Id,
                    ["name"] = t.Name,
                    ["entries"] = t.Termbase.EntryCount,
                    ["languages"] = new JsonArray(t.Termbase.Indexes.Select(i => (JsonNode)new JsonObject
                    {
                        ["name"] = i.Name, ["code"] = i.Locale, ["terms"] = counts.GetValueOrDefault(i.Id),
                    }).ToArray()),
                };
                if (t.Termbase.ReadOnly) item["read_only"] = true;
                if (t.IsSdltb) item["sdltb"] = true;
                // A Trados Cloud termbase's working copy (#17): its changes go back with save_to_cloud.
                if (t.IsCloud) item["trados_cloud"] = true;
                if (t.IsCloud && t.Unsaved) item["unsaved"] = true;
                if (host.Chosen == t) item["chosen"] = true;
                list.Add(item);
            }
            return Task.FromResult(new ToolOutcome(Json(new JsonObject { ["termbases"] = list }),
                Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_TermbasesFound, list.Count)));
        },
    };

    // ---- get_termbase ----

    private AssistantTool GetTermbase() => new()
    {
        Name = "get_termbase",
        Title = () => Strings.Asst_Tool_GetTermbase,
        Description = "A termbase's definition: its languages, its fields (type, picklist values, where each may go: on the entry, a language, a term or inside another field, and whether it is required or may occur once only), its filters and input models, and its description.",
        Schema = Schema.Object(("termbase", TermbaseArg, false)),
        Run = (args, _) =>
        {
            var (t, problem) = Find(args);
            if (t is null) return Task.FromResult(Error(problem!));
            var definition = t.Termbase.Definition;
            var counts = t.Termbase.TermCounts();
            var json = new JsonObject
            {
                ["id"] = t.Id,
                ["name"] = t.Name,
                ["entries"] = t.Termbase.EntryCount,
                ["languages"] = new JsonArray(t.Termbase.Indexes.Select(i => (JsonNode)new JsonObject
                {
                    ["name"] = i.Name, ["code"] = i.Locale, ["terms"] = counts.GetValueOrDefault(i.Id),
                }).ToArray()),
                ["fields"] = EntryJson.FieldsOf(definition),
            };
            if (definition.Description.Length > 0) json["description"] = definition.Description;
            if (definition.Copyright.Length > 0) json["copyright"] = definition.Copyright;
            var filters = t.Termbase.Filters();
            if (filters.Count > 0)
                json["filters"] = new JsonArray(filters.Select(f => (JsonNode)new JsonObject
                {
                    ["name"] = f.Name, ["description"] = f.Description, ["can_run"] = f.CanRun,
                }).ToArray());
            var models = t.Termbase.InputModels();
            if (models.Count > 0) json["input_models"] = new JsonArray(models.Select(m => (JsonNode)m.Name).ToArray());
            if (t.Termbase.ReadOnly) json["read_only"] = true;
            return Task.FromResult(new ToolOutcome(Json(json), Summary: AssistantText.Data(t.Name)));
        },
    };

    // ---- search_terms ----

    private static readonly (string Name, SearchMode Mode)[] Modes =
    [
        ("best", SearchMode.BestMatch), ("exact", SearchMode.Exact), ("starts_with", SearchMode.Normal),
        ("word_forms", SearchMode.Linguistic), ("fuzzy", SearchMode.Fuzzy), ("full_text", SearchMode.FullText),
        ("pattern", SearchMode.Pattern),
    ];

    private static string KindName(MatchKind kind) => kind switch
    {
        MatchKind.Exact => "exact",
        MatchKind.WordForm => "word form",
        MatchKind.StartsWith => "starts with",
        MatchKind.Words => "words",
        MatchKind.Contains => "contains",
        MatchKind.WordFormWithin => "word forms among others",
        MatchKind.Similar => "similar",
        MatchKind.Field => "field",
        _ => "pattern",
    };

    private AssistantTool SearchTerms() => new()
    {
        Name = "search_terms",
        Title = () => Strings.Asst_Tool_SearchTerms,
        Description = "Search the terms of a termbase, or of every open termbase. Modes: best (the default: exact, word forms, starts with, words in any order, contained, then similar spellings, best first), exact, starts_with (* and ? as wildcards), word_forms, fuzzy (similar spellings, scored), full_text (terms with every word, and fields containing the text), pattern (a .NET regular expression). The person sees every hit in a list; you get the first " + HitsForModel + ".",
        Schema = Schema.Object(
            ("text", Schema.String(null), true),
            ("termbase", Schema.String("Termbase id, or \"all\" for every open termbase. Leave out for the chosen one."), false),
            ("mode", Schema.String(null, Modes.Select(m => m.Name).ToArray()), false),
            ("language", Schema.String("The language to search; leave out for the source language chosen in the Terms panel"), false),
            ("all_languages", Schema.Boolean(null), false),
            ("target_language", Schema.String("Only entries that have a term in this language"), false),
            ("filter", Schema.String("A filter's name from get_termbase: only its entries"), false),
            ("limit", Schema.Integer("At most " + MaxHits + "; 50 by default"), false)),
        Run = async (args, cancel) =>
        {
            var text = args.Str("text");
            if (text is null) return Error("Give text to search for.");
            var modeName = args.Str("mode") ?? "best";
            var mode = Modes.FirstOrDefault(m => m.Name.Equals(modeName, StringComparison.OrdinalIgnoreCase));
            if (mode.Name is null) return Error("Unknown mode " + modeName + "; use " + string.Join(", ", Modes.Select(m => m.Name)) + ".");
            var limit = Math.Clamp(args.Int("limit", 50), 1, MaxHits);
            List<HostTermbase> termbases;
            if (string.Equals(args.Str("termbase"), "all", StringComparison.OrdinalIgnoreCase))
            {
                termbases = host.Termbases.ToList();
                if (termbases.Count == 0) return Error("No termbase is open in vocabula.");
            }
            else
            {
                var (t, problem) = Find(args);
                if (t is null) return Error(problem!);
                termbases = [t];
            }

            var hits = new List<(HostTermbase Termbase, SearchHit Hit)>();
            foreach (var t in termbases)
            {
                var tb = t.Termbase;
                var languageGiven = args.Str("language");
                var source = Language(tb, languageGiven ?? host.SourceLanguage) ?? (languageGiven is null ? tb.Indexes.FirstOrDefault() : null);
                if (source is null)
                {
                    if (termbases.Count == 1) return Error(NoLanguage(t, languageGiven!));
                    continue;
                }
                var targetGiven = args.Str("target_language");
                var target = Language(tb, targetGiven);
                if (targetGiven is not null && target is null)
                {
                    if (termbases.Count == 1) return Error(NoLanguage(t, targetGiven));
                    continue;
                }
                IReadOnlySet<int>? only = null;
                if (args.Str("filter") is { } filterName)
                {
                    var filter = tb.Filters().FirstOrDefault(f => string.Equals(f.Name, filterName, StringComparison.CurrentCultureIgnoreCase));
                    if (filter is null) return Error($"{t.Name} has no filter {filterName}. get_termbase lists its filters.");
                    if (!filter.CanRun) return Error($"The filter {filter.Name} was made in another program and vocabula can't run it.");
                    only = tb.FilterEntries(filter.Conditions, source.Name, target?.Name ?? host.TargetLanguage, cancel);
                }
                var query = new SearchQuery(text, source.Id)
                {
                    Mode = mode.Mode,
                    MaxHits = MaxHits,
                    TargetIndexId = target?.Id,
                    Entries = only,
                    IndexIds = args.Bool("all_languages", false) ? tb.Indexes.Select(i => i.Id).ToList() : null,
                };
                List<SearchHit> found;
                try
                {
                    found = await Task.Run(() => tb.Search(query), cancel);
                }
                catch (ArgumentException ex) when (mode.Mode == SearchMode.Pattern)
                {
                    return Error("The pattern isn't valid: " + ex.Message);
                }
                hits.AddRange(found.Select(h => (t, h)));
            }
            var ranked = SearchRanking.Order(hits, h => h.Hit, mode.Mode, StringComparer.CurrentCultureIgnoreCase).Take(limit).ToList();
            var several = termbases.Count > 1;

            string LanguageOf(HostTermbase t, long indexId) => t.Termbase.Indexes.FirstOrDefault(i => i.Id == indexId)?.Name ?? "";
            var forModel = new JsonArray();
            foreach (var (t, hit) in ranked.Take(HitsForModel))
            {
                var row = new JsonObject { ["entry"] = hit.EntryId, ["term"] = hit.Term, ["language"] = LanguageOf(t, hit.IndexId), ["match"] = KindName(hit.Match) };
                if (several) row["termbase"] = t.Id;
                if (hit.Match == MatchKind.Similar || mode.Mode == SearchMode.Fuzzy) row["score"] = hit.Score;
                if (hit.FieldName is { } field) row["field"] = field;
                forModel.Add(row);
            }
            var rows = ranked.Select(r => new EntryRow(r.Termbase.Id, r.Termbase.Name, r.Hit.EntryId, r.Hit.Term,
                Detail(r.Hit, LanguageOf(r.Termbase, r.Hit.IndexId), several ? r.Termbase.Name : null))).ToList();
            var result = new JsonObject { ["hits"] = forModel, ["found"] = ranked.Count };
            if (ranked.Count > HitsForModel) result["note"] = $"The person sees all {ranked.Count} in a list; these are the first {HitsForModel}.";
            var summary = string.Format(CultureInfo.CurrentCulture, Strings.Asst_HitsFound, ranked.Count);
            return new ToolOutcome(Json(result), Summary: summary)
            {
                Show = ranked.Count == 0 ? null : new EntryList(string.Format(CultureInfo.CurrentCulture, Strings.Asst_HitsHeading, ranked.Count, AssistantText.Data(text)), rows),
            };
        },
    };

    /// <summary>What a row in the pane's list says beside the term: how it matched, the language, the termbase.</summary>
    private static string Detail(SearchHit hit, string language, string? termbase)
    {
        var parts = new List<string> { AssistantText.Data(language) };
        if (hit.FieldName is { } field) parts.Add(AssistantText.Data(field));
        if (termbase is not null) parts.Add(AssistantText.Data(termbase));
        return string.Join(" · ", parts);
    }

    // ---- list_entries ----

    private AssistantTool ListEntries() => new()
    {
        Name = "list_entries",
        Title = () => Strings.Asst_Tool_ListEntries,
        Description = "A termbase's entries in alphabetical order of one language's terms, a page at a time: each entry's number and term. For going through all of a termbase, or a filter's entries; to find particular terms, use search_terms.",
        Schema = Schema.Object(
            ("termbase", TermbaseArg, false),
            ("language", Schema.String("Leave out for the source language chosen in the Terms panel"), false),
            ("from", Schema.String("Start at the first term at or after this text alphabetically"), false),
            ("offset", Schema.Integer("Terms to skip, for the next page"), false),
            ("filter", Schema.String("A filter's name from get_termbase: only its entries"), false),
            ("limit", Schema.Integer("At most 200; 100 by default"), false)),
        Run = async (args, cancel) =>
        {
            var (t, problem) = Find(args);
            if (t is null) return Error(problem!);
            var tb = t.Termbase;
            var given = args.Str("language");
            var index = Language(tb, given ?? host.SourceLanguage) ?? (given is null ? tb.Indexes.FirstOrDefault() : null);
            if (index is null) return Error(given is null ? $"{t.Name} has no languages." : NoLanguage(t, given));
            var list = await Task.Run(() => tb.TermList(index.Id), cancel);
            if (args.Str("filter") is { } filterName)
            {
                var filter = tb.Filters().FirstOrDefault(f => string.Equals(f.Name, filterName, StringComparison.CurrentCultureIgnoreCase));
                if (filter is null) return Error($"{t.Name} has no filter {filterName}. get_termbase lists its filters.");
                if (!filter.CanRun) return Error($"The filter {filter.Name} was made in another program and vocabula can't run it.");
                var only = await Task.Run(() => tb.FilterEntries(filter.Conditions, index.Name, host.TargetLanguage, cancel), cancel);
                list = list.Only(only);
            }
            var start = (args.Str("from") is { } from ? list.Find(from) : 0) + Math.Max(0, args.Int("offset", 0));
            var limit = Math.Clamp(args.Int("limit", 100), 1, 200);
            var page = list.From(Math.Min(start, list.Count), limit).ToList();
            var json = new JsonObject
            {
                ["language"] = index.Name,
                ["total_terms"] = list.Count,
                ["offset"] = start,
                ["entries"] = new JsonArray(page.Select(p => (JsonNode)new JsonObject { ["entry"] = p.EntryId, ["term"] = p.Text }).ToArray()),
            };
            if (start + page.Count < list.Count) json["next_offset"] = start + page.Count;
            return new ToolOutcome(Json(json), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_TermsListed, page.Count, list.Count));
        },
    };

    // ---- get_entry ----

    private AssistantTool GetEntry() => new()
    {
        Name = "get_entry",
        Title = () => Strings.Asst_Tool_GetEntry,
        Description = "Entries in full: each one's fields, and its languages with their fields and terms with their fields. Up to 20 at a time.",
        Schema = Schema.Object(
            ("termbase", TermbaseArg, false),
            ("entries", Schema.Array(Schema.Integer(null), "Entry numbers"), true),
            ("history", Schema.Boolean("Include who created and changed each part, and when"), false)),
        Run = (args, _) =>
        {
            var (t, problem) = Find(args);
            if (t is null) return Task.FromResult(Error(problem!));
            var numbers = args.Ints("entries");
            if (numbers.Count == 0 && args.IntOrNull("entry") is { } single) numbers.Add(single);
            if (numbers.Count == 0) return Task.FromResult(Error("Give entries: entry numbers from search_terms or list_entries."));
            var history = args.Bool("history", false);
            var entries = new JsonArray();
            var missing = new List<int>();
            foreach (var n in numbers.Distinct().Take(20))
            {
                if (t.Termbase.GetEntry(n) is { } entry) entries.Add(EntryJson.Entry(entry, history));
                else missing.Add(n);
            }
            if (entries.Count == 0) return Task.FromResult(Error(NoEntry(t, missing[0])));
            var json = new JsonObject { ["termbase"] = t.Id, ["entries"] = entries };
            if (missing.Count > 0) json["not_found"] = new JsonArray(missing.Select(m => (JsonNode)m).ToArray());
            if (numbers.Distinct().Count() > 20) json["note"] = "Only the first 20 were read; ask for the rest separately.";
            return Task.FromResult(new ToolOutcome(Json(json), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_EntriesRead, entries.Count)));
        },
    };

    // ---- show_entry ----

    private AssistantTool ShowEntry() => new()
    {
        Name = "show_entry",
        Title = () => Strings.Asst_Tool_ShowEntry,
        Description = "Shows an entry in the Terms panel. It tells you nothing about the entry: read it with get_entry.",
        Schema = Schema.Object(("termbase", TermbaseArg, false), ("entry", EntryArg, true)),
        Run = (args, _) =>
        {
            var (t, problem) = Find(args);
            if (t is null) return Task.FromResult(Error(problem!));
            if (args.IntOrNull("entry") is not { } n) return Task.FromResult(Error("Give entry, an entry number."));
            if (t.Termbase.GetEntry(n) is null) return Task.FromResult(Error(NoEntry(t, n)));
            return Task.FromResult(host.ShowEntry(t, n)
                ? new ToolOutcome($"Entry {n} of {t.Name} is shown in the Terms panel.", Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_EntryShown, n))
                : Error("The entry can't be shown now: the person is editing an entry in the Terms panel."));
        },
    };

    // ---- read_help ----

    private AssistantTool ReadHelp() => new()
    {
        Name = "read_help",
        Title = () => Strings.Asst_Tool_ReadHelp,
        Description = "vocabula's help: with no page, the list of pages; with a page, its text. Read it before telling the person how to do something in vocabula by hand.",
        Schema = Schema.Object(("page", Schema.String("A page's file name from the list, such as searching.md"), false)),
        Run = (args, _) =>
        {
            var page = args.Str("page");
            return Task.FromResult(host.ReadHelp(page) is { } text
                ? new ToolOutcome(text, Summary: page ?? Strings.Asst_HelpContents)
                : Error($"There is no help page {page}. Call read_help with no page for the list."));
        },
    };
}

internal static class FindExtensions
{
    /// <summary>The one item that matches, or null when none or several do (a name two termbases share).</summary>
    public static T? SingleOrDefaultOrNull<T>(this IEnumerable<T> items, Func<T, bool> match) where T : class
    {
        T? found = null;
        foreach (var item in items.Where(match))
        {
            if (found is not null) return null;
            found = item;
        }
        return found;
    }
}
