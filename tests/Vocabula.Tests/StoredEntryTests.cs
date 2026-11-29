using Vocabula.Terminology.Model;

namespace Vocabula.Tests;

/// <summary>Checks the entry rules against every entry of the real termbases in the test data folder.</summary>
public class StoredEntryTests
{
    [Fact]
    public void Every_stored_entry_round_trips()
    {
        foreach (var file in TestData.SmallTtbFiles())
        {
            using var c = TestData.OpenReadOnly(file);
            foreach (var (id, text) in TestData.Concepts(c))
            {
                // The same XML, not the same bytes: entities such as &apos; may be written as the character, and some
                // MultiTerm versions wrote "sY" for system, which comes back as "sy".
                var expected = EntryXml.Parse(text.Replace("<sY", "<sy").Replace("</sY>", "</sy>"));
                var actual = EntryXml.Parse(EntryXml.RoundTrip(text));
                Assert.True(System.Xml.Linq.XNode.DeepEquals(expected, actual), $"{Path.GetFileName(file)} entry {id} changed in a round trip.");
            }
        }
    }

    [Fact]
    public void Term_rows_match_the_stored_terms()
    {
        foreach (var file in TestData.SmallTtbFiles())
        {
            using var c = TestData.OpenReadOnly(file);
            var indexes = new Dictionary<long, string>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT Id, Name FROM mtIndexes";
                using var r = cmd.ExecuteReader();
                while (r.Read()) indexes[r.GetInt64(0)] = r.GetString(1);
            }
            var stored = new Dictionary<int, List<string>>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT ConceptId, IndexId, TermText FROM mtTerms";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var list = stored.TryGetValue(r.GetInt32(0), out var l) ? l : stored[r.GetInt32(0)] = [];
                    list.Add(indexes[r.GetInt64(1)].ToUpperInvariant() + "|" + r.GetString(2));
                }
            }
            foreach (var (id, text) in TestData.Concepts(c))
            {
                var derived = EntryRows.Terms(Entry.FromStored(text)).Select(t => t.IndexName.ToUpperInvariant() + "|" + t.Text).Order().ToList();
                var actual = (stored.TryGetValue(id, out var s) ? s : []).Order().ToList();
                Assert.True(derived.SequenceEqual(actual),
                    $"{Path.GetFileName(file)} entry {id}: derived [{string.Join(", ", derived)}] stored [{string.Join(", ", actual)}]");
            }
        }
    }

    [Fact]
    public void Field_rows_match_the_stored_field_index()
    {
        foreach (var file in TestData.SmallTtbFiles())
        {
            using var c = TestData.OpenReadOnly(file);
            var stored = new Dictionary<int, List<string>>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT EntryId, \"Index\", Level, Path, Value, CompleteValue FROM mtFieldsValues";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var list = stored.TryGetValue(r.GetInt32(0), out var l) ? l : stored[r.GetInt32(0)] = [];
                    list.Add(Key(r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetString(4)));
                    // The complete value is either missing (bulk-loaded rows) or the full text.
                    if (!r.IsDBNull(5)) Assert.StartsWith(r.GetString(4), r.GetString(5));
                }
            }
            foreach (var (id, text) in TestData.Concepts(c))
            {
                var derived = EntryRows.FieldValues(Entry.FromStored(text)).Select(f => Key(f.Index, f.Level, f.Path, f.Value)).Order().ToList();
                var actual = (stored.TryGetValue(id, out var s) ? s : []).Order().ToList();
                var missing = actual.Except(derived).ToList();
                var extra = derived.Except(actual).ToList();
                Assert.True(missing.Count == 0 && extra.Count == 0,
                    $"{Path.GetFileName(file)} entry {id}: stored but not derived [{string.Join("; ", missing)}], derived but not stored [{string.Join("; ", extra)}]");
            }
        }
    }

    private static string Key(string index, int level, string path, string value) => $"{index}|{level}|{path}|{value}";
}
