using DesignOps.Core.Assistant;

namespace DesignOps.Core.Tests;

public sealed class AssistantTextToolsTests
{
    [Fact]
    public void Catalog_includes_every_legacy_insert_command_and_distinguishes_invisible_spaces()
    {
        var required = new Dictionary<string, string>
        {
            ["insert.ellipsis"] = "…", ["insert.guillemet-left"] = "«", ["insert.guillemet-right"] = "»",
            ["insert.ruble"] = "₽", ["insert.en-dash"] = "–", ["insert.math-minus"] = "−",
            ["insert.arrow-right"] = "→", ["insert.check"] = "✓", ["insert.nbsp"] = "\u00a0", ["insert.narrow-nbsp"] = "\u202f"
        };
        foreach (var item in required) Assert.Equal(item.Value, SymbolCatalog.All.Single(x => x.Id == item.Key).Symbol);
        Assert.Equal(SymbolCatalog.All.Count, SymbolCatalog.All.Select(x => x.Id).Distinct().Count());
        Assert.Equal("\u00a0", Assert.Single(SymbolCatalog.Search("U+00A0")).Symbol);
        Assert.Equal("\u202f", Assert.Single(SymbolCatalog.Search("U+202F")).Symbol);
        Assert.Equal("\u2009", Assert.Single(SymbolCatalog.Search("U+2009")).Symbol);
    }
    [Fact]
    public void Wrapping_retains_the_selected_content_and_empty_selection_becomes_a_caret_between_brackets()
    {
        var result = TextTools.Wrap("До 😀 после", 3, 2, WrapKind.SquareBrackets);
        Assert.Equal("До [😀] после", result.Text);
        Assert.Equal("😀", result.Text.Substring(result.SelectionStart, result.SelectionLength));
        var empty = TextTools.Wrap("ab", 1, 0, WrapKind.Parentheses);
        Assert.Equal("a()b", empty.Text);
        Assert.Equal(2, empty.SelectionStart);
        Assert.Equal(0, empty.SelectionLength);
        Assert.Throws<ArgumentException>(() => TextTools.Wrap("😀", 1, 1, WrapKind.Braces));
    }
    [Fact]
    public void Russian_quote_wrapper_preserves_legacy_nested_toggle()
    {
        var first = TextTools.Wrap("текст", WrapKind.RussianQuotes);
        var second = TextTools.Wrap(first, WrapKind.RussianQuotes);
        Assert.Equal("«текст»", first);
        Assert.Equal("„текст“", second);
        Assert.Equal(first, TextTools.Wrap(second, WrapKind.RussianQuotes));
    }
    [Fact]
    public void Case_cycle_matches_AHK_and_line_tools_preserve_line_endings_and_nbsp()
    {
        var lower = TextTools.Transform("ТЕКСТ ИНТЕРФЕЙСА", TextTransformKind.ToggleCase);
        var title = TextTools.Transform(lower, TextTransformKind.ToggleCase);
        Assert.Equal("текст интерфейса", lower);
        Assert.Equal("Текст Интерфейса", title);
        Assert.Equal("ТЕКСТ ИНТЕРФЕЙСА", TextTools.Transform(title, TextTransformKind.ToggleCase));
        Assert.Equal("a\r\nb\nc", TextTools.Transform("  a  \r\n b\n c ", TextTransformKind.TrimLines));
        Assert.Equal("a b\r\n5\u00a0кг", TextTools.Transform("a  \tb\r\n5\u00a0кг", TextTransformKind.NormalizeSpaces));
    }
}
