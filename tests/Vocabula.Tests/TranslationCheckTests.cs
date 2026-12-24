using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Vocabula.Ai.Mcp;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;

namespace Vocabula.Tests;

/// <summary>
/// The translation check (#63): the test text from a termbase, reading a translation back line by line or as a whole,
/// exact and inflected matches, admitted and forbidden terms; and calling another server's translation tool: its
/// parameters guessed, the language codes, the arguments and the translation read from its answer.
/// </summary>
public sealed class TranslationCheckTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaTests", Guid.NewGuid().ToString("N"));

    public TranslationCheckTests() => Directory.CreateDirectory(_folder);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>English and German; Status (picklist) and Context (text) on terms.</summary>
    private TtbTermbase Termbase()
    {
        var def = new TermbaseDefinition { Name = "Check" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist, Picklist = { "Approved", "Admitted", "Forbidden" } });
        def.Fields.Add(new FieldDefinition { Name = "Context" });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Status", Level = StructureLevel.Field, Multiple = false });
        def.TermLevel!.Children.Add(new StructureNode { Name = "Context", Level = StructureLevel.Field });
        return TtbTermbase.Create(Path.Combine(_folder, "Check.ttb"), def);
    }

    private static Entry Make(string english, string? context, params (string Term, string Status)[] german)
    {
        var e = Entry.New();
        var en = e.AddLanguage("English", "EN-GB").AddTerm(english);
        if (context is not null) en.AddField("Context", context);
        var de = e.AddLanguage("German", "DE-DE");
        foreach (var (term, status) in german) de.AddTerm(term).AddField("Status", status);
        return e;
    }

    [Fact]
    public void The_test_text_uses_context_sentences_and_the_terms_statuses()
    {
        using var tb = Termbase();
        var printer = tb.AddEntry(Make("printer", "Switch the printer\non before printing.", ("Drucker", "Approved"), ("Printer", "Forbidden")), "test");
        var tray = tb.AddEntry(Make("paper tray", "Something else entirely.", ("Papierfach", "Approved"), ("Papierschacht", "Admitted")), "test");
        tb.AddEntry(Make("toner", null, ("Toner", "Forbidden")), "test");
        var items = TranslationCheck.Build(tb, "English", "German", count: null, cancel: Cancel);
        Assert.Equal([printer, tray], items.Select(i => i.Entry));
        Assert.Equal(("Switch the printer on before printing.", true), (items[0].Sentence, items[0].FromContext));
        Assert.Equal(["Drucker"], items[0].Preferred);
        Assert.Equal(["Printer"], items[0].Forbidden);
        Assert.Equal(("paper tray", false), (items[1].Sentence, items[1].FromContext));
        Assert.Equal(["Papierschacht"], items[1].Admitted);
        Assert.Equal("1. Switch the printer on before printing.\n2. paper tray", TranslationCheck.Text(items));
        Assert.Single(TranslationCheck.Build(tb, "English", "German", count: 1, cancel: Cancel));
        Assert.Equal([tray], TranslationCheck.Build(tb, "English", "German", count: null, among: new HashSet<int> { tray }, cancel: Cancel).Select(i => i.Entry));
        Assert.Equal(2, TranslationCheck.Build(tb, "English", "German", count: null, seed: 7, cancel: Cancel).Count);
    }

    private static TranslationTestItem Item(string sentence, string[] preferred, string[]? admitted = null, string[]? forbidden = null) =>
        new(1, sentence, sentence, false, preferred, admitted ?? [], forbidden ?? []);

    [Fact]
    public void A_translation_is_read_back_line_by_line_with_inflected_admitted_and_forbidden_terms()
    {
        TranslationTestItem[] items =
        [
            Item("printer", ["Drucker"], forbidden: ["Printer"]),
            Item("the printers", ["Drucker"]),
            Item("paper tray", ["Papierfach"], ["Papierschacht"]),
            Item("toner", ["Toner"], forbidden: ["Tonerpulver"]),
            Item("cartridge", ["Patrone"]),
        ];
        var translation = "1. Schalten Sie den Drucker ein.\n2) Die Druckern\n3. Das Papierschacht\n4. Das Tonerpulver\n5. Die Kartusche";
        var results = TranslationCheck.Evaluate(items, translation, "DE-DE");
        Assert.All(results, r => Assert.True(r.LineFound));
        Assert.Equal([TranslationOutcome.Used, TranslationOutcome.UsedInflected, TranslationOutcome.AdmittedUsed, TranslationOutcome.NotUsed, TranslationOutcome.NotUsed],
            results.Select(r => r.Outcome));
        Assert.Equal("Schalten Sie den Drucker ein.", results[0].Line);
        Assert.Empty(results[0].ForbiddenFound);
        Assert.Equal(["Tonerpulver"], results[3].ForbiddenFound);
        Assert.Equal("Papierschacht", results[2].Found);

        // Without the numbers, each term is looked for in the whole translation.
        var whole = TranslationCheck.Evaluate(items, "Schalten Sie den Drucker ein. Das Papierfach.", "DE-DE");
        Assert.All(whole, r => Assert.False(r.LineFound));
        Assert.Equal(TranslationOutcome.Used, whole[2].Outcome);
    }

    [Fact]
    public void Terms_are_found_as_whole_words_or_anywhere_in_languages_without_spaces()
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        Assert.Null(TranslationCheck.Contains("Die Druckerei", "Drucker", de, null));
        Assert.Equal("DRUCKER", TranslationCheck.Contains("Der DRUCKER läuft.", "Drucker", de, null));
        Assert.Equal("Druckern", TranslationCheck.Contains("Mit den Druckern", "Drucker", de, Stemmers.For(de)));
        Assert.Equal("プリンター", TranslationCheck.Contains("このプリンターを使う", "プリンター", CultureInfo.GetCultureInfo("ja-JP"), null));
        Assert.Null(TranslationCheck.Lines("1. a\n1. b", 2));
    }

    [Theory]
    // Only the last part of a hyphenated German compound inflects.
    [InlineData("de-DE", "Geräte-Handbuch", "Das Gerät-Handbuch liegt bei.", null)]
    [InlineData("de-DE", "Geräte-Handbuch", "Das Geräten-Handbuch liegt bei.", null)]
    [InlineData("de-DE", "Geräte-Handbuch", "Das Gerät Handbuch liegt bei.", null)]
    [InlineData("de-DE", "Geräte-Handbuch", "Die Seiten des Geräte-Handbuchs", "Geräte-Handbuchs")]
    [InlineData("de-DE", "Geräte-Handbuch", "Die Geräte-Handbücher liegen bei.", "Geräte-Handbücher")]
    [InlineData("de-DE", "Geräte-Handbuch", "Das Geräte Handbuch liegt bei.", "Geräte Handbuch")]
    [InlineData("de-DE", "Geräte-Handbuch", "Statt des Gerät-Handbuchs die Seiten des Geräte-Handbuchs", "Geräte-Handbuchs")]
    [InlineData("de-DE", "Auftrags-Nummer", "Die Auftrag-Nummer fehlt.", null)]
    // Words separated by spaces each inflect, but not once a hyphen joins them in the text.
    [InlineData("de-DE", "rotes Kabel", "Die Länge des roten Kabels", "roten Kabels")]
    [InlineData("de-DE", "rotes Kabel", "Das Rot-Kabel fehlt.", null)]
    // In other languages the first part can inflect.
    [InlineData("fr-FR", "timbre-poste", "Deux timbres-poste rares", "timbres-poste")]
    [InlineData("en-GB", "passer-by", "Two passers-by stopped.", "passers-by")]
    public void The_parts_of_a_hyphenated_compound_are_compared_as_the_language_inflects_them(string locale, string term, string text, string? found)
    {
        var culture = CultureInfo.GetCultureInfo(locale);
        Assert.Equal(found, TranslationCheck.Contains(text, term, culture, Stemmers.For(culture)));
    }

    [Fact]
    public void A_different_hyphenated_compound_is_not_a_form_of_the_preferred_term()
    {
        TranslationTestItem[] items =
        [
            Item("device manual", ["Geräte-Handbuch"], forbidden: ["Gerät-Handbuch"]),
            Item("the device manual", ["Geräte-Handbuch"], forbidden: ["Gerät-Handbuch"]),
            Item("a device manual", ["Geräte-Handbuch"]),
        ];
        var results = TranslationCheck.Evaluate(items, "1. Geräte-Handbuch\n2. das Gerät-Handbuch\n3. ein Gerät-Handbuch", "DE-DE");
        Assert.Equal([TranslationOutcome.Used, TranslationOutcome.NotUsed, TranslationOutcome.NotUsed], results.Select(r => r.Outcome));
        Assert.Empty(results[0].ForbiddenFound);
        Assert.Equal(["Gerät-Handbuch"], results[1].ForbiddenFound);
        Assert.Empty(results[2].ForbiddenFound);
    }

    private static McpToolInfo Tool(string name, string schema, string description = "") =>
        new() { Name = name, Description = description, InputSchema = JsonNode.Parse(schema)!.AsObject() };

    [Fact]
    public void A_translation_tools_parameters_are_guessed_and_its_answer_read()
    {
        var tool = Tool("translate_text", """{"type":"object","properties":{"text":{"type":"string"},"source_lang":{"type":"string"},"target_lang":{"type":"string","enum":["en","de","fr"]},"formality":{"type":"string"}}}""");
        var other = Tool("translate_file", """{"type":"object","properties":{"path":{"type":"string"}}}""", "Translates a file");
        Assert.True(McpTranslation.Rank(tool) > McpTranslation.Rank(other));
        var guess = McpTranslation.Guess(tool);
        Assert.Equal(new TranslationArguments("text", "source_lang", "target_lang", LanguageCodeForm.LanguageOnly), guess);
        var args = McpTranslation.Arguments(tool, guess, "1. printer", CultureInfo.GetCultureInfo("en-GB"), CultureInfo.GetCultureInfo("de-DE"));
        Assert.Equal("""{"text":"1. printer","source_lang":"en","target_lang":"de"}""", args.ToJsonString());

        var listed = Tool("translate", """{"type":"object","properties":{"segments":{"type":"array","items":{"type":"string"}},"to":{"type":"string"}},"required":["segments","to"]}""");
        var g2 = McpTranslation.Guess(listed);
        Assert.Equal(("segments", null, "to", LanguageCodeForm.Full), (g2.Text, g2.Source, g2.Target, g2.Form));
        Assert.Equal("""{"segments":["x"],"to":"fr-FR"}""", McpTranslation.Arguments(listed, g2, "x", CultureInfo.GetCultureInfo("en-GB"), CultureInfo.GetCultureInfo("fr-FR")).ToJsonString());
        Assert.False(McpTranslation.TakesText(Tool("count", """{"type":"object","properties":{"n":{"type":"integer"}}}""")));

        Assert.Equal("Hallo", McpTranslation.ReadTranslation("Hallo"));
        Assert.Equal("Hallo", McpTranslation.ReadTranslation("""{"source":{"text":"Hello"},"translation":"Hallo"}"""));
        Assert.Equal("a\nb", McpTranslation.ReadTranslation("""{"result":{"translations":["a","b"]}}"""));
        Assert.Equal("[not json", McpTranslation.ReadTranslation("[not json"));
    }

    [Fact]
    public async Task The_text_is_sent_to_a_servers_tool_and_its_answer_checked()
    {
        using var server = new McpClientTests.StandIn();
        var config = new McpServerConfig { Id = "standin", Name = "Stand-in", Transport = McpTransportKind.Http, Url = server.Url, TimeoutSeconds = 10 };
        await using var hub = new McpHub();
        await hub.ApplyAsync([config], Cancel);
        var tool = hub.State("standin")!.Tools.Single(t => t.Name == "echo");
        Assert.True(McpTranslation.TakesText(tool));
        TranslationTestItem[] items = [Item("Toner", ["Toner"]), Item("printer", ["Drucker"], forbidden: ["printer"])];
        // The stand-in says the text back after "echo: ", so line 1's number is lost and the whole answer is read.
        var (results, translation) = await McpTranslation.CheckAsync(hub, "standin", tool, McpTranslation.Guess(tool), items, "EN-GB", "DE-DE", Cancel);
        Assert.StartsWith("echo: 1. Toner", translation);
        Assert.Equal([TranslationOutcome.Used, TranslationOutcome.NotUsed], results.Select(r => r.Outcome));
        Assert.Equal(["printer"], results[1].ForbiddenFound);
        Assert.Contains("tools/call", server.Methods);
    }
}
