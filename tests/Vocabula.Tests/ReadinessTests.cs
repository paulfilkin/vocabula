using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// The readiness check (#62): each kind of finding on a termbase made for it, a termbase without status or definition
/// fields, and checking only a filter's entries.
/// </summary>
public sealed class ReadinessTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public ReadinessTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>English (EN-GB), German (DE, no region); Definition and Subject (entry), Status (picklist, term).</summary>
    private static TermbaseDefinition Definition(bool fields = true)
    {
        var def = new TermbaseDefinition { Name = "Readiness" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE"));
        if (!fields) return def;
        def.Fields.Add(new FieldDefinition { Name = "Definition" });
        def.Fields.Add(new FieldDefinition { Name = "Subject" });
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Forbidden", "Draft" } });
        def.Structure.Children.Insert(0, new StructureNode { Name = "Definition", Level = StructureLevel.Field, Multiple = false });
        def.Structure.Children.Insert(1, new StructureNode { Name = "Subject", Level = StructureLevel.Field, Multiple = false });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });
        return def;
    }

    private static Entry Make(string? definition, string? subject, params (string Language, string Locale, string Term, string? Status)[] terms)
    {
        var e = Entry.New();
        if (definition is not null) e.AddField("Definition", definition);
        if (subject is not null) e.AddField("Subject", subject);
        foreach (var (language, locale, term, status) in terms)
        {
            var lg = e.Language(language) ?? e.AddLanguage(language, locale);
            var tg = lg.AddTerm(term);
            if (status is not null) tg.AddField("Status", status);
        }
        return e;
    }

    [Fact]
    public void Each_kind_of_finding_is_found_where_it_is()
    {
        using var tb = TtbTermbase.Create(Path.Combine(_folder, "R.ttb"), Definition());
        // 1: ready.
        var ready = tb.AddEntry(Make("A machine that prints", "Office", ("English", "EN-GB", "printer", "Approved"), ("German", "DE", "Drucker", "Approved")), "test");
        // 2: no status; a status outside the picklist.
        var noStatus = tb.AddEntry(Make(null, null, ("English", "EN-GB", "toner", null), ("German", "DE", "Toner", "Preferred")), "test");
        // 3: approved without a definition.
        var noDefinition = tb.AddEntry(Make(null, null, ("English", "EN-GB", "scanner", "Approved")), "test");
        // 4 and 5: "cartridge" twice with nothing apart; 6 has a definition of its own.
        var cartridgeA = tb.AddEntry(Make(null, null, ("English", "EN-GB", "cartridge", "Forbidden")), "test");
        var cartridgeB = tb.AddEntry(Make(null, null, ("English", "EN-GB", "Cartridge", "Forbidden")), "test");
        tb.AddEntry(Make("Of a gun", null, ("English", "EN-GB", "cartridge", "Forbidden")), "test");
        // 7: two variants both approved.
        var variants = tb.AddEntry(Make("A sheet feeder", null, ("English", "EN-GB", "feeder", "Approved"), ("English", "EN-GB", "sheet feeder", "Approved")), "test");
        // 8: an inflected form of "printer".
        var plural = tb.AddEntry(Make("More than one", null, ("English", "EN-GB", "printers", "Forbidden")), "test");

        var report = tb.CheckReadiness(cancel: Cancel);
        Assert.Equal(("Status", "Definition", "Subject"), (report.StatusField, report.DefinitionField, report.SubjectField));
        Assert.Equal(8, report.Entries);
        var found = report.Findings;
        Assert.DoesNotContain(found, f => f.Entries.Contains(ready) && f.Kind != ReadinessKind.InflectedForm);

        Assert.Contains(found, f => f is { Kind: ReadinessKind.LanguageNoRegion, Language: "German" } && f.Values[0] == "DE");
        Assert.DoesNotContain(found, f => f is { Kind: ReadinessKind.LanguageNoRegion, Language: "English" });
        Assert.Contains(found, f => f is { Kind: ReadinessKind.NoStatus, Term: "toner" } && f.Entries.SequenceEqual([noStatus]));
        Assert.Contains(found, f => f is { Kind: ReadinessKind.StatusNotInPicklist, Term: "Toner" } && f.Values[0] == "Preferred");
        Assert.Contains(found, f => f is { Kind: ReadinessKind.ApprovedNoDefinition, Term: "scanner" } && f.Entries.SequenceEqual([noDefinition]));
        var same = Assert.Single(found, f => f.Kind == ReadinessKind.SameTermNothingApart);
        Assert.Equal([cartridgeA, cartridgeB], same.Entries);
        var variant = Assert.Single(found, f => f.Kind == ReadinessKind.VariantsNotMarked);
        Assert.Equal((variants, "feeder, sheet feeder"), (variant.Entries.Single(), variant.Values[0]));
        var inflected = Assert.Single(found, f => f.Kind == ReadinessKind.InflectedForm);
        Assert.Equal(("printers", "printer"), (inflected.Term, inflected.Values[0]));
        Assert.Equal([plural, ready], inflected.Entries);
        Assert.DoesNotContain(found, f => f.Kind is ReadinessKind.NoStatusField or ReadinessKind.NoDefinitionField or ReadinessKind.StatusNotRecognised);
        // In the order of their kinds.
        Assert.Equal(found.OrderBy(f => f.Kind).Select(f => f.Kind), found.Select(f => f.Kind));
    }

    [Fact]
    public void The_batches_the_status_findings_start_fix_them_and_nothing_else()
    {
        using var tb = TtbTermbase.Create(Path.Combine(_folder, "B.ttb"), Definition());
        var mixed = tb.AddEntry(Make("Toner", null, ("English", "EN-GB", "toner", null), ("German", "DE", "Toner", "Forbidden")), "test");
        var other = tb.AddEntry(Make("Paper", null, ("English", "EN-GB", "paper", "Preferred"), ("German", "DE", "Papier", "Approved")), "test");
        var report = tb.CheckReadiness(cancel: Cancel);
        var missing = report.Findings.Where(f => f.Kind == ReadinessKind.NoStatus).SelectMany(f => f.Entries).Distinct().ToList();
        var wrong = report.Findings.Single(f => f.Kind == ReadinessKind.StatusNotInPicklist);

        // No status: added where it is missing (#78), the status already there kept.
        tb.RunBatch(BatchScope.Of(missing), new BatchChange(BatchVerb.Add, "Status", BatchMatch.Any, "Approved"), "test", cancel: Cancel);
        var entry = tb.GetEntry(mixed)!;
        Assert.Equal(["Approved"], entry.Language("English")!.Terms.Single().Fields.Select(f => f.Value));
        Assert.Equal(["Forbidden"], entry.Language("German")!.Terms.Single().Fields.Select(f => f.Value));

        // A value not in the list: changed where it is exactly that value, the others kept.
        tb.RunBatch(BatchScope.Of(wrong.Entries), new BatchChange(BatchVerb.Change, "Status", new BatchMatch(MatchMode.Exactly, wrong.Values[0], MatchCase: true), "Approved"), "test", cancel: Cancel);
        entry = tb.GetEntry(other)!;
        Assert.Equal(["Approved"], entry.Language("English")!.Terms.Single().Fields.Select(f => f.Value));
        Assert.Equal(["Approved"], entry.Language("German")!.Terms.Single().Fields.Select(f => f.Value));
        Assert.DoesNotContain(tb.CheckReadiness(cancel: Cancel).Findings, f => f.Kind is ReadinessKind.NoStatus or ReadinessKind.StatusNotInPicklist);
    }

    [Fact]
    public void A_termbase_without_status_or_definition_fields_says_so_once()
    {
        using var tb = TtbTermbase.Create(Path.Combine(_folder, "Bare.ttb"), Definition(fields: false));
        tb.AddEntry(Make(null, null, ("English", "EN-GB", "printer", null), ("English", "EN-GB", "printing device", null)), "test");
        tb.AddEntry(Make(null, null, ("English", "EN-GB", "toner", null)), "test");
        var report = tb.CheckReadiness(cancel: Cancel);
        Assert.Null(report.StatusField);
        Assert.Equal([ReadinessKind.NoStatusField, ReadinessKind.NoDefinitionField, ReadinessKind.LanguageNoRegion],
            report.Findings.Select(f => f.Kind).Order().ToList());
    }

    [Fact]
    public void A_status_in_a_text_field_is_recognised_by_its_meaning()
    {
        var def = Definition();
        def.Field("Status")!.Type = FieldType.Text;
        def.Field("Status")!.Picklist.Clear();
        using var tb = TtbTermbase.Create(Path.Combine(_folder, "Text.ttb"), def);
        tb.AddEntry(Make("Prints", null, ("English", "EN-GB", "printer", "preferred"), ("English", "EN-GB", "print device", "not allowed")), "test");
        var odd = tb.AddEntry(Make("Scans", null, ("English", "EN-GB", "scanner", "maybe")), "test");
        var report = tb.CheckReadiness(cancel: Cancel);
        var finding = Assert.Single(report.Findings, f => f.Kind == ReadinessKind.StatusNotRecognised);
        Assert.Equal(("scanner", "maybe", odd), (finding.Term, finding.Values[0], finding.Entries.Single()));
        Assert.DoesNotContain(report.Findings, f => f.Kind == ReadinessKind.VariantsNotMarked);
    }

    [Fact]
    public void Only_the_entries_given_are_checked()
    {
        using var tb = TtbTermbase.Create(Path.Combine(_folder, "Among.ttb"), Definition());
        var a = tb.AddEntry(Make(null, null, ("English", "EN-GB", "toner", null)), "test");
        tb.AddEntry(Make(null, null, ("English", "EN-GB", "drum", null)), "test");
        tb.AddEntry(Make(null, null, ("English", "EN-GB", "Toner", null)), "test");
        var report = tb.CheckReadiness(new HashSet<int> { a }, cancel: Cancel);
        Assert.Equal(1, report.Entries);
        Assert.Equal(["toner"], report.Findings.Where(f => f.Kind == ReadinessKind.NoStatus).Select(f => f.Term));
        Assert.DoesNotContain(report.Findings, f => f.Kind == ReadinessKind.SameTermNothingApart);
    }

    [Fact]
    public void A_check_of_the_entries_again_tells_which_findings_were_fixed()
    {
        using var tb = TtbTermbase.Create(Path.Combine(_folder, "Again.ttb"), Definition());
        var scanner = tb.AddEntry(Make(null, null, ("English", "EN-GB", "scanner", "Approved")), "test");
        var toner = tb.AddEntry(Make(null, null, ("English", "EN-GB", "toner", null), ("English", "EN-GB", "toner powder", null)), "test");
        var report = tb.CheckReadiness(cancel: Cancel);
        var noDefinition = report.Findings.Single(f => f.Kind == ReadinessKind.ApprovedNoDefinition);
        var variants = report.Findings.Single(f => f.Kind == ReadinessKind.VariantsNotMarked);
        var region = report.Findings.Single(f => f.Kind == ReadinessKind.LanguageNoRegion);

        // The scanner gets a definition; the toner's first term changes, its variants still unmarked.
        var e = tb.GetEntry(scanner)!;
        e.AddField("Definition", "Reads a page");
        tb.UpdateEntry(e, "test");
        e = tb.GetEntry(toner)!;
        e.Language("English")!.Terms.First().Text = "dry toner";
        tb.UpdateEntry(e, "test");

        var later = tb.CheckReadiness(report.Findings.SelectMany(f => f.Entries).ToHashSet(), cancel: Cancel).Findings;
        Assert.False(noDefinition.StillIn(later));
        Assert.True(variants.StillIn(later));
        Assert.True(region.StillIn(later));
        Assert.False(report.Findings.Single(f => f is { Kind: ReadinessKind.NoStatus, Term: "toner" }).StillIn(later));
        Assert.True(report.Findings.Single(f => f is { Kind: ReadinessKind.NoStatus, Term: "toner powder" }).StillIn(later));
    }
}
