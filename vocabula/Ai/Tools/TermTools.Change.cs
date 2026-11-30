using System.Globalization;
using System.Text.Json.Nodes;
using Vocabula.Resources;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;

namespace Vocabula.Ai.Tools;

/// <summary>
/// The tools that add, change and delete entries (the editing group, TDD 12).  Each looks its termbase and entries up
/// again, builds the change in memory and checks it with the editor's own checks (EntryValidator) before the person is
/// asked, so a card is never shown for a change that can't be saved; Run builds and checks it again.  Each write is one
/// transaction with a BatchUndo, which is what Revert in the pane runs.
/// </summary>
public sealed partial class TermTools
{
    /// <summary>The most entries one call adds or changes.</summary>
    public const int MaxPerCall = 50;

    private IEnumerable<AssistantTool> ChangeTools() => [AddEntries(), UpdateEntries(), DeleteEntries(), PreviewBatch(), RunBatch()];

    // ---- Shared: writable termbases, entries from JSON, the checks ----

    /// <summary>The termbase for a change, or why it can't be changed.</summary>
    private (HostTermbase? Termbase, string? Problem) Writable(JsonObject args)
    {
        var (t, problem) = Find(args);
        if (t is null) return (null, problem);
        if (t.Termbase.ReadOnly) return (null, $"{t.Name} is open read-only; it can't be changed.");
        return (t, null);
    }

    private static string Problems(IEnumerable<EntryProblem> problems) =>
        string.Join("; ", problems.Where(p => p.IsError).Select(p => p.Values.Length == 0 ? p.Kind.ToString() : $"{p.Kind}: {string.Join(", ", p.Values)}"));

    /// <summary>
    /// A value as the field's type stores it: yes/no as "√" (null for no, which removes the field), a date as MultiTerm
    /// writes it, a picklist value spelt as the list spells it.
    /// </summary>
    internal static string? Normalise(TermbaseDefinition definition, string field, string value)
    {
        var def = definition.Field(field);
        switch (def?.Type)
        {
            case FieldType.Boolean:
                return value.Trim().ToLowerInvariant() is "yes" or "true" or "y" or "1" or FieldValues.BooleanTrue or "ticked" ? FieldValues.BooleanTrue : null;
            case FieldType.Date:
                return FieldValues.TryParseDate(value, out var date) ? FieldValues.FormatDate(date) : value;
            case FieldType.Picklist:
                return def.Picklist.FirstOrDefault(v => string.Equals(v, value.Trim(), StringComparison.CurrentCultureIgnoreCase)) ?? value;
            default:
                return value;
        }
    }

    /// <summary>The field's name as the definition spells it, or null when the termbase has no such field.</summary>
    private static string? FieldName(TermbaseDefinition definition, string? given) =>
        given is null ? null : definition.Fields.FirstOrDefault(f => string.Equals(f.Name, given, StringComparison.CurrentCultureIgnoreCase))?.Name;

    private static string NoField(HostTermbase t, string given) =>
        $"{t.Name} has no field {given}. Its fields: {string.Join(", ", t.Termbase.Definition.Fields.Select(f => f.Name))}.";

    /// <summary>Adds fields from JSON ({name, value, fields}) to a place; a problem stops it.</summary>
    private static string? AddFields(HostTermbase t, JsonArray? fields, Func<string, string, Field> add)
    {
        foreach (var node in fields?.OfType<JsonObject>() ?? [])
        {
            var name = FieldName(t.Termbase.Definition, node.Str("name"));
            if (name is null) return NoField(t, node.Str("name") ?? "(none)");
            var value = Normalise(t.Termbase.Definition, name, node.Str("value") ?? "");
            if (value is null) continue;
            var field = add(name, value);
            if (AddFields(t, node["fields"] as JsonArray, field.AddSubField) is { } problem) return problem;
        }
        return null;
    }

