using Vocabula.Ui;

namespace Vocabula.Tests;

/// <summary>Which way a reply reads (TDD 6.2, #141).</summary>
public class TextDirectionTests
{
    [Theory]
    [InlineData("Preferred term used: 70.0% (14 of 20 segments).", false)]
    [InlineData("The Arabic term is ماسح ضوئي.", false)]
    [InlineData("1. Abtaster hinzufügen.\n2. Übersetzung prüfen.", false)]
    [InlineData("用語を確認しました。", false)]
    [InlineData("تحقق من الترجمة مرة أخرى.", true)]
    [InlineData("יש לבדוק את התרגום שוב.", true)]
    public void Text_reads_in_the_direction_of_its_letters(string text, bool rightToLeft) =>
        Assert.Equal(rightToLeft, TextDirection.MostlyRightToLeft(text));

    [Theory]
    [InlineData("scanner هو المصطلح المفضل في هذا الإدخال.")]
    [InlineData("**Scanner** הוא המונח המועדף בערך הזה.")]
    public void A_term_at_the_start_does_not_decide_the_direction(string text) =>
        Assert.True(TextDirection.MostlyRightToLeft(text));

    [Theory]
    [InlineData("انظر https://example.com/a/very/long/address/in/latin/letters هنا.")]
    [InlineData("انظر [الصفحة](https://example.com/a/very/long/address/in/latin/letters).")]
    [InlineData("شغّل `vocabula --workspace Termbases --language ar` الآن.")]
    [InlineData("شغّل:\n```\nvocabula --workspace Termbases\n  --language ar\n```\nالآن.")]
    [InlineData("شغّل الآن:\n```\nvocabula --workspace Termbases --language ar")]
    public void Code_and_addresses_are_left_out(string text) =>
        Assert.True(TextDirection.MostlyRightToLeft(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("70.0% (14 / 20)")]
    [InlineData("https://example.com")]
    public void Text_without_letters_has_no_direction(string? text) =>
        Assert.Null(TextDirection.MostlyRightToLeft(text));
}
