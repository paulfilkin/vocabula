using Microsoft.Data.Sqlite;

namespace Vocabula.Tests;

/// <summary>
/// Real termbases for tests, kept outside the repository in the folder named by VOCABULA_TESTDATA.  Tests that need
/// them are skipped when the variable isn't set.  Files are opened read-only and never changed.
/// </summary>
public static class TestData
{
    public static string? Folder =>
        Environment.GetEnvironmentVariable("VOCABULA_TESTDATA") is { Length: > 0 } f && Directory.Exists(f) ? f : null;

    /// <summary>Every .ttb under the test data folder; skips the test when there is none.</summary>
    public static IReadOnlyList<string> TtbFiles()
    {
        Assert.SkipWhen(Folder is null, "VOCABULA_TESTDATA is not set.");
        var files = Directory.GetFiles(Folder!, "*.ttb", SearchOption.AllDirectories);
        Assert.SkipWhen(files.Length == 0, "No .ttb files in the test data folder.");
        return files;
    }

    /// <summary>Every .ttb under 20 MB, for tests that read every entry.</summary>
    public static IReadOnlyList<string> SmallTtbFiles() => TtbFiles().Where(f => new FileInfo(f).Length < 20_000_000).ToList();

    public static SqliteConnection OpenReadOnly(string path)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        c.Open();
        return c;
    }

    public static IEnumerable<(int Id, string Text)> Concepts(SqliteConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT ConceptId, Text FROM mtConcepts ORDER BY ConceptId";
        using var r = cmd.ExecuteReader();
        while (r.Read()) yield return (r.GetInt32(0), r.GetString(1));
    }
}
