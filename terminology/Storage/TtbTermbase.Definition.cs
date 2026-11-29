using System.Globalization;
using System.Xml.Linq;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;

namespace Vocabula.Terminology.Storage;

/// <summary>
/// What a termbase's entries use of its definition: terms in each language, entries using each field and where, and
/// the picklist values in use.  A definition change may leave out what entries use only as its
/// <see cref="DefinitionChanges"/> say (TDD 9.4, #57).
/// </summary>
public sealed class DefinitionUsage
{
    /// <summary>Where a field is used: the entry, a language, a term, or inside another field.</summary>
    public enum Place { Entry = 0, Language = 1, Term = 2, SubField = 3 }

    public int Entries { get; init; }

    /// <summary>Terms by language (index) name.</summary>
    public Dictionary<string, int> Terms { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Entries using each field, anywhere.</summary>
    public Dictionary<string, int> Fields { get; } = new(StringComparer.Ordinal);

    /// <summary>Entries using each field at each place.</summary>
    public Dictionary<(string Field, Place Place), int> Places { get; } = [];

    /// <summary>The values in use of each picklist field.</summary>
    public Dictionary<string, HashSet<string>> PicklistValues { get; } = new(StringComparer.Ordinal);

    public int TermsIn(string language) => Terms.GetValueOrDefault(language);

    public int EntriesUsing(string field) => Fields.GetValueOrDefault(field);

    public bool ValueInUse(string field, string value) => PicklistValues.TryGetValue(field, out var v) && v.Contains(value);

    /// <summary>A termbase with no entries uses nothing.</summary>
    public static DefinitionUsage None { get; } = new();
}

public sealed partial class TtbTermbase
{
    private const string XrefMarker = "_#_hasXref_#_|";

    /// <summary>What the entries use of the definition, from the term table and the field index.</summary>
    public DefinitionUsage Usage()
    {
        lock (_gate) return UsageCore();
    }

    private DefinitionUsage UsageCore()
    {
        var usage = new DefinitionUsage { Entries = (int)Scalar<long>(_connection, "SELECT COUNT(*) FROM mtConcepts") };
        foreach (var (name, count) in Query(_connection,
            "SELECT i.Name, COUNT(*) FROM mtTerms t JOIN mtIndexes i ON i.Id = t.IndexId GROUP BY i.Name",
            r => (r.GetString(0), r.GetInt32(1))))
            usage.Terms[name] = usage.Terms.GetValueOrDefault(name) + count;

        // Field rows have paths like dG[d/@type='Note']/d; level 0, 1 or 2 is the entry, a language or a term.
        var anywhere = new Dictionary<string, HashSet<long>>(StringComparer.Ordinal);
        foreach (var (path, level, entry) in Query(_connection,
            "SELECT DISTINCT Path, Level, EntryId FROM mtFieldsValues WHERE Path LIKE 'dG[%'",
            r => (r.GetString(0), r.GetInt32(1), r.GetInt64(2))))
        {
            if (FieldOfPath(path) is not { } field) continue;
            var key = (field, (DefinitionUsage.Place)Math.Clamp(level, 0, 2));
            usage.Places[key] = usage.Places.GetValueOrDefault(key) + 1;
            (anywhere.TryGetValue(field, out var set) ? set : anywhere[field] = []).Add(entry);
        }

        foreach (var field in Definition.Fields.Where(f => f.Type == FieldType.Picklist))
        {
            var values = Query(_connection,
                "SELECT DISTINCT COALESCE(CompleteValue, Value) FROM mtFieldsValues WHERE Path = $p",
                r => r.GetString(0), ("$p", $"dG[d/@type='{field.Name}']/d"))
                .Where(v => !v.StartsWith(XrefMarker, StringComparison.Ordinal));
            usage.PicklistValues[field.Name] = new HashSet<string>(values, StringComparer.Ordinal);
        }

        // Fields inside fields aren't in the field index; when the structure has any, the entries are read.
        if (Definition.Structure.Descendants().Any(n => n.Level == StructureLevel.Field && n.Children.Any(c => c.Level == StructureLevel.Field)))
        {
            foreach (var (id, text) in Query(_connection, "SELECT ConceptId, Text FROM mtConcepts", r => (r.GetInt64(0), r.GetString(1))))
            {
                XElement xml;
                try { xml = EntryXml.Expand(text); }
                catch (System.Xml.XmlException) { continue; }
                var inEntry = xml.Descendants("descripGrp")
                    .Where(g => g.Parent?.Name.LocalName == "descripGrp")
                    .Select(g => (string?)g.Element("descrip")?.Attribute("type"))
                    .OfType<string>().Where(f => f.Length > 0).Distinct(StringComparer.Ordinal);
                foreach (var field in inEntry)
                {
                    var key = (field, DefinitionUsage.Place.SubField);
                    usage.Places[key] = usage.Places.GetValueOrDefault(key) + 1;
                    (anywhere.TryGetValue(field, out var set) ? set : anywhere[field] = []).Add(id);
                }
            }
        }
        foreach (var (field, entries) in anywhere) usage.Fields[field] = entries.Count;
        return usage;
    }

