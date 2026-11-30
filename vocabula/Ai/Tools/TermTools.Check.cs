using System.Globalization;
using System.Text.Json.Nodes;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ai.Tools;

/// <summary>
/// The tools that check a termbase (the checking group, TDD 12): duplicates and merging them, filters, entries missing a
/// term or a field, entries with problems, source terms translated differently in different entries, and readiness for
/// AI translation (#62).  Long lists
/// are drawn in the pane; the model gets the first of them and the counts.
/// </summary>
public sealed partial class TermTools
{
    /// <summary>The most items given to the model from a check; the pane draws up to <see cref="MaxHits"/>.</summary>
    private const int ChecksForModel = 50;

    private IEnumerable<AssistantTool> CheckTools() =>
        [FindDuplicates(), MergeEntries(), RunFilter(), FindMissing(), CheckEntries(), FindInconsistencies(), CheckReadiness()];

    /// <summary>Every entry of a termbase (or those given), read 500 at a time off the interface thread.</summary>
    private static IEnumerable<Entry> AllEntries(TtbTermbase termbase, IReadOnlyCollection<int>? only, CancellationToken cancel)
    {
        if (only is not null)
        {
            foreach (var id in only)
                if (termbase.GetEntry(id) is { } e) yield return e;
            yield break;
        }
        var after = 0;
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            var ids = termbase.EntryIds(after, 500);
            if (ids.Count == 0) yield break;
            foreach (var id in ids)
                if (termbase.GetEntry(id) is { } e) yield return e;
            after = ids[^1];
        }
    }

    private static string FirstTermIn(Entry entry, string? language) =>
        (language is null ? null : entry.Language(language)?.Terms.FirstOrDefault()?.Text) ?? FirstTerm(entry);

    // ---- find_duplicates ----

    private AssistantTool FindDuplicates() => new()
    {
        Name = "find_duplicates",
        Title = () => Strings.Asst_Tool_FindDuplicates,
        Description = "Groups of entries that share a term: in one language or any, exactly, ignoring case, or ignoring case and accents. The person sees every group in a list.",
        Schema = Schema.Object(
            ("termbase", TermbaseArg, false),
            ("language", Schema.String("Leave out for every language"), false),
            ("match", Schema.String(null, "exactly", "ignoring_case", "ignoring_case_and_accents"), false)),
        Group = ToolGroups.Checking,
        Run = async (args, cancel) =>
        {
            var (t, problem) = Find(args);
            if (t is null) return Error(problem!);
            var given = args.Str("language");
            var index = Language(t.Termbase, given);
            if (given is not null && index is null) return Error(NoLanguage(t, given));
            var match = args.Str("match") switch
            {
                "exactly" => DuplicateMatch.Exactly,
                "ignoring_case_and_accents" => DuplicateMatch.IgnoringCaseAndAccents,
                _ => DuplicateMatch.IgnoringCase,
            };
            var groups = await Task.Run(() => t.Termbase.FindDuplicates(index?.Name, match, cancel: cancel), cancel);
            var json = new JsonObject
            {
                ["groups_found"] = groups.Count,
                ["groups"] = new JsonArray(groups.Take(ChecksForModel).Select(g => (JsonNode)new JsonObject
                {
                    ["term"] = g.Term, ["language"] = g.Language, ["entries"] = new JsonArray(g.Entries.Select(e => (JsonNode)e).ToArray()),
                }).ToArray()),
            };
            var rows = groups.Take(MaxHits).Select(g => new EntryRow(t.Id, t.Name, g.Entries[0], g.Term,
                string.Format(CultureInfo.CurrentCulture, Strings.Asst_DuplicateDetail, AssistantText.Data(g.Language), string.Join(", ", g.Entries)))).ToList();
            return new ToolOutcome(Json(json), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_DuplicateGroups, groups.Count))
            {
                Show = rows.Count == 0 ? null : new EntryList(string.Format(CultureInfo.CurrentCulture, Strings.Asst_DuplicatesHeading, groups.Count), rows),
            };
        },
    };

    // ---- merge_entries ----

    private AssistantTool MergeEntries() => new()
    {
        Name = "merge_entries",
        Title = () => Strings.Asst_Tool_MergeEntries,
        Description = "Merge entries into one: the first entry is kept and gets the others' languages, terms and fields (the same term once, with its fields combined); the others are deleted and links to them lead to the kept entry. Where a field that occurs once has different values, the kept entry's value wins unless choices say otherwise. The person is always asked first.",
        Schema = Schema.Object(
            ("termbase", TermbaseArg, false),
            ("entries", Schema.Array(Schema.Integer(null), "Entry numbers, the one to keep first"), true),
            ("choices", Schema.Array(Schema.Nested(null, ("conflict", Schema.String("A conflict's key from the result of an earlier call"), true), ("entry", Schema.Integer("The entry whose value to keep"), true)), null), false)),
        Changes = true,
        AlwaysAsks = true,
        Group = ToolGroups.Checking,
        Check = args => PlanMerge(args).Problem is { } problem ? Error(problem) : null,
        Describe = args =>
        {
            var (t, entries, merge, _) = PlanMerge(args);
            var conflicts = merge?.Conflicts.Select(c => $"{AssistantText.Data(c.Field)}: {AssistantText.Data(c.Options[c.Chosen].Value)}").ToList() ?? [];
            return string.Format(CultureInfo.CurrentCulture, Strings.Asst_Desc_Merge, entries.Count, AssistantText.Data(t?.Name),
                entries.Count > 0 ? entries[0].Id : 0, Some(entries.Select(FirstTerm).ToList()))
                + (conflicts.Count > 0 ? " " + string.Format(CultureInfo.CurrentCulture, Strings.Asst_Desc_MergeChoices, string.Join("; ", conflicts)) : "");
        },
        Run = (args, _) =>
        {
            var (t, entries, merge, problem) = PlanMerge(args);
            if (problem is not null) return Task.FromResult(Error(problem));
            var keep = entries[0].Id;
            var undo = t!.Termbase.MergeEntries(keep, merge!.Merged, entries.Skip(1).Select(e => e.Id).ToList(), host.UserName);
            host.AfterWrite(t);
            var json = new JsonObject
            {
                ["kept"] = keep,
                ["deleted"] = new JsonArray(entries.Skip(1).Select(e => (JsonNode)e.Id).ToArray()),
                ["conflicts"] = new JsonArray(merge.Conflicts.Select(c => (JsonNode)new JsonObject
                {
                    ["conflict"] = c.Key, ["field"] = c.Field, ["language"] = c.Language, ["term"] = c.Term,
                    ["kept"] = c.Options[c.Chosen].Value,
                    ["values"] = new JsonArray(c.Options.Select(o => (JsonNode)new JsonObject { ["entry"] = o.EntryId, ["value"] = o.Value }).ToArray()),
                }).ToArray()),
            };
            return Task.FromResult(new ToolOutcome(Json(json), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_Merged, entries.Count, keep))
            {
                Changed = string.Format(CultureInfo.CurrentCulture, Strings.Asst_Chg_Merged, AssistantText.Data(t.Name),
                    string.Join(", ", entries.Skip(1).Select(e => e.Id)), keep),
                Undo = Revert(t, undo),
            });
        },
    };

    private (HostTermbase? Termbase, List<Entry> Entries, MergeResult? Merge, string? Problem) PlanMerge(JsonObject args)
    {
        var (t, problem) = Writable(args);
        if (t is null) return (null, [], null, problem);
        var ids = args.Ints("entries").Distinct().ToList();
        if (ids.Count < 2) return (t, [], null, "Give at least two entries to merge, the one to keep first.");
        var entries = new List<Entry>();
        foreach (var id in ids)
        {
            if (t.Termbase.GetEntry(id) is not { } e) return (t, [], null, NoEntry(t, id));
            entries.Add(e);
        }
        var first = DuplicateMerge.Build(entries, t.Termbase.Definition);
        var choices = new Dictionary<string, int>();
        foreach (var choice in (args["choices"] as JsonArray)?.OfType<JsonObject>() ?? [])
        {
            if (choice.Str("conflict") is not { } key || choice.IntOrNull("entry") is not { } entry) continue;
            var conflict = first.Conflicts.FirstOrDefault(c => c.Key == key);
            if (conflict is null) return (t, [], null, $"There is no conflict {key}; merge without choices to see the conflicts' keys.");
            var at = conflict.Options.ToList().FindIndex(o => o.EntryId == entry);
            if (at < 0) return (t, [], null, $"Entry {entry} has no value for conflict {key}.");
            choices[key] = at;
        }
        var merge = choices.Count == 0 ? first : DuplicateMerge.Build(entries, t.Termbase.Definition, choices);
        var errors = EntryValidator.Check(merge.Merged, t.Termbase.Definition).Where(p => p.IsError).ToList();
        if (errors.Count > 0) return (t, [], null, "The merged entry couldn't be saved: " + Problems(errors));
        return (t, entries, merge, null);
    }

    // ---- run_filter ----

    private AssistantTool RunFilter() => new()
    {
        Name = "run_filter",
        Title = () => Strings.Asst_Tool_RunFilter,
        Description = "The entries a termbase's filter (from get_termbase) selects, with the source and target languages it is run with (by default those chosen in the Terms panel). The person sees every entry in a list.",
        Schema = Schema.Object(
            ("termbase", TermbaseArg, false),
            ("filter", Schema.String(null), true),
            ("source_language", Schema.String(null), false),
            ("target_language", Schema.String(null), false)),
        Group = ToolGroups.Checking,
        Run = async (args, cancel) =>
        {
            var (t, problem) = Find(args);
            if (t is null) return Error(problem!);
            var name = args.Str("filter");
            var filter = t.Termbase.Filters().FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (filter is null) return Error($"{t.Name} has no filter {name}. get_termbase lists its filters.");
            if (!filter.CanRun) return Error($"The filter {filter.Name} was made in another program and vocabula can't run it.");
            var source = Language(t.Termbase, args.Str("source_language") ?? host.SourceLanguage);
            var target = Language(t.Termbase, args.Str("target_language") ?? host.TargetLanguage);
            var ids = await Task.Run(() => t.Termbase.FilterEntries(filter.Conditions, source?.Name, target?.Name, cancel), cancel);
            var ordered = ids.Order().ToList();
            var rows = ordered.Take(MaxHits).Select(id => new EntryRow(t.Id, t.Name, id, t.Termbase.GetEntry(id) is { } e ? FirstTermIn(e, source?.Name) : "#" + id, "")).ToList();
            var json = new JsonObject
            {
                ["entries_found"] = ordered.Count,
                ["entries"] = new JsonArray(rows.Take(ChecksForModel).Select(r => (JsonNode)new JsonObject { ["entry"] = r.Entry, ["term"] = r.Term }).ToArray()),
            };
            return new ToolOutcome(Json(json), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_EntriesFound, ordered.Count))
            {
                Show = rows.Count == 0 ? null : new EntryList(string.Format(CultureInfo.CurrentCulture, Strings.Asst_FilterHeading, ordered.Count, AssistantText.Data(filter.Name)), rows),
            };
        },
    };

    // ---- find_missing ----

    private AssistantTool FindMissing() => new()
    {
        Name = "find_missing",
        Title = () => Strings.Asst_Tool_FindMissing,
        Description = "Entries with no term in a language, or without a field: on the entry, on a language (with language), or on any term of a language (place term). For filling in missing translations or definitions. The person sees every entry in a list.",
        Schema = Schema.Object(
            ("termbase", TermbaseArg, false),
            ("language", Schema.String("The language with no term, or the language of the field"), false),
            ("field", Schema.String("Leave out to find entries with no term in language"), false),
            ("place", Schema.String(null, "entry", "language", "term"), false)),
        Group = ToolGroups.Checking,
        Run = async (args, cancel) =>
        {
            var (t, problem) = Find(args);
            if (t is null) return Error(problem!);
            var languageGiven = args.Str("language");
            var index = Language(t.Termbase, languageGiven);
            if (languageGiven is not null && index is null) return Error(NoLanguage(t, languageGiven));
            var fieldGiven = args.Str("field");
            var field = FieldName(t.Termbase.Definition, fieldGiven);
            if (fieldGiven is not null && field is null) return Error(NoField(t, fieldGiven));
            if (field is null && index is null) return Error("Give language (entries with no term in it), field, or both.");
            var place = args.Str("place") ?? (index is null ? "entry" : "language");
            bool Missing(Entry e)
            {
                if (field is null) return e.Language(index!.Name) is not { } g || !g.Terms.Any();
                return place switch
                {
                    "term" => index is null
                        ? e.Languages.SelectMany(l => l.Terms).Any(x => !x.Fields.Any(f => f.Type == field))
                        : e.Language(index.Name)?.Terms.Any(x => !x.Fields.Any(f => f.Type == field)) == true,
                    "language" => index is null
                        ? e.Languages.Any(l => !l.Fields.Any(f => f.Type == field))
                        : e.Language(index.Name) is { } g && !g.Fields.Any(f => f.Type == field),
                    _ => !e.Fields.Any(f => f.Type == field),
                };
            }
            var source = Language(t.Termbase, host.SourceLanguage)?.Name;
            var found = await Task.Run(() => AllEntries(t.Termbase, null, cancel).Where(Missing).Select(e => (e.Id, Term: FirstTermIn(e, source))).ToList(), cancel);
            var rows = found.Take(MaxHits).Select(f => new EntryRow(t.Id, t.Name, f.Id, f.Term, "")).ToList();
            var json = new JsonObject
            {
                ["entries_found"] = found.Count,
                ["entries"] = new JsonArray(found.Take(ChecksForModel).Select(f => (JsonNode)new JsonObject { ["entry"] = f.Id, ["term"] = f.Term }).ToArray()),
            };
            var what = field is null ? AssistantText.Data(index!.Name) : AssistantText.Data(field);
            return new ToolOutcome(Json(json), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_EntriesFound, found.Count))
            {
                Show = rows.Count == 0 ? null : new EntryList(string.Format(CultureInfo.CurrentCulture, Strings.Asst_MissingHeading, found.Count, what), rows),
            };
        },
    };

    // ---- check_entries ----

    private AssistantTool CheckEntries() => new()
    {
        Name = "check_entries",
        Title = () => Strings.Asst_Tool_CheckEntries,
        Description = "Entries that vocabula's editor would refuse to save as they are, with each problem: no terms, an empty term or field, a required field missing, a field repeated that may occur once, a value not in its picklist, a number or date that isn't one, a language the termbase lacks. All entries, or those given.",
        Schema = Schema.Object(("termbase", TermbaseArg, false), ("entries", Schema.Array(Schema.Integer(null), null), false)),
        Group = ToolGroups.Checking,
        Run = async (args, cancel) =>
        {
            var (t, problem) = Find(args);
            if (t is null) return Error(problem!);
            var only = args.Ints("entries") is { Count: > 0 } ids ? ids : null;
            var definition = t.Termbase.Definition;
            var found = await Task.Run(() => AllEntries(t.Termbase, only, cancel)
                .Select(e => (e.Id, Term: FirstTerm(e), Problems: EntryValidator.Check(e, definition).Where(p => p.IsError).ToList()))
                .Where(x => x.Problems.Count > 0).ToList(), cancel);
            var json = new JsonObject
            {
                ["entries_with_problems"] = found.Count,
                ["entries"] = new JsonArray(found.Take(ChecksForModel).Select(f => (JsonNode)new JsonObject
                {
                    ["entry"] = f.Id, ["term"] = f.Term, ["problems"] = Problems(f.Problems),
                }).ToArray()),
            };
            var rows = found.Take(MaxHits).Select(f => new EntryRow(t.Id, t.Name, f.Id, f.Term, string.Join(", ", f.Problems.Select(p => p.Kind)))).ToList();
            return new ToolOutcome(Json(json), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_EntriesFound, found.Count))
            {
                Show = rows.Count == 0 ? null : new EntryList(string.Format(CultureInfo.CurrentCulture, Strings.Asst_ProblemsHeading, found.Count), rows),
            };
        },
    };

    // ---- check_readiness ----

    /// <summary>A kind of readiness finding as the model reads it (snake case).</summary>
    private static string KindName(ReadinessKind kind) =>
        string.Concat(kind.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    /// <summary>A kind of readiness finding's title, for the pane.</summary>
    private static string KindTitle(ReadinessKind kind) => kind switch
    {
        ReadinessKind.NoStatusField => Strings.Rdy_NoStatusFieldTitle,
        ReadinessKind.NoStatus => Strings.Rdy_NoStatusTitle,
        ReadinessKind.StatusNotInPicklist => Strings.Rdy_StatusNotInPicklistTitle,
        ReadinessKind.StatusNotRecognised => Strings.Rdy_StatusNotRecognisedTitle,
        ReadinessKind.NoDefinitionField => Strings.Rdy_NoDefinitionFieldTitle,
        ReadinessKind.ApprovedNoDefinition => Strings.Rdy_ApprovedNoDefinitionTitle,
        ReadinessKind.SameTermNothingApart => Strings.Rdy_SameTermNothingApartTitle,
        ReadinessKind.VariantsNotMarked => Strings.Rdy_VariantsNotMarkedTitle,
        ReadinessKind.InflectedForm => Strings.Rdy_InflectedFormTitle,
        _ => Strings.Rdy_LanguageNoRegionTitle,
    };

    private AssistantTool CheckReadiness() => new()
    {
        Name = "check_readiness",
        Title = () => Strings.Asst_Tool_CheckReadiness,
        Description = "Checks a termbase is ready for translation services that apply it with an AI model, which read each term's status, the definitions and the forms besides the term pairs. Finds: no status field; terms with no status, or one outside the picklist or not saying whether to use the term; no definition field; preferred terms whose entry has no definition; a term in several entries with nothing (definition, subject) to tell them apart; several terms in a language of an entry whose status doesn't say which to use; terms that look like inflected forms of another term (by the language's stemmer, so only possible); languages whose code has no country or region. Gives counts by kind and the first findings. The person sees every finding in a list.",
        Schema = Schema.Object(("termbase", TermbaseArg, false)),
        Group = ToolGroups.Checking,
        Run = async (args, cancel) =>
        {
            var (t, problem) = Find(args);
            if (t is null) return Error(problem!);
            var report = await Task.Run(() => t.Termbase.CheckReadiness(cancel: cancel), cancel);
            var counts = new JsonObject();
            foreach (var g in report.Findings.GroupBy(f => f.Kind)) counts[KindName(g.Key)] = g.Count();
            var json = new JsonObject
            {
                ["entries_checked"] = report.Entries,
                ["status_field"] = report.StatusField,
                ["definition_field"] = report.DefinitionField,
                ["subject_field"] = report.SubjectField,
                ["findings_found"] = report.Findings.Count,
                ["counts"] = counts,
                ["findings"] = new JsonArray(report.Findings.Take(ChecksForModel).Select(f =>
                {
                    var o = new JsonObject { ["kind"] = KindName(f.Kind) };
                    if (f.Language is not null) o["language"] = f.Language;
                    if (f.Term is not null) o["term"] = f.Term;
                    if (f.Values.Length > 0) o["value"] = f.Values[0];
                    if (f.Entries.Count > 0) o["entries"] = new JsonArray(f.Entries.Select(e => (JsonNode)e).ToArray());
                    return (JsonNode)o;
                }).ToArray()),
            };
            var rows = report.Findings.Where(f => f.Entries.Count > 0).Take(MaxHits)
                .Select(f => new EntryRow(t.Id, t.Name, f.Entries[0], f.Term ?? "", f.Language is null ? KindTitle(f.Kind) : $"{KindTitle(f.Kind)} · {AssistantText.Data(f.Language)}")).ToList();
            return new ToolOutcome(Json(json), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_ReadinessFound, report.Findings.Count))
            {
                Show = rows.Count == 0 ? null : new EntryList(string.Format(CultureInfo.CurrentCulture, Strings.Asst_ReadinessHeading, report.Findings.Count), rows),
            };
        },
    };

    // ---- find_inconsistencies ----

    private AssistantTool FindInconsistencies() => new()
    {
        Name = "find_inconsistencies",
        Title = () => Strings.Asst_Tool_FindInconsistencies,
        Description = "Source terms that are translated differently in different entries: the same source term (ignoring case and accents) in two or more entries whose target terms differ. With the source and target languages (by default those chosen in the Terms panel). The person sees every case in a list.",
        Schema = Schema.Object(
            ("termbase", TermbaseArg, false),
            ("source_language", Schema.String(null), false),
            ("target_language", Schema.String(null), false)),
        Group = ToolGroups.Checking,
        Run = async (args, cancel) =>
        {
            var (t, problem) = Find(args);
            if (t is null) return Error(problem!);
            var source = Language(t.Termbase, args.Str("source_language") ?? host.SourceLanguage);
            var target = Language(t.Termbase, args.Str("target_language") ?? host.TargetLanguage);
            if (source is null || target is null || source.Id == target.Id)
                return Error("Give source_language and target_language, two of the termbase's languages.");
            var culture = Terminology.Languages.MultiTermLocales.ToCulture(source.Locale) ?? CultureInfo.InvariantCulture;
            var found = await Task.Run(() =>
            {
                var bySource = new Dictionary<string, List<(int Id, string Term, HashSet<string> Targets)>>(StringComparer.Ordinal);
                foreach (var e in AllEntries(t.Termbase, null, cancel))
                {
                    var targets = e.Language(target.Name)?.Terms.Select(x => x.Text.Trim()).Where(x => x.Length > 0).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
                    if (targets is null || targets.Count == 0) continue;
                    foreach (var term in e.Language(source.Name)?.Terms ?? [])
                    {
                        var key = TermKey.Fold(term.Text, culture, matchAccents: false, compact: false).Text;
                        if (!bySource.TryGetValue(key, out var list)) bySource[key] = list = [];
                        list.Add((e.Id, term.Text, targets));
                    }
                }
                return bySource.Values
                    .Where(list => list.Select(x => x.Id).Distinct().Count() > 1
                        && list.Select(x => string.Join("|", x.Targets.Order(StringComparer.CurrentCultureIgnoreCase))).Distinct(StringComparer.CurrentCultureIgnoreCase).Count() > 1)
                    .OrderBy(list => list[0].Term, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }, cancel);
            var json = new JsonObject
            {
                ["cases_found"] = found.Count,
                ["cases"] = new JsonArray(found.Take(ChecksForModel).Select(list => (JsonNode)new JsonObject
                {
                    ["source_term"] = list[0].Term,
                    ["entries"] = new JsonArray(list.Select(x => (JsonNode)new JsonObject
                    {
                        ["entry"] = x.Id, ["targets"] = new JsonArray(x.Targets.Select(s => (JsonNode)s).ToArray()),
                    }).ToArray()),
                }).ToArray()),
            };
            var rows = found.Take(MaxHits).Select(list => new EntryRow(t.Id, t.Name, list[0].Id, list[0].Term,
                string.Join(" / ", list.SelectMany(x => x.Targets).Distinct(StringComparer.CurrentCultureIgnoreCase).Select(AssistantText.Data)))).ToList();
            return new ToolOutcome(Json(json), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_InconsistenciesFound, found.Count))
            {
                Show = rows.Count == 0 ? null : new EntryList(string.Format(CultureInfo.CurrentCulture, Strings.Asst_InconsistenciesHeading, found.Count,
                    AssistantText.Data(source.Name), AssistantText.Data(target.Name)), rows),
            };
        },
    };
}
