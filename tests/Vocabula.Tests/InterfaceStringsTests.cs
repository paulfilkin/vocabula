using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Vocabula.Tests;

/// <summary>
/// The interface's translations (vocabula/Resources/Strings.&lt;culture&gt;.resx) against the English: every string
/// there, none empty, the same placeholders, and file-dialog filters with the same number of parts.  Read from the
/// source files, so the tests need nothing from the application.
/// </summary>
public sealed partial class InterfaceStringsTests
{
    /// <summary>The interface languages besides English (the neutral resources).</summary>
    public static TheoryData<string> Cultures => new() { "de", "es", "fr", "it", "ja", "ko", "ru", "zh-CN", "ar", "he" };

    private static string ResourceFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "vocabula", "Resources"));

    private static Dictionary<string, string> Read(string file) =>
        XDocument.Load(file).Root!.Elements("data")
            .Where(d => d.Attribute("type") is null)
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    private static Dictionary<string, string> English => Read(Path.Combine(ResourceFolder(), "Strings.resx"));

    /// <summary>
    /// The batch sentences (#51) and filter conditions (#53) have named places for their choices ({scope}, {verb}…),
    /// laid out where the phrase puts them; every language must keep each of them once.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cultures))]
    public void Batch_sentences_keep_their_choices(string culture)
    {
        static string Slots(string s) => string.Join(" ", Regex.Matches(s, @"\{[a-z]+\}").Select(m => m.Value).Order());
        var english = English;
        var wrong = Read(Path.Combine(ResourceFolder(), $"Strings.{culture}.resx"))
            .Where(t => (t.Key.StartsWith("Batch_Sentence", StringComparison.Ordinal) || t.Key.StartsWith("Filter_Row", StringComparison.Ordinal))
                && Slots(english[t.Key]) != Slots(t.Value))
            .Select(t => $"{t.Key}: \"{Slots(english[t.Key])}\" in English, \"{Slots(t.Value)}\" here")
            .ToList();
        Assert.Empty(wrong);
    }

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex Placeholder();

    private static string Placeholders(string s) => string.Join(" ", Placeholder().Matches(s).Select(m => m.Value).Distinct().Order());

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_string_is_translated(string culture)
    {
        var file = Path.Combine(ResourceFolder(), $"Strings.{culture}.resx");
        Assert.True(File.Exists(file), $"{file} is missing.");
        var english = English;
        var translated = Read(file);

        Assert.Empty(english.Keys.Except(translated.Keys));
        Assert.Empty(translated.Keys.Except(english.Keys));
        Assert.Empty(translated.Where(t => string.IsNullOrWhiteSpace(t.Value)).Select(t => t.Key));
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Placeholders_match_the_english(string culture)
    {
        var english = English;
        var translated = Read(Path.Combine(ResourceFolder(), $"Strings.{culture}.resx"));
        var wrong = translated
            .Where(t => english.TryGetValue(t.Key, out var en) && Placeholders(en) != Placeholders(t.Value))
            .Select(t => $"{t.Key}: \"{Placeholders(english[t.Key])}\" in English, \"{Placeholders(t.Value)}\" here")
            .ToList();
        Assert.Empty(wrong);
    }

    /// <summary>
    /// The codes the terminology library and the update client report, with the prefix of the string that words each
    /// one in the interface.  Every_string_is_translated then makes sure every language has them too.
    /// </summary>
    public static TheoryData<string, string[]> Codes => new()
    {
        { "TbErr_", Enum.GetNames<Terminology.Storage.TermbaseError>() },
        { "TbWarn_", Enum.GetNames<Terminology.Storage.TermbaseWarningKind>() },
        { "Pr_", Enum.GetNames<Terminology.Definition.ProblemKind>() },
        { "Dp_", Enum.GetNames<Terminology.Definition.DefinitionProblemKind>() },
        { "Upd_Err", Enum.GetNames<Updates.UpdateProblem>() },
        { "Eff_", Enum.GetNames<Terminology.Storage.EffectKind>() },
        { "Eff_Place", Enum.GetNames<Terminology.Storage.DefinitionUsage.Place>() },
        { "SrcErr_", Enum.GetNames<Terminology.Extraction.SourceError>() },
        { "Cloud_Err", Enum.GetNames<Cloud.CloudProblem>() },
        { "Rdy_", Enum.GetNames<Terminology.Storage.ReadinessKind>() },
        { "Tc_Outcome", Enum.GetNames<Terminology.Exchange.TranslationOutcome>() },
    };

    [Theory]
    [MemberData(nameof(Codes))]
    public void Every_code_has_its_message(string prefix, string[] codes)
    {
        var english = English;
        Assert.Empty(codes.Where(c => !english.ContainsKey(prefix + c)).Select(c => prefix + c));
    }

    /// <summary>The name is written "vocabula", lowercase, in every string of every language, even at the start of a
    /// sentence (#43).</summary>
    [Fact]
    public void The_name_is_always_lowercase()
    {
        var files = Directory.GetFiles(ResourceFolder(), "Strings*.resx");
        Assert.NotEmpty(files);
        var capital = files
            .SelectMany(f => Read(f).Where(s => s.Value.Contains("Vocabula", StringComparison.Ordinal)).Select(s => $"{Path.GetFileName(f)}: {s.Key}"))
            .ToList();
        Assert.Empty(capital);
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void File_filters_keep_their_patterns(string culture)
    {
        var english = English;
        var translated = Read(Path.Combine(ResourceFolder(), $"Strings.{culture}.resx"));
        foreach (var key in english.Keys.Where(k => k.EndsWith("Filter", StringComparison.Ordinal)))
        {
            var en = english[key].Split('|');
            var tr = translated[key].Split('|');
            Assert.Equal(en.Length, tr.Length);
            // Odd parts are the patterns, which Windows reads: they stay as they are.
            for (var i = 1; i < en.Length; i += 2) Assert.Equal(en[i], tr[i]);
        }
    }
}
