using DesignOps.Core.Typography;

namespace DesignOps.Core.Tests;

public sealed class LegacyTypographyParityTests
{
    private readonly LocalTypographyService _service = new();

    [Theory]
    [InlineData("(c) (R) (tm) +-", "© ® ™ ±")]
    [InlineData("10-20; 1920 x1080; 24х48", "10–20; 1920×1080; 24×48")]
    [InlineData("100 RUB; 200 RUR; 300 руб.; 400 р.; 50 USD; 60 EUR", "100\u00a0₽; 200\u00a0₽; 300\u00a0₽; 400\u00a0₽; 50\u00a0$; 60\u00a0€")]
    [InlineData("12.5 %; 20 C; -5.5°C", "12,5\u2009%; 20\u00a0°C; -5,5\u00a0°C")]
    [InlineData("10000; 1234567.89; -5.5; 3.14.", "10\u2009000; 1\u2009234\u2009567,89; -5,5; 3,14.")]
    [InlineData("А. С. Пушкин; Пушкин А. С.", "А.С.\u00a0Пушкин; Пушкин\u00a0А.С.")]
    [InlineData("ООО Ромашка; АО Компания; № 10; § 2; 10 яблок", "ООО\u00a0Ромашка; АО\u00a0Компания; №\u00a010; §\u00a02; 10\u00a0яблок")]
    [InlineData("Список и т.д. и т.п. и др.", "Список\u00a0и т.д.\u00a0и т.п.\u00a0и др.")]
    [InlineData("Текст - готов; слово — слово", "Текст\u00a0— готов; слово\u00a0— слово")]
    [InlineData("Он сказал: \"Это \"цитата\"\".", "Он сказал: «Это „цитата“».")]
    [InlineData("“Привет” и « слово » и \" текст \".", "«Привет» и «слово» и «текст».")]
    [InlineData("( текст ) [ слово ]; да!!; нет??; что!?; слово..; ещё....", "(текст) [слово]; да!; нет?; что?!; слово…; ещё…")]
    [InlineData("В 2026 году; 2026-09-05; 5 - 3; 1...3", "В 2026\u00a0году; 2026-09-05; 5 - 3; 1...3")]
    public void Russian_profile_restores_legacy_rules_without_second_pass_changes(string source, string expected)
    {
        var result = _service.Transform(source, new(TypographyProfile.Russian));
        Assert.Equal(expected, result.Text);
        Assert.Equal(source, result.OriginalText);
        Assert.Empty(result.Warnings);
        Assert.False(_service.Transform(result.Text, new(TypographyProfile.Russian)).Changed);
    }

    [Theory]
    [InlineData("https://example.test/10000-20000?q=3.14&size=1920x1080")]
    [InlineData("`10000; 3.14; 10-20; (c); +-; 50 %`")]
    [InlineData("```\r\n10000 RUB\r\n3.14 - 2\r\n```")]
    [InlineData("192.168.100.100")]
    [InlineData("v1.22.333")]
    [InlineData("1.2.3")]
    [InlineData("0x12345678")]
    [InlineData("1.25e-10")]
    [InlineData("50%")]
    [InlineData("-0.5rem")]
    [InlineData("rgb(10000,  2,3)")]
    [InlineData(@"C:\10000\draft-3.14.css")]
    public void Technical_literals_stay_exact_while_nearby_prose_changes(string technical)
    {
        var result = _service.Transform("(c) | " + technical + " | 100 RUB");
        Assert.Equal("© | " + technical + " | 100\u00a0₽", result.Text);
        Assert.False(_service.Transform(result.Text).Changed);
    }

    [Fact]
    public void English_profile_keeps_decimal_currency_and_russian_binding_conventions()
    {
        const string source = "10000; 3.14; 100 RUB; ООО Компания; А. С. Пушкин; слово - слово; \"ready\"; (c); 10-20";
        const string expected = "10000; 3.14; 100 RUB; ООО Компания; А. С. Пушкин; слово — слово; “ready”; ©; 10–20";
        var result = _service.Transform(source, new(TypographyProfile.English));
        Assert.Equal(expected, result.Text);
        Assert.False(_service.Transform(result.Text, new(TypographyProfile.English)).Changed);
    }

    [Fact]
    public void Rules_never_join_lines_or_pair_quotes_across_them()
    {
        const string source = "10\r\nяблок\nООО\r\nКомпания\n(\r\nслово\r\n)\nА.\nС. Пушкин\n\"начало\nконец\"\n10000 RUB";
        var result = _service.Transform(source);
        Assert.Equal(source.Replace("10000 RUB", "10\u2009000\u00a0₽"), result.Text);
        Assert.False(_service.Transform(result.Text).Changed);
    }

    [Fact]
    public void Repeated_normalization_preserves_nested_english_quotes()
    {
        var result = _service.Transform("He said: \"A \"nested\" quote\".", new(TypographyProfile.English));
        Assert.Equal("He said: “A ‘nested’ quote”.", result.Text);
        Assert.False(_service.Transform(result.Text, new(TypographyProfile.English)).Changed);
    }
}
