using System.Text;
using System.Text.RegularExpressions;
using DesignOps.Core.Contracts;

namespace DesignOps.Core.Typography;

/// <summary>Deterministic offline typography. Protected spans are copied byte-for-byte as UTF-16 text.</summary>
public sealed class LocalTypographyService : ITypographyService
{
    private const string NonBreakingSpace = "\u00a0";
    private const string ThinSpace = "\u2009";
    private const string HorizontalSpace = @"[ \t\u00a0\u202f\u2009]";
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
        + "|(?<!\\w)\\d{4}-\\d{2}-\\d{2}(?!\\w)|(?<!\\w)v?\\d+(?:\\.\\d+){2,}(?!\\w)"
        + "|\\b0x[0-9a-f]+\\b|(?<!\\w)[+-]?\\d+(?:\\.\\d+)?[eE][+-]?\\d+(?!\\w)"
        + "|(?<!\\w)\\d+\\.{2,}\\d+"
        + "|-?\\d+(?:\\.\\d+)?(?:px|em|rem|vh|vw|%|ms|s|deg)(?!\\w)",
        RegexOptions.IgnoreCase);

    private static readonly Regex RepeatedSpaces = CreateRegex("[ \\t]+");
    private static readonly Regex BeforePunctuation = CreateRegex(HorizontalSpace + "+([,.;:!?…»”\\)\\]])");
    private static readonly Regex AfterOpeningBracket = CreateRegex(@"([\(\[])" + HorizontalSpace + "+");
    private static readonly Regex AfterPunctuation = CreateRegex("([,;:!?])(?=[^\\s,.;:!?»”’)\\]}])");
    private static readonly Regex NumberUnit = CreateRegex(
        @"(?<![\w./-])(\d+(?:[.,]\d+)?)[ \t\u00a0\u202f]+(%|°[CFС]|px|pt|mm|cm|km|m|kg|g|КБ|МБ|ГБ|кг|км|мин|г|м|ч|с)(?!\w)",
        RegexOptions.IgnoreCase);
    private static readonly Regex ProseDash = CreateRegex(@"(?<=[^\s\d]) - (?=[^\s\d])");
    private static readonly Regex Ellipsis = CreateRegex(@"\.{2,}");
    private static readonly Regex MixedExclamation = CreateRegex(@"!+[ \t]*\?+|\?+[ \t]*!+");
    private static readonly Regex RepeatedPunctuation = CreateRegex(@"([?!,;:])\1+");
    private static readonly Regex CopyrightSymbols = CreateRegex(@"\((c|r|tm)\)", RegexOptions.IgnoreCase);
    // Spaced subtraction is deliberately distinct from a compact prose range.
    private static readonly Regex NumberRange = CreateRegex(@"(?<![\w.\-–])(\d+)-(\d+)(?![\w.\-–])");
    private static readonly Regex Dimensions = CreateRegex(@"(?<!\w)(\d{2,})[ \t]*[xх][ \t]*(\d+)(?!\w)", RegexOptions.IgnoreCase);
    private static readonly Regex BeforeDash = CreateRegex(@"(?<=\S)" + HorizontalSpace + "+—");
    private static readonly Regex InitialsBeforeName = CreateRegex(@"([А-ЯЁ]\.)" + HorizontalSpace + @"*([А-ЯЁ]\.)" + HorizontalSpace + @"+([А-ЯЁ][а-яё-]+)");
    private static readonly Regex InitialsAfterName = CreateRegex(@"([А-ЯЁ][а-яё-]+)" + HorizontalSpace + @"+([А-ЯЁ]\.)" + HorizontalSpace + @"*([А-ЯЁ]\.)");
    private static readonly Regex CommonAbbreviation = CreateRegex(HorizontalSpace + @"+(и[ \t]+т\.[ \t]*[дп]\.|и[ \t]+др\.)", RegexOptions.IgnoreCase);
    private static readonly Regex Organization = CreateRegex(@"(?<!\p{L})(№|§|ОАО|ЗАО|ООО|ПАО|АО)" + HorizontalSpace + @"+(?=\S)", RegexOptions.IgnoreCase);
    private static readonly Regex NumberRussianWord = CreateRegex(@"(?<![\w./])(\d+(?:[.,]\d+)?)" + HorizontalSpace + @"+([а-яё§№]+)(?!\p{L})", RegexOptions.IgnoreCase);
    private static readonly Regex Currency = CreateRegex(@"(?<![\w./])([+-]?\d+(?:[.,]\d+)?)" + HorizontalSpace + @"*(руб\.?|RUR|RUB|р\.|USD|EUR)(?![\p{L}\d])", RegexOptions.IgnoreCase);
    private static readonly Regex Percent = CreateRegex(@"(\d+(?:[.,]\d+)?)" + HorizontalSpace + @"+%");
    private static readonly Regex Celsius = CreateRegex(@"(?<![\w./])([+-]?\d+(?:[.,]\d+)?)" + HorizontalSpace + @"*°?[ \t]*C(?!\p{L})");
    private static readonly Regex DecimalPoint = CreateRegex(@"(?<![\w.])([+-]?\d+)\.(\d+)(?!\w|\.\d)");
    private static readonly Regex Thousands = CreateRegex(@"(?<![\w.,\u2009])(\d{4,})(,\d+)?(?![\w.,\u2009])");
    private static readonly Regex YearSuffix = CreateRegex(@"^" + HorizontalSpace + @"+г(?:\.|од(?:а|у|ом|е|ы|ов|ах|ами)?\b)", RegexOptions.IgnoreCase);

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
        value = AfterOpeningBracket.Replace(value, "$1");
        value = Ellipsis.Replace(value, "…");
        value = MixedExclamation.Replace(value, "?!");
        value = RepeatedPunctuation.Replace(value, "$1");
        value = CopyrightSymbols.Replace(value, match => match.Groups[1].Value.ToLowerInvariant() switch
        { "c" => "©", "r" => "®", _ => "™" });
        value = value.Replace("+-", "±", StringComparison.Ordinal);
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
        value = NumberRange.Replace(value, "$1–$2");
        value = Dimensions.Replace(value, "$1×$2");
        value = NormalizeQuotes(value, profile);
        if (profile != TypographyProfile.Russian) return value;

        value = BeforeDash.Replace(value, NonBreakingSpace + "—");
        value = InitialsBeforeName.Replace(value, "$1$2" + NonBreakingSpace + "$3");
        value = InitialsAfterName.Replace(value, "$1" + NonBreakingSpace + "$2$3");
        value = CommonAbbreviation.Replace(value, NonBreakingSpace + "$1");
        value = Organization.Replace(value, "$1" + NonBreakingSpace);
        value = NumberRussianWord.Replace(value, "$1" + NonBreakingSpace + "$2");
        value = Currency.Replace(value, match => match.Groups[1].Value + NonBreakingSpace +
            (match.Groups[2].Value.ToUpperInvariant() switch { "USD" => "$", "EUR" => "€", _ => "₽" }));
        value = Percent.Replace(value, "$1" + ThinSpace + "%");
        value = Celsius.Replace(value, "$1" + NonBreakingSpace + "°C");
        value = DecimalPoint.Replace(value, "$1,$2");
        var beforeGrouping = value;
        return Thousands.Replace(value, match =>
        {
            var digits = match.Groups[1].Value;
            // Pixel dimensions retain their familiar compact notation: 1920×1080.
            if ((match.Index > 0 && beforeGrouping[match.Index - 1] == '×') ||
                (match.Index + match.Length < beforeGrouping.Length && beforeGrouping[match.Index + match.Length] == '×')) return match.Value;
            // Keep a year written with an explicit year label readable (legacy grouped 2026 as 2 026).
            if (digits.Length == 4 && YearSuffix.IsMatch(beforeGrouping[(match.Index + match.Length)..])) return match.Value;
            var grouped = new StringBuilder(digits.Length + digits.Length / 3);
            for (var i = 0; i < digits.Length; i++)
            {
                if (i > 0 && (digits.Length - i) % 3 == 0) grouped.Append(ThinSpace);
                grouped.Append(digits[i]);
            }
            return grouped + match.Groups[2].Value;
        });
    }

    private static string NormalizeQuotes(string value, TypographyProfile profile)
    {
        var result = new StringBuilder(value.Length);
        var start = 0;
        for (var end = 0; end <= value.Length; end++)
        {
            if (end < value.Length && value[end] is not ('\r' or '\n')) continue;
            result.Append(NormalizeQuoteLine(value[start..end], profile));
            if (end < value.Length) result.Append(value[end]);
            start = end + 1;
        }
        return result.ToString();
    }

    private static string NormalizeQuoteLine(string line, TypographyProfile profile)
    {
        static bool IsQuote(char c) => c is '"' or '«' or '»' or '„' or '“' or '”';
        var remaining = line.Count(IsQuote);
        if (remaining == 0 || remaining % 2 != 0) return line;
        var output = new StringBuilder(line.Length);
        var depth = 0;
        for (var i = 0; i < line.Length; i++)
        {
            var character = line[i];
            if (!IsQuote(character)) { output.Append(character); continue; }
            remaining--;
            var before = i > 0 ? line[i - 1] : ' ';
            var after = i + 1 < line.Length ? line[i + 1] : ' ';
            var opening = depth == 0 || (remaining >= depth &&
                (character is '«' or '„' || (character is not ('»' or '”') &&
                (char.IsWhiteSpace(before) || before is '(' or '[' or '{' or '«' or '„') &&
                !char.IsWhiteSpace(after) && after is not ('.' or ',' or ';' or ':' or '!' or '?' or ')' or ']' or '}' or '"' or '»' or '”'))));
            if (opening)
            {
                output.Append(profile == TypographyProfile.Russian ? depth == 0 ? '«' : '„' : depth == 0 ? '“' : '‘');
                depth++;
                while (i + 1 < line.Length && char.IsWhiteSpace(line[i + 1])) i++;
            }
            else
            {
                while (output.Length > 0 && char.IsWhiteSpace(output[^1])) output.Length--;
                depth--;
                output.Append(profile == TypographyProfile.Russian ? depth == 0 ? '»' : '“' : depth == 0 ? '”' : '’');
            }
        }
        return depth == 0 ? output.ToString() : line;
    }

    private static Regex CreateRegex(string expression, RegexOptions options = RegexOptions.None) =>
        new(expression, options | RegexOptions.CultureInvariant, MatchTimeout);
}
