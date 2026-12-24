using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Vocabula.Tests;

/// <summary>
/// The installer's languages and vocabula's own texts in them (vocabula/Installer/Languages.iss, #23) against the
/// interface's.  Read from the source files, so the tests don't need Inno Setup.
/// </summary>
public sealed partial class InstallerLanguageTests
{
    private static readonly string[] Texts = ["TermbaseFiles", "OpenTtb", "OpenSdltb", "TermbaseType"];

    /// <summary>English and the interface's other languages.</summary>
    public static TheoryData<string> Cultures => new(InterfaceStringsTests.Cultures.Select(c => c.Data).Prepend("en"));

    private static string AppFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "vocabula"));

    private static string[] Lines => File.ReadAllLines(Path.Combine(AppFolder(), "Installer", "Languages.iss"));

    [GeneratedRegex("^Name: \"(?<name>[^\"]+)\"; MessagesFile: \"(?<file>[^\"]+)\"$")]
    private static partial Regex LanguageLine();

    [GeneratedRegex(@"^(?<language>\w+)\.(?<text>\w+)=(?<value>.*)$")]
    private static partial Regex TextLine();

    /// <summary>Inno Setup's names for languages have no hyphens.</summary>
    private static string InstallerName(string culture) => culture.Replace('-', '_');

    private static Dictionary<string, string> TextsOf(string culture) =>
        Lines.Select(l => TextLine().Match(l)).Where(m => m.Success && m.Groups["language"].Value == InstallerName(culture))
            .ToDictionary(m => m.Groups["text"].Value, m => m.Groups["value"].Value);

    private static string Interface(string culture, string key)
    {
        var file = culture == "en" ? "Strings.resx" : $"Strings.{culture}.resx";
        return (string)XDocument.Load(Path.Combine(AppFolder(), "Resources", file)).Root!.Elements("data")
            .Single(d => (string?)d.Attribute("name") == key).Element("value")!;
    }

    [Fact]
    public void The_installer_has_the_interface_languages_with_English_first()
    {
        var languages = Lines.Select(l => LanguageLine().Match(l)).Where(m => m.Success).ToList();
        var names = languages.Select(m => m.Groups["name"].Value).ToList();
        Assert.Equal("en", names[0]);
        Assert.Equal(Cultures.Select(c => InstallerName(c.Data)).Order(StringComparer.Ordinal), names.Order(StringComparer.Ordinal));
        // The files Inno Setup doesn't come with are in the repository.
        Assert.All(languages.Select(m => m.Groups["file"].Value).Where(f => !f.StartsWith("compiler:", StringComparison.Ordinal)),
            f => Assert.True(File.Exists(Path.Combine(AppFolder(), f)), $"{f} is missing."));
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_language_has_every_text(string culture)
    {
        var texts = TextsOf(culture);
        Assert.Equal(Texts.Order(), texts.Keys.Order());
        Assert.All(texts.Values, t => Assert.False(string.IsNullOrWhiteSpace(t)));
        // The extensions and the name are the same in every language, whatever the access key.
        Assert.Contains(".ttb", texts["OpenTtb"].Replace("&", ""));
        Assert.Contains(".sdltb", texts["OpenSdltb"].Replace("&", ""));
        Assert.All(["OpenTtb", "OpenSdltb", "TermbaseType"], t => Assert.Contains("vocabula", texts[t], StringComparison.Ordinal));
    }

    /// <summary>Settings writes the file type's name too (Ui/FileTypes.cs), so the two must be the same.</summary>
    [Theory]
    [MemberData(nameof(Cultures))]
    public void The_texts_the_interface_has_are_the_same(string culture)
    {
        var texts = TextsOf(culture);
        Assert.Equal(Interface(culture, "Ft_TypeName"), texts["TermbaseType"]);
        Assert.Equal(Interface(culture, "Ft_Title"), texts["TermbaseFiles"].TrimEnd(':', '：', ' ', '\u00a0'));
    }

    /// <summary>The script uses the translated texts, and every text it uses is one of them or Inno Setup's own.</summary>
    [Fact]
    public void The_script_uses_the_translated_texts()
    {
        var script = File.ReadAllText(Path.Combine(AppFolder(), "Vocabula.iss"));
        Assert.Contains("#include \"Installer\\Languages.iss\"", script);
        var used = Regex.Matches(script, @"\{cm:(\w+)").Select(m => m.Groups[1].Value).Distinct();
        Assert.Equal(Texts.Concat(["AdditionalIcons", "CreateDesktopIcon", "LaunchProgram"]).Order(), used.Order());
        Assert.DoesNotMatch("Description: \"[^{]", script);
    }
}