    /// <summary>A new entry from the model's JSON: fields, and languages with fields and terms with fields.</summary>
    internal static (Entry? Entry, string? Problem) Build(HostTermbase t, JsonObject json)
    {
        var entry = Entry.New();
        if (AddFields(t, json["fields"] as JsonArray, entry.AddField) is { } problem) return (null, problem);
        foreach (var lang in json["languages"] as JsonArray is { } languages ? languages.OfType<JsonObject>() : [])
        {
            var given = lang.Str("language") ?? lang.Str("code");
            var index = Language(t.Termbase, given);
            if (index is null) return (null, NoLanguage(t, given ?? "(none)"));
            var group = entry.Language(index.Name) ?? entry.AddLanguage(index.Name, index.Locale);
            if (AddFields(t, lang["fields"] as JsonArray, group.AddField) is { } lp) return (null, lp);
            foreach (var term in lang["terms"] as JsonArray is { } terms ? terms.OfType<JsonObject>() : [])
            {
                var text = term.Str("term");
                if (text is null) return (null, $"A term in {index.Name} has no text.");
                var tg = group.AddTerm(text);
                if (AddFields(t, term["fields"] as JsonArray, tg.AddField) is { } tp) return (null, tp);
            }
        }
        var errors = EntryValidator.Check(entry, t.Termbase.Definition).Where(p => p.IsError).ToList();
        return errors.Count > 0 ? (null, "The entry can't be saved: " + Problems(errors)) : (entry, null);
    }

    /// <summary>An entry's first term, for sentences and lists.</summary>
    private static string FirstTerm(Entry entry) =>
        entry.Languages.SelectMany(l => l.Terms).FirstOrDefault()?.Text is { Length: > 0 } term ? term : "#" + entry.Id.ToString(CultureInfo.CurrentCulture);

    /// <summary>A list of names for a sentence: the first few, then "and N more".</summary>
    private static string Some(IReadOnlyList<string> items, int shown = 5) =>
        items.Count <= shown
            ? string.Join(", ", items.Select(AssistantText.Data))
            : string.Format(CultureInfo.CurrentCulture, Strings.Asst_AndMore, string.Join(", ", items.Take(shown).Select(AssistantText.Data)), items.Count - shown);

    /// <summary>Revert for a write: the undo run on the termbase while it is open; null when done, or why not.</summary>
    private Func<string?> Revert(HostTermbase t, BatchUndo undo) => () =>
    {
        var open = host.Termbases.FirstOrDefault(o => o.Termbase == t.Termbase);
        if (open is null) return string.Format(Strings.Asst_TermbaseClosed, AssistantText.Data(t.Name));
        try
        {
            open.Termbase.UndoBatch(undo, host.UserName);
            host.AfterWrite(open);
            return null;
        }
        catch (Exception ex) when (ex is TermbaseException or Microsoft.Data.Sqlite.SqliteException)
        {
            return AssistantText.Describe(ex);
        }
    };

    private static JsonArray EntriesArg(JsonObject args) => args["entries"] as JsonArray ?? [];

    // ---- add_entries ----