    private static string? FieldOfPath(string path)
    {
        const string start = "dG[d/@type='", end = "']/d";
        return path.StartsWith(start, StringComparison.Ordinal) && path.EndsWith(end, StringComparison.Ordinal) && path.Length > start.Length + end.Length
            ? path[start.Length..^end.Length]
            : null;
    }

    /// <summary>
    /// What saving a changed definition with <paramref name="changes"/> would do to the entries, one line per change
    /// with the entries it touches (#57).  Reads only; counts come from the term table and the field index.
    /// </summary>
    public List<DefinitionEffect> PreviewDefinition(DefinitionChanges changes)
    {
        lock (_gate)
        {
            var usage = UsageCore();
            var effects = new List<DefinitionEffect>();
            int EntriesIn(TermIndex index) => (int)Scalar<long>(_connection, "SELECT COUNT(DISTINCT ConceptId) FROM mtTerms WHERE IndexId = $i", ("$i", index.Id));

            foreach (var r in changes.LanguageRenames)
                if (FindIndex(r.OldName, r.OldLocale) is { } index)
                    effects.Add(new(EffectKind.RenameLanguage, r.OldName, EntriesIn(index), To: r.NewName));
            var removed = _indexes.Where(i => changes.RemovedLanguages.Contains(i.Name)).ToList();
            foreach (var index in removed)
                effects.Add(new(EffectKind.RemoveLanguage, index.Name, EntriesIn(index)));
            if (removed.Count > 0)
            {
                var ids = string.Join(",", removed.Select(i => i.Id.ToString(CultureInfo.InvariantCulture)));
                var orphans = (int)Scalar<long>(_connection,
                    $"SELECT COUNT(*) FROM (SELECT ConceptId FROM mtTerms GROUP BY ConceptId HAVING SUM(CASE WHEN IndexId IN ({ids}) THEN 0 ELSE 1 END) = 0)");
                if (orphans > 0) effects.Add(new(EffectKind.EntriesDeleted, "", orphans));
            }

            foreach (var (from, to) in changes.FieldRenames)
                effects.Add(new(EffectKind.RenameField, from, usage.EntriesUsing(from), To: to));
            foreach (var field in changes.RemovedFields)
                effects.Add(new(EffectKind.RemoveField, field, usage.EntriesUsing(field)));
            foreach (var (field, place) in changes.RemovedPlaces.Where(p => !changes.RemovedFields.Contains(p.Field)))
                effects.Add(new(EffectKind.RemoveFieldAt, field, usage.Places.GetValueOrDefault((field, place)), Place: place));
            foreach (var v in changes.Values.Where(v => !changes.RemovedFields.Contains(v.Field)))
            {
                var entries = (int)Scalar<long>(_connection,
                    "SELECT COUNT(DISTINCT EntryId) FROM mtFieldsValues WHERE Path = $p AND COALESCE(CompleteValue, Value) = $v",
                    ("$p", $"dG[d/@type='{v.Field}']/d"), ("$v", v.OldValue));
                effects.Add(v.NewValue is null
                    ? new(EffectKind.ClearValue, v.OldValue, entries, Field: v.Field)
                    : new(EffectKind.ChangeValue, v.OldValue, entries, To: v.NewValue, Field: v.Field));
            }
            return effects;
        }
    }

