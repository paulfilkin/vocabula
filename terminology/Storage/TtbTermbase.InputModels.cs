using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;

namespace Vocabula.Terminology.Storage;

/// <summary>Input models saved in a termbase (#65, TDD 9.13).</summary>
public sealed partial class TtbTermbase
{
    /// <summary>The termbase's input models by name, other than the default one, which holds the definition.</summary>
    public List<TermbaseInputModel> InputModels()
    {
        lock (_gate) return ReadInputModels(_connection).OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static List<TermbaseInputModel> ReadInputModels(SqliteConnection c) =>
        Query(c,
            "SELECT m.ObjectId, m.Name, m.Description, o.Description FROM mtCatalog m LEFT JOIN mtCatalogObjects o ON o.ObjectId = m.ObjectId WHERE m.ObjectType = $t AND m.Name != $d",
            r => new TermbaseInputModel(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2), InputModelXml.Read(r.IsDBNull(3) ? "" : r.GetString(3))),
            ("$t", TtbSchema.CatalogInputModel), ("$d", InputModelXml.DefaultName)).ToList();

    /// <summary>
    /// Saves an input model in the form Trados Studio reads: a new one (<paramref name="id"/> null) or over the one with
    /// that number.  A name another input model has (ignoring case, the default one's included) refuses it with
    /// <see cref="TermbaseError.InputModelNameTaken"/>.  Fields the definition doesn't place where the model says are
    /// left out.  Returns the model's number.
    /// </summary>
    public long SaveInputModel(long? id, string name, string description, IReadOnlyList<InputModelField> fields)
    {
        EnsureWritable();
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("An input model needs a name.", nameof(name));
        var body = InputModelXml.Write(Definition, Placed(Definition, fields));
        lock (_gate)
        {
            var taken = Scalar<long>(_connection, "SELECT COUNT(*) FROM mtCatalog WHERE ObjectType = $t AND Name = $n COLLATE NOCASE AND ObjectId != $i",
                ("$t", TtbSchema.CatalogInputModel), ("$n", name), ("$i", id ?? -1));
            if (taken > 0) throw new TermbaseException(TermbaseError.InputModelNameTaken, name);
            using var tx = _connection.BeginTransaction();
            long objectId;
            if (id is long existing)
            {
                Execute(_connection, "UPDATE mtCatalog SET Name = $n, Description = $d WHERE ObjectId = $i AND ObjectType = $t",
                    ("$n", name), ("$d", description), ("$i", existing), ("$t", TtbSchema.CatalogInputModel));
                Execute(_connection, "UPDATE mtCatalogObjects SET Description = $b WHERE ObjectId = $i", ("$b", body), ("$i", existing));
                objectId = existing;
            }
            else
            {
                Execute(_connection, "INSERT INTO mtCatalog (Name, UserId, RoleId, ObjectType, SystemObject, Description, Version) VALUES ($n, -1, -1, $t, 0, $d, $v)",
                    ("$n", name), ("$t", TtbSchema.CatalogInputModel), ("$d", description), ("$v", TtbSchema.CatalogVersion));
                objectId = Scalar<long>(_connection, "SELECT last_insert_rowid()");
                Execute(_connection, "INSERT INTO mtCatalogObjects (ObjectId, Description) VALUES ($i, $b)", ("$i", objectId), ("$b", body));
            }
            tx.Commit();
            return objectId;
        }
    }

    /// <summary>Deletes an input model (never the default one).</summary>
    public void DeleteInputModel(long id)
    {
        EnsureWritable();
        lock (_gate)
        {
            using var tx = _connection.BeginTransaction();
            const string mine = "SELECT ObjectId FROM mtCatalog WHERE ObjectType = $t AND Name != $d";
            Execute(_connection, $"DELETE FROM mtCatalogObjects WHERE ObjectId = $i AND ObjectId IN ({mine})", ("$i", id), ("$t", TtbSchema.CatalogInputModel), ("$d", InputModelXml.DefaultName));
            Execute(_connection, $"DELETE FROM mtCatalog WHERE ObjectId = $i AND ObjectId IN ({mine})", ("$i", id), ("$t", TtbSchema.CatalogInputModel), ("$d", InputModelXml.DefaultName));
            tx.Commit();
        }
    }

    /// <summary>The fields the definition places where the model says, once each.</summary>
    private static List<InputModelField> Placed(TermbaseDefinition def, IEnumerable<InputModelField> fields)
    {
        bool At(StructureNode? level, string name) => level?.Children.Any(c => c.Level == StructureLevel.Field && c.Name == name) == true;
        bool Placed(InputModelField f) => f.Place switch
        {
            DefinitionUsage.Place.Entry => At(def.Structure, f.Name),
            DefinitionUsage.Place.Language => At(def.IndexLevel, f.Name),
            DefinitionUsage.Place.Term => At(def.TermLevel, f.Name),
            _ => false,
        };
        return fields.Where(Placed).DistinctBy(f => (f.Name, f.Place)).ToList();
    }

    /// <summary>
    /// After the definition changes (inside its transaction): each input model written again against it, following
    /// renamed fields and picklist values and leaving out fields no longer placed where the model has them.
    /// </summary>
    private void RewriteInputModels(TermbaseDefinition definition, DefinitionChanges changes, Func<string, string> renamed)
    {
        foreach (var model in ReadInputModels(_connection))
        {
            var fields = model.Fields
                .Where(f => !changes.RemovedFields.Contains(f.Name) && !changes.RemovedPlaces.Contains((f.Name, f.Place)))
                .Select(f =>
                {
                    // A starting value renamed or replaced in the picklist follows; one replaced by none goes.
                    var value = changes.Values.FirstOrDefault(v => v.Field == f.Name && v.OldValue == f.Value) is { } change ? change.NewValue ?? "" : f.Value;
                    return f with { Name = renamed(f.Name), Value = value };
                });
            var body = InputModelXml.Write(definition, Placed(definition, fields));
            Execute(_connection, "UPDATE mtCatalogObjects SET Description = $b WHERE ObjectId = $i", ("$b", body), ("$i", model.Id));
        }
    }
}