    private AssistantTool AddEntries() => new()
    {
        Name = "add_entries",
        Title = () => Strings.Asst_Tool_AddEntries,
        Description = $"Add new entries to a termbase, up to {MaxPerCall} at a time. Each entry: fields (on the entry), and languages, each with fields and terms, each term with fields; a field is {{name, value, fields}} with sub-fields only where the definition has them. Use names and picklist values from get_termbase; a yes/no field takes yes or no, a date field a date such as 2026-11-29. Search for the terms first so you don't add a duplicate.",
        Schema = Schema.Object(
            ("termbase", TermbaseArg, false),
            ("entries", Schema.Array(Schema.Nested(null,
                ("fields", Schema.Array(FieldSchema, null), false),
                ("languages", Schema.Array(Schema.Nested(null,
                    ("language", Schema.String(null), true),
                    ("fields", Schema.Array(FieldSchema, null), false),
                    ("terms", Schema.Array(Schema.Nested(null,
                        ("term", Schema.String(null), true),
                        ("fields", Schema.Array(FieldSchema, null), false)), null), true)), null), true)), null), true)),
        Changes = true,
        Group = ToolGroups.Editing,
        Check = args => PlanAdd(args).Problem is { } problem ? Error(problem) : null,
        Describe = args =>
        {
            var (t, entries, _) = PlanAdd(args);
            return string.Format(CultureInfo.CurrentCulture, Strings.Asst_Desc_AddEntries, entries.Count, AssistantText.Data(t?.Name), Some(entries.Select(FirstTerm).ToList()));
        },
        Run = (args, _) =>
        {
            var (t, entries, problem) = PlanAdd(args);
            if (problem is not null) return Task.FromResult(Error(problem));
            var (ids, undo) = t!.Termbase.AddEntries(entries, host.UserName);
            host.AfterWrite(t);
            var terms = entries.Select(FirstTerm).ToList();
            return Task.FromResult(new ToolOutcome(Json(new JsonObject { ["added"] = new JsonArray(ids.Select(i => (JsonNode)i).ToArray()) }),
                Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_EntriesAdded, ids.Count))
            {
                Changed = string.Format(CultureInfo.CurrentCulture, Strings.Asst_Chg_Added, AssistantText.Data(t.Name), Some(terms)),
                Undo = Revert(t, undo),
                Show = new EntryList(string.Format(CultureInfo.CurrentCulture, Strings.Asst_AddedHeading, ids.Count),
                    ids.Select((id, i) => new EntryRow(t.Id, t.Name, id, terms[i], "")).ToList()),
            });
        },
    };

    private static readonly JsonObject FieldSchema = Schema.Nested(null,
        ("name", Schema.String(null), true),
        ("value", Schema.String(null), true),
        ("fields", Schema.Array(Schema.Nested(null, ("name", Schema.String(null), true), ("value", Schema.String(null), true)), "Sub-fields"), false));

    private (HostTermbase? Termbase, List<Entry> Entries, string? Problem) PlanAdd(JsonObject args)
    {
        var (t, problem) = Writable(args);
        if (t is null) return (null, [], problem);
        var list = EntriesArg(args).OfType<JsonObject>().ToList();
        if (list.Count == 0) return (t, [], "Give entries to add.");
        if (list.Count > MaxPerCall) return (t, [], $"At most {MaxPerCall} entries at a time; add the rest in another call.");
        var entries = new List<Entry>();
        for (var i = 0; i < list.Count; i++)
        {
            var (entry, why) = Build(t, list[i]);
            if (entry is null) return (t, [], list.Count == 1 ? why : $"Entry {i + 1} of {list.Count}: {why} Nothing was added.");
            entries.Add(entry);
        }
        return (t, entries, null);
    }

    // ---- update_entries ----

    private static readonly string[] Ops = ["set_field", "add_field", "remove_field", "add_term", "change_term", "remove_term", "remove_language"];

    private AssistantTool UpdateEntries() => new()
    {
        Name = "update_entries",
        Title = () => Strings.Asst_Tool_UpdateEntries,
        Description = $"Change entries, up to {MaxPerCall} at a time, each with a list of changes. Where a change applies: no language for the entry itself; language for a language; language and term for a term. Ops: set_field (the field's value, added if missing; a yes/no field takes yes or no, and no removes it), add_field (another value of a field that may repeat), remove_field (with value: only that value), add_term (with fields), change_term (term to `to`), remove_term, remove_language. Everything else in the entry stays as it is. Read the entry first (get_entry).",
        Schema = Schema.Object(
            ("termbase", TermbaseArg, false),
            ("entries", Schema.Array(Schema.Nested(null,
                ("entry", Schema.Integer(null), true),
                ("changes", Schema.Array(Schema.Nested(null,
                    ("op", Schema.String(null, Ops), true),
                    ("field", Schema.String(null), false),
                    ("value", Schema.String(null), false),
                    ("language", Schema.String(null), false),
                    ("term", Schema.String(null), false),
                    ("to", Schema.String(null), false),
                    ("fields", Schema.Array(FieldSchema, "For add_term"), false)), null), true)), null), true)),
        Changes = true,
        Group = ToolGroups.Editing,
        Check = args => PlanUpdate(args).Problem is { } problem ? Error(problem) : null,
        Describe = args =>
        {
            var (t, plans, _) = PlanUpdate(args);
            var lines = plans.Select(p => $"{AssistantText.Data(FirstTerm(p.Entry))}: {string.Join("; ", p.Said)}").ToList();
            return string.Format(CultureInfo.CurrentCulture, Strings.Asst_Desc_UpdateEntries, plans.Count, AssistantText.Data(t?.Name), string.Join(" | ", lines.Take(8)) + (lines.Count > 8 ? " …" : ""));
        },
        Run = (args, _) =>
        {
            var (t, plans, problem) = PlanUpdate(args);
            if (problem is not null) return Task.FromResult(Error(problem));
            var undo = t!.Termbase.UpdateEntries(plans.Select(p => (p.Entry, (string?)p.Stored)).ToList(), host.UserName);
            host.AfterWrite(t);
            var terms = plans.Select(p => FirstTerm(p.Entry)).ToList();
            return Task.FromResult(new ToolOutcome(Json(new JsonObject { ["changed"] = new JsonArray(plans.Select(p => (JsonNode)p.Entry.Id).ToArray()) }),
                Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_EntriesChanged, plans.Count))
            {
                Changed = string.Format(CultureInfo.CurrentCulture, Strings.Asst_Chg_Updated, AssistantText.Data(t.Name), Some(terms)),
                Undo = Revert(t, undo),
            });
        },
    };

    private sealed record UpdatePlan(Entry Entry, string Stored, List<string> Said);

    private (HostTermbase? Termbase, List<UpdatePlan> Plans, string? Problem) PlanUpdate(JsonObject args)
    {
        var (t, problem) = Writable(args);
        if (t is null) return (null, [], problem);
        var list = EntriesArg(args).OfType<JsonObject>().ToList();
        if (list.Count == 0) return (t, [], "Give entries to change, each with its changes.");
        if (list.Count > MaxPerCall) return (t, [], $"At most {MaxPerCall} entries at a time; change the rest in another call.");
        var plans = new List<UpdatePlan>();
        foreach (var item in list)
        {
            if (item.IntOrNull("entry") is not { } id) return (t, [], "Each item needs entry, an entry number.");
            if (plans.Any(p => p.Entry.Id == id)) return (t, [], $"Entry {id} is given twice; put all its changes in one item.");
            var stored = t.Termbase.GetStoredText(id);
            if (stored is null) return (t, [], NoEntry(t, id));
            var entry = Entry.FromStored(stored);
            entry.Id = id;
            var said = new List<string>();
            foreach (var change in (item["changes"] as JsonArray)?.OfType<JsonObject>() ?? [])
            {
                if (Apply(t, entry, change, said) is { } why) return (t, [], $"Entry {id}: {why} Nothing was changed.");
            }
            if (said.Count == 0) return (t, [], $"Entry {id} has no changes.");
            var errors = EntryValidator.Check(entry, t.Termbase.Definition).Where(p => p.IsError).ToList();
            var before = EntryValidator.Check(Entry.FromStored(stored), t.Termbase.Definition).Where(p => p.IsError).Select(p => Problems([p])).ToHashSet();
            // Problems the entry had already don't stop a change that doesn't touch them (as a batch change, #51).
            var brought = errors.Where(e => !before.Contains(Problems([e]))).ToList();
            if (brought.Count > 0) return (t, [], $"Entry {id} couldn't be saved after these changes: {Problems(brought)}. Nothing was changed.");
            plans.Add(new UpdatePlan(entry, stored, said));
        }
        return (t, plans, null);
    }

    /// <summary>One change to an entry in memory; null when done, or why it can't be.  Adds its sentence to <paramref name="said"/>.</summary>
    private static string? Apply(HostTermbase t, Entry entry, JsonObject change, List<string> said)
    {
        var op = change.Str("op");
        var definition = t.Termbase.Definition;
        var languageGiven = change.Str("language");
        var index = languageGiven is null ? null : Language(t.Termbase, languageGiven);
        if (languageGiven is not null && index is null) return NoLanguage(t, languageGiven);
        var group = index is null ? null : entry.Language(index.Name);
        var termGiven = change.Str("term");
        TermGroup? FindTerm() => group?.Terms.FirstOrDefault(x => x.Text == termGiven)
            ?? group?.Terms.FirstOrDefault(x => string.Equals(x.Text, termGiven, StringComparison.CurrentCultureIgnoreCase));
        string Where() => index is null ? "" : termGiven is null ? $" ({AssistantText.Data(index.Name)})" : $" ({AssistantText.Data(index.Name)}, {AssistantText.Data(termGiven)})";

        switch (op)
        {
            case "set_field" or "add_field" or "remove_field":
            {
                var name = FieldName(definition, change.Str("field"));
                if (name is null) return NoField(t, change.Str("field") ?? "(none)");
                if (index is not null && group is null) return $"The entry has no {index.Name}.";
                var term = termGiven is null ? null : FindTerm();
                if (termGiven is not null && term is null) return $"The entry has no {index?.Name ?? "?"} term {termGiven}.";
                IEnumerable<Field> fields = term?.Fields ?? group?.Fields ?? entry.Fields;
                Func<string, string, Field> add = term is not null ? term.AddField : group is not null ? group.AddField : entry.AddField;
                var existing = fields.Where(f => f.Type == name).ToList();
                if (op == "remove_field")
                {
                    var value = change.Str("value");
                    var gone = existing.Where(f => value is null || string.Equals(f.Value, value, StringComparison.CurrentCultureIgnoreCase)).ToList();
                    if (gone.Count == 0) return $"There is no {name}{(value is null ? "" : " " + value)} there to remove.";
                    gone.ForEach(f => f.Remove());
                    said.Add(string.Format(CultureInfo.CurrentCulture, Strings.Asst_Op_Remove, AssistantText.Data(name) + Where()));
                    return null;
                }
                var normalised = Normalise(definition, name, change.Str("value") ?? "");
                if (op == "add_field")
                {
                    if (normalised is null) return null;
                    add(name, normalised);
                    said.Add(string.Format(CultureInfo.CurrentCulture, Strings.Asst_Op_Add, AssistantText.Data(name) + Where(), AssistantText.Data(normalised)));
                    return null;
                }
                // set_field: the first value replaced (the others stay), or the field added.
                if (normalised is null)
                {
                    existing.ForEach(f => f.Remove());
                    said.Add(string.Format(CultureInfo.CurrentCulture, Strings.Asst_Op_Remove, AssistantText.Data(name) + Where()));
                    return null;
                }
                if (existing.FirstOrDefault() is { } first)
                {
                    if (first.HasXrefs) return $"{name} has cross-references, which a new value would lose; change it in vocabula's editor.";
                    if (first.MultimediaId is not null) return $"{name} holds a file; change it in vocabula's editor.";
                    first.Value = normalised;
                }
                else add(name, normalised);
                said.Add(string.Format(CultureInfo.CurrentCulture, Strings.Asst_Op_Set, AssistantText.Data(name) + Where(), AssistantText.Data(normalised)));
                return null;
            }
            case "add_term":
            {
                if (index is null) return "add_term needs language.";
                if (termGiven is null) return "add_term needs term.";
                group ??= entry.AddLanguage(index.Name, index.Locale);
                if (group.Terms.Any(x => x.Text == termGiven)) return $"The entry already has the {index.Name} term {termGiven}.";
                var tg = group.AddTerm(termGiven);
                if (AddFields(t, change["fields"] as JsonArray, tg.AddField) is { } why) return why;
                said.Add(string.Format(CultureInfo.CurrentCulture, Strings.Asst_Op_AddTerm, AssistantText.Data(termGiven), AssistantText.Data(index.Name)));
                return null;
            }
            case "change_term":
            {
                if (index is null || termGiven is null) return "change_term needs language and term.";
                var to = change.Str("to");
                if (to is null) return "change_term needs to, the new term.";
                if (FindTerm() is not { } tg) return $"The entry has no {index.Name} term {termGiven}.";
                tg.Text = to;
                said.Add(string.Format(CultureInfo.CurrentCulture, Strings.Asst_Op_ChangeTerm, AssistantText.Data(termGiven), AssistantText.Data(to)));
                return null;
            }
            case "remove_term":
            {
                if (index is null || termGiven is null) return "remove_term needs language and term.";
                if (FindTerm() is not { } tg) return $"The entry has no {index.Name} term {termGiven}.";
                tg.Remove();
                // A language left with no terms goes with its last term.
                if (group is not null && !group.Terms.Any()) group.Remove();
                said.Add(string.Format(CultureInfo.CurrentCulture, Strings.Asst_Op_RemoveTerm, AssistantText.Data(termGiven), AssistantText.Data(index.Name)));
                return null;
            }
            case "remove_language":
            {
                if (index is null) return "remove_language needs language.";
                if (group is null) return $"The entry has no {index.Name}.";
                group.Remove();
                said.Add(string.Format(CultureInfo.CurrentCulture, Strings.Asst_Op_RemoveLanguage, AssistantText.Data(index.Name)));
                return null;
            }
            default:
                return $"Unknown op {op}; use {string.Join(", ", Ops)}.";
        }
    }

    // ---- delete_entries ----

    private AssistantTool DeleteEntries() => new()
    {
        Name = "delete_entries",
        Title = () => Strings.Asst_Tool_DeleteEntries,
        Description = "Delete whole entries. The person is always asked first. To remove only a term or a field, use update_entries.",
        Schema = Schema.Object(("termbase", TermbaseArg, false), ("entries", Schema.Array(Schema.Integer(null), "Entry numbers"), true)),
        Changes = true,
        AlwaysAsks = true,
        Group = ToolGroups.Editing,
        Check = args => PlanDelete(args).Problem is { } problem ? Error(problem) : null,
        Describe = args =>
        {
            var (t, entries, _) = PlanDelete(args);
            return string.Format(CultureInfo.CurrentCulture, Strings.Asst_Desc_DeleteEntries, entries.Count, AssistantText.Data(t?.Name), Some(entries.Select(FirstTerm).ToList()));
        },
        Run = async (args, cancel) =>
        {
            var (t, entries, problem) = PlanDelete(args);
            if (problem is not null) return Error(problem);
            var result = await Task.Run(() => t!.Termbase.DeleteEntries(entries.Select(e => e.Id), host.UserName, cancel: cancel), cancel);
            host.AfterWrite(t!);
            return new ToolOutcome(Json(new JsonObject { ["deleted"] = result.Deleted }),
                Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_EntriesDeleted, result.Deleted))
            {
                Changed = string.Format(CultureInfo.CurrentCulture, Strings.Asst_Chg_Deleted, AssistantText.Data(t!.Name), Some(entries.Select(FirstTerm).ToList())),
                Undo = Revert(t, result.Undo),
            };
        },
    };

    private (HostTermbase? Termbase, List<Entry> Entries, string? Problem) PlanDelete(JsonObject args)
    {
        var (t, problem) = Writable(args);
        if (t is null) return (null, [], problem);
        var ids = args.Ints("entries").Distinct().ToList();
        if (ids.Count == 0) return (t, [], "Give entries: entry numbers to delete.");
        var entries = new List<Entry>();
        foreach (var id in ids)
        {
            if (t.Termbase.GetEntry(id) is not { } entry) return (t, [], NoEntry(t, id) + " Nothing was deleted.");
            entries.Add(entry);
        }
        return (t, entries, null);
    }

    // ---- preview_batch and run_batch ----

    private static readonly string[] Verbs = ["change", "set", "add", "remove", "delete"];
    private static readonly string[] Matches = ["any", "contains", "exactly", "starts_with", "wildcard", "pattern"];

    private static JsonObject BatchSchema() => Schema.Object(
        ("termbase", TermbaseArg, false),
        ("verb", Schema.String("change: replace the matching text (Contains: each occurrence; pattern: with $1 groups) with value; set: give the field this value everywhere the definition places it; add: add the value as another occurrence; remove: remove the matching terms or field values; delete: delete the entries that match", Verbs), true),
        ("field", Schema.String("The field; leave out to act on terms"), false),
        ("match", Schema.String(null, Matches), false),
        ("text", Schema.String("What to match"), false),
        ("match_case", Schema.Boolean(null), false),
        ("value", Schema.String("The new value or replacement"), false),
        ("language", Schema.String("Only terms or fields of this language"), false),
        ("place", Schema.String("For a field placed at more than one level", "entry", "language", "term"), false),
        ("entries", Schema.Array(Schema.Integer(null), "Only these entries; leave out, with no search, for every entry"), false),
        ("search", Schema.String("Only the entries of this search (Best match, in language or the source language)"), false));

    private AssistantTool PreviewBatch() => new()
    {
        Name = "preview_batch",
        Title = () => Strings.Asst_Tool_PreviewBatch,
        Description = "What a change to many entries at once would do, without doing it: how many entries change, the first changes (before and after), and the entries left out with why. Run it with run_batch and the same arguments.",
        Schema = BatchSchema(),
        Group = ToolGroups.Editing,
        Run = async (args, cancel) =>
        {
            var (t, scope, change, problem) = PlanBatch(args);
            if (problem is not null) return Error(problem);
            var preview = await Task.Run(() => t!.Termbase.PreviewBatch(scope!, change!, cancel: cancel), cancel);
            _previews[args.ToJsonString()] = preview;
            var json = new JsonObject
            {
                ["entries_in_scope"] = preview.Entries,
                ["would_change"] = preview.Changes,
                ["unchanged"] = preview.Unchanged,
                ["left_out"] = preview.Skipped,
                ["samples"] = new JsonArray(preview.Samples.Take(20).Select(s => (JsonNode)new JsonObject
                {
                    ["entry"] = s.EntryId,
                    ["term"] = s.FirstTerm,
                    ["delete"] = s.Delete ? true : null,
                    ["edits"] = new JsonArray(s.Edits.Select(e => (JsonNode)new JsonObject
                    {
                        ["language"] = e.Language, ["term"] = e.Term, ["field"] = e.Field, ["before"] = e.Before, ["after"] = e.After,
                    }).ToArray()),
                }).ToArray()),
                ["left_out_why"] = new JsonArray(preview.Skips.Take(10).Select(s => (JsonNode)new JsonObject
                {
                    ["entry"] = s.EntryId, ["term"] = s.FirstTerm, ["why"] = s.TimedOut ? "the pattern ran too long" : s.Problem is { } p ? Problems([p with { IsError = true }]) : "",
                }).ToArray()),
            };
            return new ToolOutcome(Json(json), Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_BatchWouldChange, preview.Changes));
        },
    };

    /// <summary>Previews by their arguments, so run_batch's card can say what it will do without reading every entry again.</summary>
    private readonly Dictionary<string, BatchPreview> _previews = [];

    private AssistantTool RunBatch() => new()
    {
        Name = "run_batch",
        Title = () => Strings.Asst_Tool_RunBatch,
        Description = "Make a change to many entries at once, as preview_batch describes it; call preview_batch first with the same arguments. Entries the change would make invalid are left out. Deleting asks the person every time.",
        Schema = BatchSchema(),
        Changes = true,
        Group = ToolGroups.Editing,
        Check = args => PlanBatch(args).Problem is { } problem ? Error(problem) : null,
        Describe = args =>
        {
            var (t, scope, change, _) = PlanBatch(args);
            if (!_previews.TryGetValue(args.ToJsonString(), out var preview)) preview = t!.Termbase.PreviewBatch(scope!, change!);
            var examples = preview.Samples.Take(3).SelectMany(s => s.Edits.Take(1).Select(e => s.Delete
                ? AssistantText.Data(s.FirstTerm)
                : $"{AssistantText.Data(e.Before ?? "")} → {AssistantText.Data(e.After ?? "")}")).ToList();
            return string.Format(CultureInfo.CurrentCulture, change!.Verb == BatchVerb.Delete ? Strings.Asst_Desc_BatchDelete : Strings.Asst_Desc_Batch,
                preview.Changes, AssistantText.Data(t!.Name), string.Join("; ", examples));
        },
        Run = async (args, cancel) =>
        {
            var (t, scope, change, problem) = PlanBatch(args);
            if (problem is not null) return Error(problem);
            var result = await Task.Run(() => t!.Termbase.RunBatch(scope!, change!, host.UserName, cancel: cancel), cancel);
            host.AfterWrite(t!);
            _previews.Clear();
            return new ToolOutcome(Json(new JsonObject { ["changed"] = result.Changed, ["deleted"] = result.Deleted, ["left_out"] = result.Skipped }),
                Summary: string.Format(CultureInfo.CurrentCulture, Strings.Asst_BatchDone, result.Changed, result.Deleted))
            {
                Changed = result.Changed + result.Deleted == 0 ? null
                    : string.Format(CultureInfo.CurrentCulture, Strings.Asst_Chg_Batch, AssistantText.Data(t!.Name), result.Changed, result.Deleted),
                Undo = Revert(t!, result.Undo),
            };
        },
    };

    /// <summary>A batch change and its scope from the arguments, checked as the Batch window checks them.</summary>
    private (HostTermbase? Termbase, BatchScope? Scope, BatchChange? Change, string? Problem) PlanBatch(JsonObject args)
    {
        var (t, problem) = Writable(args);
        if (t is null) return (null, null, null, problem);
        var verb = args.Str("verb")?.ToLowerInvariant() switch
        {
            "change" => BatchVerb.Change, "set" => BatchVerb.Set, "add" => BatchVerb.Add, "remove" => BatchVerb.Remove, "delete" => BatchVerb.Delete,
            _ => (BatchVerb?)null,
        };
        if (verb is null) return (t, null, null, "Give verb: " + string.Join(", ", Verbs) + ".");
        var field = args.Str("field") is { } f ? FieldName(t.Termbase.Definition, f) : null;
        if (args.Str("field") is { } given && field is null) return (t, null, null, NoField(t, given));
        if (field is null && verb is BatchVerb.Set or BatchVerb.Add) return (t, null, null, $"{verb.ToString()!.ToLowerInvariant()} needs a field.");
        var mode = (args.Str("match") ?? (args.Str("text") is null ? "any" : "contains")).ToLowerInvariant() switch
        {
            "any" => MatchMode.Any, "contains" => MatchMode.Contains, "exactly" => MatchMode.Exactly, "starts_with" => MatchMode.StartsWith,
            "wildcard" => MatchMode.Wildcard, "pattern" => MatchMode.Pattern, _ => (MatchMode?)null,
        };
        if (mode is null) return (t, null, null, "Give match: " + string.Join(", ", Matches) + ".");
        var match = new BatchMatch(mode.Value, args.Str("text") ?? "", args.Bool("match_case", false));
        if (!match.IsComplete)
            return (t, null, null, match.PatternError() is { } at ? $"The pattern has a mistake at position {at}." : "Give text to match.");
        var languageGiven = args.Str("language");
        var index = Language(t.Termbase, languageGiven);
        if (languageGiven is not null && index is null) return (t, null, null, NoLanguage(t, languageGiven));
        DefinitionUsage.Place? place = args.Str("place") switch
        {
            "entry" => DefinitionUsage.Place.Entry, "language" => DefinitionUsage.Place.Language, "term" => DefinitionUsage.Place.Term, _ => null,
        };
        var value = args.Str("value") ?? "";
        if (field is not null && verb is BatchVerb.Change or BatchVerb.Set or BatchVerb.Add) value = Normalise(t.Termbase.Definition, field, value) ?? "";
        var change = new BatchChange(verb.Value, field, match, value) { Language = index?.Name, Place = place };

        BatchScope scope;
        if (args.Ints("entries") is { Count: > 0 } ids) scope = BatchScope.Of(ids);
        else if (args.Str("search") is { } text)
        {
            var source = index ?? Language(t.Termbase, host.SourceLanguage) ?? t.Termbase.Indexes.FirstOrDefault();
            if (source is null) return (t, null, null, $"{t.Name} has no languages.");
            scope = BatchScope.Hits(new SearchQuery(text, source.Id) { Mode = SearchMode.BestMatch });
        }
        else scope = BatchScope.All;
        return (t, scope, change, null);
    }
}