    /// <summary>
    /// Saves a changed definition in one transaction: the definition with its schema and templates, the default input
    /// model, the name, description and copyright, and the language and field tables.  Languages and fields may be
    /// added; one that no entry uses may be removed or (a field) change its type, and picklist values no entry uses may
    /// go.  What entries use may be renamed or removed only as <paramref name="changes"/> says (#57): every entry it
    /// touches is rewritten, with its terms and field index rows, and given a modification by <paramref name="user"/>
    /// when one is named; an entry left with no terms (its only terms were in removed languages) is deleted.  Anything
    /// else is refused with a <see cref="TermbaseException"/> and nothing changes.  The termbase then reads its
    /// definition again.
    /// </summary>
    public void UpdateDefinition(TermbaseDefinition definition, DefinitionChanges? changes = null, string? user = null)
    {
        EnsureWritable();
        if (DefinitionCheck.Check(definition) is [var first, ..])
            throw new TermbaseException(TermbaseError.DefinitionInvalid, first.Kind.ToString());
        changes ??= new DefinitionChanges();
        string Renamed(string field) => changes.FieldRenames.TryGetValue(field, out var to) ? to : field;
        var oldNames = changes.FieldRenames.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);
        string Stored(string field) => oldNames.TryGetValue(field, out var from) ? from : field;

        lock (_gate)
        {
            try
            {
                SaveDefinition(definition, changes, user, Renamed, Stored);
            }
            finally
            {
                // After the transaction, committed or rolled back: the definition and languages as the file has them.
                Load();
                TermsChanged();
            }
        }
    }

