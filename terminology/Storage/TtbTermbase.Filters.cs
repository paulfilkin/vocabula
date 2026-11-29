using System.Globalization;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Languages;

namespace Vocabula.Terminology.Storage;

/// <summary>Filters saved in a termbase, and the entries they select (#53, TDD 9.12).</summary>
public sealed partial class TtbTermbase
{
    /// <summary>The termbase's filters, by name.</summary>
    public List<TermbaseFilter> Filters()
    {
        lock (_gate)
        {
            return Query(_connection,
                "SELECT c.ObjectId, c.Name, c.Description, o.Description FROM mtCatalog c LEFT JOIN mtCatalogObjects o ON o.ObjectId = c.ObjectId WHERE c.ObjectType = $t",
                r =>
                {
                    var body = r.IsDBNull(3) ? "" : r.GetString(3);
                    var conditions = FilterXml.Read(body);
                    return new TermbaseFilter(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2), (IReadOnlyList<FilterCondition>?)conditions ?? [], conditions is not null);
                },
                ("$t", TtbSchema.CatalogFilter))
                .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    /// <summary>
    /// Saves a filter in the format Trados Studio and MultiTerm read: a new one (<paramref name="id"/> null) or over the
    /// one with that number.  Another filter with the same name (ignoring case) refuses it with
    /// <see cref="TermbaseError.FilterNameTaken"/>.  Returns the filter's number.
    /// </summary>
    public long SaveFilter(long? id, string name, string description, IReadOnlyList<FilterCondition> conditions)
    {
        EnsureWritable();
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("A filter needs a name.", nameof(name));
        var body = FilterXml.Write(conditions, Definition);
        lock (_gate)
        {
            var taken = Scalar<long>(_connection, "SELECT COUNT(*) FROM mtCatalog WHERE ObjectType = $t AND Name = $n COLLATE NOCASE AND ObjectId != $i",
                ("$t", TtbSchema.CatalogFilter), ("$n", name), ("$i", id ?? -1));
            if (taken > 0) throw new TermbaseException(TermbaseError.FilterNameTaken, name);
            using var tx = _connection.BeginTransaction();
            long objectId;
            if (id is long existing)
            {
                Execute(_connection, "UPDATE mtCatalog SET Name = $n, Description = $d WHERE ObjectId = $i AND ObjectType = $t",
                    ("$n", name), ("$d", description), ("$i", existing), ("$t", TtbSchema.CatalogFilter));
                Execute(_connection, "UPDATE mtCatalogObjects SET Description = $b WHERE ObjectId = $i", ("$b", body), ("$i", existing));
                objectId = existing;
            }
            else objectId = AddFilter(_connection, name, description, body, system: false);
            tx.Commit();
            return objectId;
        }
    }

    private static long AddFilter(Microsoft.Data.Sqlite.SqliteConnection c, string name, string description, string body, bool system)
    {
        Execute(c, "INSERT INTO mtCatalog (Name, UserId, RoleId, ObjectType, SystemObject, Description, Version) VALUES ($n, -1, -1, $t, $s, $d, $v)",
            ("$n", name), ("$t", TtbSchema.CatalogFilter), ("$s", system ? 1 : 0), ("$d", description), ("$v", TtbSchema.CatalogVersion));
        var objectId = Scalar<long>(c, "SELECT last_insert_rowid()");
        Execute(c, "INSERT INTO mtCatalogObjects (ObjectId, Description) VALUES ($i, $b)", ("$i", objectId), ("$b", body));
        return objectId;
    }

    /// <summary>Deletes a filter.</summary>
    public void DeleteFilter(long id)
    {
        EnsureWritable();
        lock (_gate)
        {
            using var tx = _connection.BeginTransaction();
            Execute(_connection, "DELETE FROM mtCatalogObjects WHERE ObjectId = $i AND ObjectId IN (SELECT ObjectId FROM mtCatalog WHERE ObjectType = $t)", ("$i", id), ("$t", TtbSchema.CatalogFilter));
            Execute(_connection, "DELETE FROM mtCatalog WHERE ObjectId = $i AND ObjectType = $t", ("$i", id), ("$t", TtbSchema.CatalogFilter));
            tx.Commit();
        }
    }

    /// <summary>A filter vocabula puts in a new termbase: its name, description and conditions (the names come from the interface).</summary>
    public sealed record StarterFilter(string Name, string Description, IReadOnlyList<FilterCondition> Conditions);

    // ---- which entries ----

    /// <summary>
    /// The entries the conditions select (#53, TDD 9.12).  Conditions joined by and are taken together and the groups
    /// joined by or, as Trados Studio and MultiTerm do.  <see cref="FilterCondition.Source"/> and
    /// <see cref="FilterCondition.Target"/> stand for <paramref name="source"/> and <paramref name="target"/> (when
    /// null, they match no language).  Text compares ignoring case by the language's rules; dates by the day; numbers
    /// as numbers.  "Is not", "doesn't start with" and "doesn't contain" select entries with no such value.  No
    /// conditions select every entry.
    /// </summary>
    public HashSet<int> FilterEntries(IReadOnlyList<FilterCondition> conditions, string? source = null, string? target = null, CancellationToken cancel = default)
    {
        HashSet<int> all;
        lock (_gate) all = Query(_connection, "SELECT ConceptId FROM mtConcepts", r => r.GetInt32(0)).ToHashSet();
        if (conditions.Count == 0) return all;
        var groups = new List<HashSet<int>>();
        HashSet<int>? group = null;
        for (var i = 0; i < conditions.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var c = conditions[i];
            c = c with
            {
                Index = c.Index switch
                {
                    FilterCondition.Source => source ?? FilterCondition.Source,
                    FilterCondition.Target => target ?? FilterCondition.Target,
                    _ => c.Index,
                },
            };
            var set = Select(c, all);
            if (i == 0 || c.And) { if (group is null) group = set; else group.IntersectWith(set); }
            else
            {
                groups.Add(group!);
                group = set;
            }
        }
        groups.Add(group!);
        var result = groups[0];
        foreach (var g in groups.Skip(1)) result.UnionWith(g);
        return result;
    }

    /// <summary>The entries one condition selects.</summary>
    private HashSet<int> Select(FilterCondition c, HashSet<int> all)
    {
        if (c.Operator is FilterOperator.HasSynonyms or FilterOperator.NoSynonyms)
        {
            var many = Synonyms(c.HasLanguage ? c.Index : null);
            return c.Operator == FilterOperator.HasSynonyms ? many : Except(all, many);
        }
        var values = Values(c);
        var type = c.Subject switch
        {
            FilterSubject.CreatedOn or FilterSubject.ChangedOn => FieldType.Date,
            FilterSubject.EntryNumber => FieldType.Number,
            FilterSubject.Field => c.Field is { } f ? Definition.Field(f)?.Type ?? FieldType.Text : FieldType.Text,
            _ => FieldType.Text,
        };
        HashSet<int> Where(Func<(int Entry, string Value, CultureInfo Culture), bool> test) =>
            values.Where(test).Select(v => v.Entry).ToHashSet();
        bool IsLink(string v) => v.StartsWith(XrefMarker, StringComparison.Ordinal);

        HashSet<int> set;
        switch (c.Operator)
        {
            case FilterOperator.IsMissing:
                set = Except(all, Where(v => v.Value.Trim().Length > 0));
                break;
            case FilterOperator.IsNotMissing:
                set = Where(v => v.Value.Trim().Length > 0);
                break;
            case FilterOperator.HasXRef:
                set = Where(v => IsLink(v.Value));
                break;
            case FilterOperator.XRefTo:
                set = Where(v => IsLink(v.Value) && v.Culture.CompareInfo.IndexOf(v.Value[XrefMarker.Length..], c.Value1, CompareOptions.IgnoreCase) >= 0);
                break;
            default:
                if (type == FieldType.Boolean)
                {
                    var ticked = Where(v => FieldValues.IsTrue(v.Value));
                    var wantTicked = FieldValues.IsTrue(c.Value1) || c.Value1 is "1" or "true";
                    if (c.Operator == FilterOperator.NotEqual) wantTicked = !wantTicked;
                    set = wantTicked ? ticked : Except(all, ticked);
                    break;
                }
                var negative = c.Operator is FilterOperator.NotEqual or FilterOperator.DoesntBeginWith or FilterOperator.DoesntContain;
                var op = c.Operator switch
                {
                    FilterOperator.NotEqual => FilterOperator.Equals,
                    FilterOperator.DoesntBeginWith => FilterOperator.BeginsWith,
                    FilterOperator.DoesntContain => FilterOperator.Contains,
                    _ => c.Operator,
                };
                var matching = Where(v => !IsLink(v.Value) && Test(op, type, v.Value, c.Value1, c.Value2, v.Culture));
                set = negative ? Except(all, matching) : matching;
                break;
        }
        if (c.Terms == FilterTerms.Synonym && c.Subject == FilterSubject.Term) set.IntersectWith(Synonyms(c.HasLanguage ? c.Index : null));
        return set;
    }

    private static HashSet<int> Except(HashSet<int> all, HashSet<int> these)
    {
        var rest = new HashSet<int>(all);
        rest.ExceptWith(these);
        return rest;
    }

    /// <summary>Whether a value passes an operator, for its type.</summary>
    internal static bool Test(FilterOperator op, FieldType type, string value, string v1, string v2, CultureInfo culture)
    {
        if (type == FieldType.Date)
        {
            if (FilterXml.DateKey(value) is not { } day || FilterXml.DateKey(v1) is not { } a) return false;
            return op switch
            {
                FilterOperator.Greater => string.CompareOrdinal(day, a) > 0,
                FilterOperator.Less => string.CompareOrdinal(day, a) < 0,
                FilterOperator.Between => FilterXml.DateKey(v2) is { } b && string.CompareOrdinal(day, a) >= 0 && string.CompareOrdinal(day, b) <= 0,
                FilterOperator.Equals or FilterOperator.BeginsWith => day == a,
                _ => false,
            };
        }
        if (type == FieldType.Number)
        {
            if (FilterXml.ParseNumber(value) is not { } n || FilterXml.ParseNumber(v1) is not { } a) return false;
            return op switch
            {
                FilterOperator.Greater => n > a,
                FilterOperator.Less => n < a,
                FilterOperator.Between => FilterXml.ParseNumber(v2) is { } b && n >= a && n <= b,
                FilterOperator.Equals => n == a,
                _ => false,
            };
        }
        var compare = culture.CompareInfo;
        const CompareOptions ignore = CompareOptions.IgnoreCase;
        var text = value.Trim();
        return op switch
        {
            FilterOperator.Equals => compare.Compare(text, v1.Trim(), ignore) == 0,
            FilterOperator.BeginsWith => compare.IsPrefix(text, v1, ignore),
            FilterOperator.Contains => compare.IndexOf(text, v1, ignore) >= 0,
            FilterOperator.EndsWith => compare.IsSuffix(text, v1, ignore),
            FilterOperator.Greater => compare.Compare(text, v1, ignore) > 0,
            FilterOperator.Less => compare.Compare(text, v1, ignore) < 0,
            FilterOperator.Between => compare.Compare(text, v1, ignore) >= 0 && compare.Compare(text, v2, ignore) <= 0,
            _ => false,
        };
    }

    /// <summary>The values a condition looks at: each with its entry and its language's culture.</summary>
    private List<(int Entry, string Value, CultureInfo Culture)> Values(FilterCondition c)
    {
        var cultures = _indexes.ToDictionary(i => i.Name, i => MultiTermLocales.ToCulture(i.Locale) ?? CultureInfo.InvariantCulture, StringComparer.OrdinalIgnoreCase);
        CultureInfo CultureOf(string? index) => index is not null && cultures.TryGetValue(index, out var ci) ? ci : CultureInfo.InvariantCulture;
        var language = c.HasLanguage ? c.Index : null;
        lock (_gate)
        {
            if (c.Subject == FilterSubject.EntryNumber)
                return Query(_connection, "SELECT ConceptId FROM mtConcepts", r => (r.GetInt32(0), r.GetInt32(0).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)).ToList();
            if (c.Subject == FilterSubject.Term && c.Terms != FilterTerms.First && c.Path != FilterCondition.FirstTermPath)
            {
                var sql = "SELECT t.ConceptId, t.TermText, i.Name FROM mtTerms t JOIN mtIndexes i ON i.Id = t.IndexId" + (language is null ? "" : " WHERE i.Name = $n COLLATE NOCASE");
                return Query(_connection, sql, r => (r.GetInt32(0), r.GetString(1), CultureOf(r.GetString(2))), ("$n", language)).ToList();
            }
            // Fields, history and the first term: the field index (research 2.5).
            var path = c.Subject == FilterSubject.Term ? FilterCondition.FirstTermPath : c.Path;
            var level = c.Subject == FilterSubject.Term ? FilterLevel.Language : c.Level;
            var where = "Path = $p AND Level = $l" + (language is null || level == FilterLevel.Entry ? "" : " AND [Index] = $n COLLATE NOCASE");
            return Query(_connection, $"SELECT EntryId, COALESCE(CompleteValue, Value), [Index] FROM mtFieldsValues WHERE {where}",
                r => (r.GetInt32(0), r.IsDBNull(1) ? "" : r.GetString(1), CultureOf(r.IsDBNull(2) ? null : r.GetString(2))),
                ("$p", path), ("$l", (int)level), ("$n", language)).ToList();
        }
    }

    /// <summary>Entries with two or more terms in the language (in any one language, when null).</summary>
    private HashSet<int> Synonyms(string? language)
    {
        lock (_gate)
        {
            var sql = language is null
                ? "SELECT ConceptId FROM mtTerms GROUP BY ConceptId, IndexId HAVING COUNT(*) >= 2"
                : "SELECT t.ConceptId FROM mtTerms t JOIN mtIndexes i ON i.Id = t.IndexId WHERE i.Name = $n COLLATE NOCASE GROUP BY t.ConceptId HAVING COUNT(*) >= 2";
            return Query(_connection, sql, r => r.GetInt32(0), ("$n", language)).ToHashSet();
        }
    }
}
