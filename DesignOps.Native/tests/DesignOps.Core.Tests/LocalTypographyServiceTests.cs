using DesignOps.Core.Typography;

namespace DesignOps.Core.Tests;

public sealed class LocalTypographyServiceTests
{
    private readonly LocalTypographyService _service = new();

    [Theory]
    [InlineData("Привет  ,мир!  Цена 10 кг.", "Привет, мир! Цена 10\u00a0кг.")]
    [InlineData("Да  ,нет ; возможно!", "Да, нет; возможно!")]
    [InlineData("12 px и 5 кг", "12\u00a0px и 5\u00a0кг")]
    [InlineData("Скидка 10 %; вес 2,5 кг; время 10:30.", "Скидка 10\u2009%; вес 2,5\u00a0кг; время 10:30.")]
    [InlineData("10\r\nкг\r\n! Строка\n; другая", "10\r\nкг\r\n! Строка\n; другая")]
    [InlineData("Файл  -  готов... Размер 24 px...", "Файл\u00a0— готов… Размер 24\u00a0px…")]
    [InlineData("Температура -5.5; 5 - 3; 2026-09-05; 1...3; 1.2.3\n- Список", "Температура -5,5; 5 - 3; 2026-09-05; 1...3; 1.2.3\n- Список")]
    public void Normalization_is_idempotent_and_preserves_numbers_and_line_breaks(string source, string expected)
    {
        var result = _service.Transform(source);

        Assert.Equal(source, result.OriginalText);
        Assert.Equal(expected, result.Text);
        Assert.Equal(source != expected, result.Changed);
        Assert.Empty(result.Warnings);
        Assert.False(_service.Transform(result.Text).Changed);
    }

    [Theory]
    [InlineData("https://example.com/a-b?q=10%20px")]
    [InlineData("me+work@example.com")]
    [InlineData("`a  ,b`")]
    [InlineData("```x  ,y\r\n10 кг```")]
    [InlineData("```unfinished  ,code\n10 кг")]
    [InlineData("`unfinished  ,code")]
    [InlineData(@"C:\work\a-b.css")]
    [InlineData("\"C:\\design assets\\a  b.css\"")]
    [InlineData(@"\\server\share\a-b.css")]
    [InlineData("/usr/local/a-b")]
    [InlineData("#aabbcc")]
    [InlineData("var(--space-2)")]
    [InlineData("rgb(1,  2,3)")]
    [InlineData("hsl(120,  100%,50%)")]
    [InlineData("12px")]
    [InlineData("-0.5rem")]
    [InlineData("50%")]
    public void Technical_spans_survive_inside_ordinary_text(string protectedText)
    {
        var source = "До  , " + protectedText + " конец";
        var result = _service.Transform(source);

        Assert.Equal("До, " + protectedText + " конец", result.Text);
        Assert.False(_service.Transform(result.Text).Changed);
    }

    [Theory]
    [InlineData(TypographyProfile.Russian, "«Готово»")]
    [InlineData(TypographyProfile.English, "“Готово”")]
    public void Profile_changes_only_paired_prose_quotes(TypographyProfile profile, string expectedQuote)
    {
        var source = "\"Готово\"  , `\"code  ,x\"` и rgb(1,  2,3)";
        var result = _service.Transform(source, new TypographyOptions(profile));

        Assert.Equal(expectedQuote + ", `\"code  ,x\"` и rgb(1,  2,3)", result.Text);
        Assert.False(_service.Transform(result.Text, new TypographyOptions(profile)).Changed);
    }

    [Fact]
    public void Combined_protected_spans_match_the_existing_python_regression_fixture()
    {
        var source = string.Join(" | ", new[]
        {
            "https://example.com/a-b?q=10%20px", "me@example.com", "`a  ,b`", "```x  ,y```",
            @"C:\work\a-b.css", "/usr/local/a-b", "#aabbcc", "var(--space-2)", "rgb(1,  2,3)", "12px"
        });

        Assert.Equal(source, _service.Transform(source).Text);
    }

    [Theory]
    [InlineData("\"https://example.com/a?q=10%20px\"")]
    [InlineData("\"До `a  ,b` после\"")]
    [InlineData("\"me+work@example.com\"")]
    public void Quotes_crossing_protected_spans_remain_paired_and_unchanged(string source)
    {
        // A conservative first release does not pair quotes across opaque technical spans.
        foreach (var profile in Enum.GetValues<TypographyProfile>())
        {
            var options = new TypographyOptions(profile);
            var result = _service.Transform(source, options);
            Assert.Equal(source, result.Text);
            Assert.False(_service.Transform(result.Text, options).Changed);
        }
    }

    [Fact]
    public void Dash_and_ellipsis_changes_stop_at_technical_span_boundaries()
    {
        var technical = @"https://example.com/a...b `x - y...` C:\draft...\file.css";
        var source = "Файл  -  готов... " + technical;

        var result = _service.Transform(source);

        Assert.Equal("Файл\u00a0— готов… " + technical, result.Text);
        Assert.False(_service.Transform(result.Text).Changed);
    }
}
