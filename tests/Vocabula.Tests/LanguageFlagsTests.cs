using System.Runtime.CompilerServices;
using System.Windows.Markup;
using System.Windows.Media;
using Vocabula.Terminology.Languages;

namespace Vocabula.Tests;

/// <summary>
/// The flags beside languages (#54): which flag a language code takes, that every language Windows knows takes a flag
/// the set has or none, and that every flag drawing in vocabula/Ui/Flags reads as a drawing of the flag's shape.
/// </summary>
public sealed class LanguageFlagsTests
{
    private static string Folder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "vocabula", "Ui", "Flags"));

    private static HashSet<string> Flags() =>
        Directory.GetFiles(Folder(), "*.xaml").Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.Ordinal)!;

    [Theory]
    [InlineData("EN-GB", "gb")]
    [InlineData("EN-US", "us")]
    [InlineData("PT-BR", "br")]
    [InlineData("DE-AT", "at")]
    [InlineData("en-gb", "gb")]
    [InlineData("EN", "gb")]
    [InlineData("DE", "de")]
    [InlineData("ES", "es")]
    [InlineData("PT", "pt")]
    [InlineData("FR", "fr")]
    [InlineData("SV", "se")]
    [InlineData("JA", "jp")]
    [InlineData("ZH-CN", "cn")]
    [InlineData("ZH-TW", "tw")]
    [InlineData("ES-EM", "es")]
    [InlineData("NO-NY", "no")]
    [InlineData("SR-SP", "rs")]
    [InlineData("AR-EG", "eg")]
    [InlineData("CA-ES", "es-ct")]
    [InlineData("CA", "es-ct")]
    [InlineData("CY-GB", "gb-wls")]
    [InlineData("EN-150", "eu")]
    public void A_language_takes_its_flag(string code, string flag) => Assert.Equal(flag, LanguageFlags.Flag(code));

    [Theory]
    [InlineData("AR")]
    [InlineData("EO")]
    [InlineData("LA")]
    [InlineData("ES-419")]
    [InlineData("EN-001")]
    [InlineData("XX")]
    [InlineData("")]
    public void A_language_without_a_sensible_flag_takes_none(string code) => Assert.Null(LanguageFlags.Flag(code));

    [Theory]
    [InlineData("AR", "AR")]
    [InlineData("ar-sa", "AR")]
    [InlineData("ES-419", "ES")]
    [InlineData("HAW-US", "HAW")]
    public void The_badge_is_the_language_part_of_the_code(string code, string badge) => Assert.Equal(badge, LanguageFlags.Badge(code));

    [Fact]
    public void Every_language_Windows_knows_takes_a_flag_the_set_has_or_none()
    {
        var flags = Flags();
        var missing = MultiTermLocales.All()
            .Select(x => (x.Code, Flag: LanguageFlags.Flag(x.Code)))
            .Where(x => x.Flag is not null && !flags.Contains(x.Flag))
            .Select(x => $"{x.Code} {x.Flag}")
            .ToList();
        // A country the set lacks shows the code instead, as the interface checks; none is expected today.
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_flag_reads_as_a_drawing_of_the_flags_shape()
    {
        var problems = new List<string>();
        // XAML is read on a single-threaded apartment, as WPF needs.
        var thread = new Thread(() =>
        {
            foreach (var file in Directory.GetFiles(Folder(), "*.xaml"))
            {
                try
                {
                    var drawing = (DrawingGroup)XamlReader.Parse(File.ReadAllText(file));
                    var b = drawing.Bounds;
                    // Every drawing is the set's 640 x 480 box, whatever its flag's shape (the converter's frame).
                    if (b.IsEmpty || Math.Abs(b.Width - 640) > 0.5 || Math.Abs(b.Height - 480) > 0.5 || Math.Abs(b.X) > 0.5 || Math.Abs(b.Y) > 0.5)
                        problems.Add($"{Path.GetFileName(file)} {b}");
                }
                catch (Exception e)
                {
                    problems.Add($"{Path.GetFileName(file)} {e.Message}");
                }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(Flags().Count > 250);
        Assert.Empty(problems);
    }
}
