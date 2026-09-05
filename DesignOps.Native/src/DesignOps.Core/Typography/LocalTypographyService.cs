using System.Text;
using System.Text.RegularExpressions;
using DesignOps.Core.Contracts;

namespace DesignOps.Core.Typography;

/// <summary>Deterministic offline typography. Protected spans are copied byte-for-byte as UTF-16 text.</summary>
public sealed class LocalTypographyService : ITypographyService
{
    private const string NonBreakingSpace = "\u00a0";
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

    // Order matters: a fenced code block must be consumed before inline code.
    // Unterminated code stays protected through the end of its block/line.
    private static readonly Regex Protected = CreateRegex(
        "```[\\s\\S]*?(?:```|\\z)|`[^`\\r\\n]*(?:`|(?=\\r?\\n|\\z))"
        + "|https?://[^\\s<>]+|[\\w.+-]+@[\\w.-]+\\.[A-Za-z]{2,}"
        + "|\"(?:[A-Za-z]:\\\\|\\\\\\\\)[^\"\\r\\n]*\""
        + "|(?:[A-Za-z]:\\\\|\\\\\\\\)[^\\s<>\"']+"
        + "|(?<![\\w/])/(?:[^\\s/<>\"']+/)*[^\\s/<>\"']+"
        + "|#[0-9a-fA-F]{3,8}\\b|(?:rgba?|hsla?)\\([^)]*\\)|var\\(--[^)]*\\)"
        + "|-?\\d+(?:\\.\\d+)?(?:px|em|rem|vh|vw|%|ms|s|deg)(?!\\w)",
        RegexOptions.IgnoreCase);

    private static readonly Regex RepeatedSpaces = CreateRegex("[ \\t]+");
    private static readonly Regex BeforePunctuation = CreateRegex("[ \\t\\u00a0\\u202f]+([,.;:!?])");
    private static readonly Regex AfterPunctuation = CreateRegex("([,;:!?])(?=[^\\s,.;:!?»”’)\\]}])");
    private static readonly Regex NumberUnit = CreateRegex(
        @"(?<![\w./-])(\d+(?:[.,]\d+)?)[ \t\u00a0\u202f]+(%|°[CFС]|px|pt|mm|cm|km|m|kg|g|КБ|МБ|ГБ|кг|км|мин|г|м|ч|с)(?!\w)",
        RegexOptions.IgnoreCase);
    private static readonly Regex PairedQuotes = CreateRegex("\"([^\"\\r\\n]+)\"");
    private static readonly Regex ProseDash = CreateRegex(@"(?<=[^\s\d]) - (?=[^\s\d])");
    private static readonly Regex Ellipsis = CreateRegex(@"(?<![\d.])\.{3}(?![\d.])");

    public TypographyResult Transform(string text, TypographyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        options ??= new TypographyOptions();
        if (!Enum.IsDefined(options.Profile))
            throw new ArgumentOutOfRangeException(nameof(options), "Unknown typography profile.");

        try
        {
            var result = new StringBuilder(text.Length);
            var cursor = 0;
            foreach (Match match in Protected.Matches(text))
            {
                result.Append(Normalize(text[cursor..match.Index], options.Profile));
                result.Append(match.Value);
                cursor = match.Index + match.Length;
            }
            result.Append(Normalize(text[cursor..], options.Profile));
            var transformed = result.ToString();
            return new TypographyResult(text, transformed, transformed != text, Array.Empty<string>());
        }
        catch (RegexMatchTimeoutException)
        {
            // Never return partially transformed text when a protection scan cannot complete.
            return new TypographyResult(text, text, false,
                new[] { "Текст оставлен без изменений: превышено время безопасной обработки." });
        }
    }

    private static string Normalize(string value, TypographyProfile profile)
    {
        value = RepeatedSpaces.Replace(value, " ");
        value = BeforePunctuation.Replace(value, "$1");
        // Decimal commas and times are content, not punctuation-spacing errors.
        var beforeSpacing = value;
        value = AfterPunctuation.Replace(value, match =>
            (match.Value is "," or ":")
            && match.Index > 0
            && char.IsDigit(beforeSpacing[match.Index - 1])
            && char.IsDigit(beforeSpacing[match.Index + 1])
                ? match.Value
                : match.Value + " ");
        value = NumberUnit.Replace(value, "$1" + NonBreakingSpace + "$2");
        // Keep numeric expressions and list markers unchanged; only normalize a dash inside prose.
        value = ProseDash.Replace(value, " — ");
        value = Ellipsis.Replace(value, "…");
        return PairedQuotes.Replace(value, match => profile == TypographyProfile.Russian
            ? "«" + match.Groups[1].Value + "»"
            : "“" + match.Groups[1].Value + "”");
    }

    private static Regex CreateRegex(string expression, RegexOptions options = RegexOptions.None) =>
        new(expression, options | RegexOptions.CultureInvariant, MatchTimeout);
}