    private void SaveDefinition(TermbaseDefinition definition, DefinitionChanges changes, string? user, Func<string, string> Renamed, Func<string, string> Stored)
    {
        using var tx = _connection.BeginTransaction();
        var usage = UsageCore();

        // Languages: renamed in place (the index keeps its id); one no longer wanted goes if it has no terms or its
        // removal was asked for; new ones are added.
        var removedIndexes = new List<long>();
        var kept = new List<(string Name, string Locale)>();
        foreach (var index in _indexes)
        {
            var rename = changes.LanguageRenames.FirstOrDefault(r => Same(r.OldName, index.Name) && Same(r.OldLocale, index.Locale));
            var (name, locale) = rename is null ? (index.Name, index.Locale) : (rename.NewName, rename.NewLocale);
            if (definition.Languages.Any(l => Same(l.Name, name) && Same(l.Locale, locale)))
            {
                if (rename is not null)
                    Execute(_connection, "UPDATE mtIndexes SET Name = $n, Locale = $l WHERE Id = $i", ("$n", name), ("$l", locale), ("$i", index.Id));
                kept.Add((name, locale));
                continue;
            }
            var terms = Scalar<long>(_connection, "SELECT COUNT(*) FROM mtTerms WHERE IndexId = $i", ("$i", index.Id));
            if (terms > 0 && !changes.RemovedLanguages.Contains(index.Name))
                throw new TermbaseException(TermbaseError.LanguageInUse, index.Name, terms.ToString(CultureInfo.InvariantCulture));
            removedIndexes.Add(index.Id);
        }
        foreach (var lang in definition.Languages.Where(l => !kept.Any(k => Same(k.Name, l.Name) && Same(k.Locale, l.Locale))))
            Execute(_connection, "INSERT INTO mtIndexes (Name, Locale) VALUES ($n, $l)", ("$n", lang.Name), ("$l", lang.Locale));

        // Fields: renamed (in two steps, as names are the key and two may swap); one no longer wanted goes if no entry
        // uses it or its removal was asked for; a used one keeps its type, and its used values unless the changes say
        // what entries get instead.
        var stored = Query(_connection, "SELECT Name, Type FROM mtFields", r => (Name: r.GetString(0), Type: r.GetInt32(1))).ToList();
        foreach (var (name, _) in stored.Where(s => definition.Field(Renamed(s.Name)) is null))
        {
            if (usage.EntriesUsing(name) is > 0 and var n && !changes.RemovedFields.Contains(name))
                throw new TermbaseException(TermbaseError.FieldInUse, name, n.ToString(CultureInfo.InvariantCulture));
            Execute(_connection, "DELETE FROM mtFields WHERE Name = $n", ("$n", name));
        }
        var renamed = stored.Where(s => Renamed(s.Name) != s.Name && definition.Field(Renamed(s.Name)) is not null).ToList();
        foreach (var (name, _) in renamed)
            Execute(_connection, "UPDATE mtFields SET Name = $t WHERE Name = $n", ("$n", name), ("$t", "\u0001" + name));
        foreach (var (name, _) in renamed)
            Execute(_connection, "UPDATE mtFields SET Name = $t WHERE Name = $n", ("$n", "\u0001" + name), ("$t", Renamed(name)));
        foreach (var field in definition.Fields)
        {
            var from = Stored(field.Name);
            var was = stored.FirstOrDefault(s => s.Name == from && definition.Field(Renamed(s.Name)) is not null);
            if (was.Name is null)
            {
                Execute(_connection, "INSERT INTO mtFields (Name, Type) VALUES ($n, $t)", ("$n", field.Name), ("$t", (int)field.Type));
                continue;
            }
            if (was.Type != (int)field.Type)
            {
                if (usage.EntriesUsing(from) > 0) throw new TermbaseException(TermbaseError.FieldTypeInUse, from);
                Execute(_connection, "UPDATE mtFields SET Type = $t WHERE Name = $n", ("$n", field.Name), ("$t", (int)field.Type));
            }
            if (field.Type == FieldType.Picklist && usage.PicklistValues.TryGetValue(from, out var used))
                foreach (var value in used.Where(v => !field.Picklist.Contains(v)))
                    if (!changes.Values.Any(c => c.Field == from && c.OldValue == value))
                        throw new TermbaseException(TermbaseError.PicklistValueInUse, from, value);
        }

        // Where entries use a field, the structure must still place it, unless it goes from there.
        foreach (var ((field, place), entries) in usage.Places)
        {
            if (changes.RemovedFields.Contains(field) || changes.RemovedPlaces.Contains((field, place))) continue;
            if (!Places(definition, Renamed(field), place))
                throw new TermbaseException(TermbaseError.FieldPlaceInUse, field, entries.ToString(CultureInfo.InvariantCulture));
        }

        // The entries, with the languages as they now are; then the languages that went, with any terms left.
        _indexes = Query(_connection, "SELECT Id, Name, Locale FROM mtIndexes ORDER BY Id", r => new TermIndex(r.GetInt64(0), r.GetString(1), r.GetString(2))).ToList();
        if (!changes.IsEmpty) RewriteEntries(changes, user);
        foreach (var id in removedIndexes)
        {
            Execute(_connection, "DELETE FROM mtTerms WHERE IndexId = $i", ("$i", id));
            Execute(_connection, "DELETE FROM mtIndexes WHERE Id = $i", ("$i", id));
        }

        var xml = definition.ToXml();
        var text = xml.ToString(SaveOptions.DisableFormatting);
        var schema = xml.Element("Schema")!.Element("Schema")!.ToString(SaveOptions.DisableFormatting);
        Execute(_connection, "UPDATE mtCatalogObjects SET Description = $d WHERE ObjectId = $i", ("$d", text), ("$i", TtbSchema.DefinitionObjectId));
        Execute(_connection,
            "UPDATE mtCatalogObjects SET Description = $d WHERE ObjectId IN (SELECT ObjectId FROM mtCatalog WHERE ObjectType = $t AND Name = 'Default input model')",
            ("$d", text), ("$t", TtbSchema.CatalogInputModel));
        Execute(_connection, "INSERT OR REPLACE INTO mtSystem (Name, Value) VALUES ('definition', $v)", ("$v", schema));
        // Input models carry the definition's schema too (#65).
        RewriteInputModels(definition, changes, Renamed);
        foreach (var (id, value, name) in new[]
        {
            (TtbSchema.BlobFriendlyName, definition.Name, "FriendlyName"),
            (TtbSchema.BlobDescription, definition.Description, "Description"),
            (TtbSchema.BlobCopyright, definition.Copyright, "txt"),
        })
        {
            Execute(_connection, "DELETE FROM mtBlobs WHERE ObjectId = $i", ("$i", id));
            AddBlob(_connection, id, value, name);
        }
        tx.Commit();
    }

