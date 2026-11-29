using Vocabula.Terminology.Model;

namespace Vocabula.Tests;

public class EntryTests
{
    private const string Sample =
        "<cG><c>7</c><sy type=\"entryClass\">1</sy><trG><tr type=\"origination\">ann</tr><dt>2026-11-27T10:00:00</dt></trG>" +
        "<dG><d type=\"Definition\">A device that <xref Tlink=\"Device\">prints</xref> pages.</d></dG>" +
        "<lG><l type=\"English\" lang=\"EN-GB\"></l><tG><t>printer</t><dG><d type=\"Status\">Approved</d></dG></tG>" +
        "<tG><t>print\tdevice</t></tG></lG>" +
        "<lG><l type=\"German\" lang=\"DE-DE\"/><tG><t>Drucker</t></tG></lG></cG>";

    [Fact]
    public void Expand_gives_full_MultiTerm_names()
    {
        var e = EntryXml.Expand(Sample);
        Assert.Equal("conceptGrp", e.Name.LocalName);
        Assert.Equal(["concept", "system", "transacGrp", "descripGrp", "languageGrp", "languageGrp"], e.Elements().Select(x => x.Name.LocalName));
        Assert.NotNull(e.Descendants("xref").SingleOrDefault());
    }

    [Fact]
    public void Expand_then_compress_gives_back_the_stored_text()
    {
        // XElement writes an empty element as "<l ... />", with a space; everything else is unchanged.
        Assert.Equal(Sample.Replace("\"DE-DE\"/>", "\"DE-DE\" />"), EntryXml.RoundTrip(Sample));
    }

    [Fact]
    public void Views_read_the_entry()
    {
        var entry = Entry.FromStored(Sample);
        Assert.Equal(7, entry.Id);
        Assert.Equal("1", entry.EntryClass);
        Assert.Equal(["English", "German"], entry.Languages.Select(l => l.IndexName));
        Assert.Equal("EN-GB", entry.Language("english")!.Locale);
        Assert.Equal(["printer", "print\tdevice"], entry.Language("English")!.Terms.Select(t => t.Text));
        Assert.Equal("A device that prints pages.", entry.Fields.Single().Value);
        Assert.Equal("ann", entry.Transactions.Single().User);
        Assert.Equal(new DateTime(2026, 11, 27, 10, 0, 0), entry.Transactions.Single().Date);
    }

    [Fact]
    public void Term_rows_replace_tabs_and_line_breaks()
    {
        var rows = EntryRows.Terms(Entry.FromStored(Sample)).ToList();
        Assert.Equal(3, rows.Count);
        Assert.Contains(new TermRow("English", "EN-GB", "print device"), rows);
    }

    [Fact]
    public void Field_rows_follow_the_index_rules()
    {
        var rows = EntryRows.FieldValues(Entry.FromStored(Sample));
        Assert.Contains(new FieldValueRow("_Entry_Level_", 0, "system[@type='entryClass']", "1", "1"), rows);
        Assert.Contains(new FieldValueRow("_Entry_Level_", 0, "trG[tr/@type='origination']/tr", "ann", "ann"), rows);
        Assert.Contains(rows, r => r.Path == "dG[d/@type='Definition']/d" && r.Value == "_#_hasXref_#_|Device");
        Assert.Contains(new FieldValueRow("English", 1, "tG/t[1]", "printer", "printer"), rows);
        Assert.Contains(new FieldValueRow("English", 2, "dG[d/@type='Status']/d", "Approved", "Approved"), rows);
        Assert.Equal(2, rows.Count(r => r.Index == "English" && r.Path == "tG/t"));
    }

    [Fact]
    public void New_entries_are_built_in_order()
    {
        var entry = Entry.New();
        entry.AddField("Subject", "Printing");
        var en = entry.AddLanguage("English", "EN-GB");
        en.AddTerm("printer").AddField("Status", "Approved");
        en.AddField("Note", "Office");
        entry.AddTransaction("origination", "ann", new DateTime(2026, 1, 2, 3, 4, 5));
        entry.Id = 12;

        Assert.Equal(
            "<cG><c>12</c><trG><tr type=\"origination\">ann</tr><dt>2026-01-02T03:04:05</dt></trG>" +
            "<dG><d type=\"Subject\">Printing</d></dG>" +
            "<lG><l type=\"English\" lang=\"EN-GB\" /><dG><d type=\"Note\">Office</d></dG><tG><t>printer</t><dG><d type=\"Status\">Approved</d></dG></tG></lG></cG>",
            entry.ToStored());
    }
}
