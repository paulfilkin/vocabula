using System.Xml;
using System.Xml.Linq;
using System.Xml.Xsl;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

public sealed class LayoutTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public LayoutTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static TermbaseDefinition Definition()
    {
        var def = new TermbaseDefinition { Name = "Layout" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("French", "FR-FR"));
        return def;
    }

    private static List<string> Rows(string path, string sql)
    {
        using var c = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var rows = new List<string>();
        while (r.Read()) rows.Add(r.GetValue(0).ToString()!);
        return rows;
    }

    /// <summary>Applies a layout the way a termbase viewer does: languages substituted, then XSLT on the full entry XML.</summary>
    private static string Apply(string body, string source, string sourceLocale, string target, string targetLocale, XElement conceptGrp)
    {
        string Cond(string t, string l) => $"language/@type='{t}' and language/@lang='{l}'";
        body = body.Replace(Cond("Source", "Source"), Cond(source, sourceLocale))
                   .Replace(Cond("Target", "Target"), Cond(target, targetLocale))
                   .Replace(Cond("Any index", "Any index"), $"not(({Cond(source, sourceLocale)}) or ({Cond(target, targetLocale)}))");
        var xslt = XElement.Parse(body).Element("StyleSheet")!.Element("XSLT")!.Elements().First();
        var transform = new XslCompiledTransform();
        using (var reader = xslt.CreateReader()) transform.Load(reader);
        var writer = new StringWriter();
        using (var input = conceptGrp.CreateReader()) transform.Transform(input, null, writer);
        return writer.ToString();
    }

    [Fact]
    public void A_new_termbase_has_Vocabulas_layout()
    {
        var path = Path.Combine(_folder, "New.ttb");
        TtbTermbase.Create(path, Definition()).Dispose();
        Assert.Equal([VocabulaLayout.Name], Rows(path, "SELECT Name FROM mtCatalog WHERE ObjectType = 2"));
        Assert.Single(Rows(path, "SELECT 1 FROM mtCatalogObjects o JOIN mtCatalog c ON c.ObjectId = o.ObjectId WHERE c.ObjectType = 2"));
    }

    [Fact]
    public void The_layout_shows_source_then_target_then_the_rest()
    {
        var e = Entry.New();
        e.Id = 7;
        e.AddField("Subject", "Printing");
        e.AddLanguage("French", "FR-FR").AddTerm("imprimante");
        var en = e.AddLanguage("English", "EN-GB");
        en.AddTerm("printer").AddField("Status", "Approved");
        e.AddLanguage("German", "DE-DE").AddTerm("Drucker");
        e.Language("English")!.Terms.First().Fields.First().AddSubField("Note", "see manual");

        var html = Apply(VocabulaLayout.Body, "German", "DE-DE", "English", "EN-GB", e.Xml);
        Assert.Contains("#7", html);
        var de = html.IndexOf("Drucker", StringComparison.Ordinal);
        var enAt = html.IndexOf("printer", StringComparison.Ordinal);
        var fr = html.IndexOf("imprimante", StringComparison.Ordinal);
        Assert.True(de >= 0 && de < enAt && enAt < fr, html);
        Assert.Contains("vSource", html);
        Assert.Contains("vTarget", html);
        Assert.Contains("Approved", html);
        Assert.Contains("see manual", html);
        Assert.Contains("Printing", html);
    }

    [Fact]
    public void A_termbase_without_layouts_gets_one_when_opened_for_writing()
    {
        var path = Path.Combine(_folder, "NoLayout.ttb");
        TtbTermbase.Create(path, Definition()).Dispose();
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM mtCatalogObjects WHERE ObjectId IN (SELECT ObjectId FROM mtCatalog WHERE ObjectType = 2); DELETE FROM mtCatalog WHERE ObjectType = 2";
            cmd.ExecuteNonQuery();
        }
        using (var ro = TtbTermbase.Open(path, readOnly: true)) Assert.False(ro.AddedLayout);
        Assert.Empty(Rows(path, "SELECT 1 FROM mtCatalog WHERE ObjectType = 2"));
        using (var rw = TtbTermbase.Open(path)) Assert.True(rw.AddedLayout);
        Assert.Single(Rows(path, "SELECT 1 FROM mtCatalog WHERE ObjectType = 2"));
        using (var again = TtbTermbase.Open(path)) Assert.False(again.AddedLayout);
    }
}