    /// <summary>
    /// Rewrites every entry the changes touch, a batch at a time, inside the caller's transaction.  An entry left with
    /// no terms goes, unless another program has it locked, which stops the whole change.
    /// </summary>
    private void RewriteEntries(DefinitionChanges changes, string? user)
    {
        var now = DateTime.Now;
        var after = 0L;
        while (true)
        {
            var batch = Query(_connection, "SELECT ConceptId, Text FROM mtConcepts WHERE ConceptId > $a ORDER BY ConceptId LIMIT 500",
                r => (Id: r.GetInt64(0), Text: r.GetString(1)), ("$a", after)).ToList();
            if (batch.Count == 0) return;
            after = batch[^1].Id;
            foreach (var (id, text) in batch)
            {
                Entry entry;
                try { entry = Entry.FromStored(text); }
                catch (System.Xml.XmlException) { continue; }
                var hadTerms = EntryRewrite.HasTerms(entry);
                if (!EntryRewrite.Apply(entry, changes)) continue;
                if (hadTerms && !EntryRewrite.HasTerms(entry))
                {
                    if (Scalar<long>(_connection, "SELECT COUNT(*) FROM mtLocks WHERE ConceptId = $id", ("$id", id)) > 0)
                        throw new TermbaseException(TermbaseError.EntryLocked, id.ToString(CultureInfo.InvariantCulture));
                    Execute(_connection, "DELETE FROM mtTerms WHERE ConceptId = $id", ("$id", id));
                    Execute(_connection, "DELETE FROM mtBlobs WHERE ConceptId = $id AND ObjectId > 0", ("$id", id));
                    Execute(_connection, "DELETE FROM mtFieldsValues WHERE EntryId = $id", ("$id", id));
                    Execute(_connection, "DELETE FROM mtConcepts WHERE ConceptId = $id", ("$id", id));
                    continue;
                }
                entry.Id = (int)id;
                if (!string.IsNullOrEmpty(user)) StampModified(entry.Xml, user, now);
                WriteEntry(entry, insert: false);
            }
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the structure places a field at a place: directly at the entry, language or term level, or inside a field.</summary>
    private static bool Places(TermbaseDefinition def, string field, DefinitionUsage.Place place)
    {
        static bool Direct(StructureNode? level, string name) =>
            level?.Children.Any(c => c.Level == StructureLevel.Field && c.Name == name) == true;
        return place switch
        {
            DefinitionUsage.Place.Entry => Direct(def.Structure, field),
            DefinitionUsage.Place.Language => Direct(def.IndexLevel, field),
            DefinitionUsage.Place.Term => Direct(def.TermLevel, field),
            _ => def.Structure.Descendants().Any(n => n.Level == StructureLevel.Field && Direct(n, field)),
        };
    }
}
