using System.Globalization;
using System.Text.RegularExpressions;

namespace DesignOps.Core.Assistant;

public static class TextTools
{
    public static string Transform(string text, TextTransformKind kind)
    {
        ArgumentNullException.ThrowIfNull(text);
        return kind switch
        {
            TextTransformKind.Uppercase => text.ToUpperInvariant(),
            TextTransformKind.Lowercase => text.ToLowerInvariant(),
            TextTransformKind.TitleCase => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant()),
            // Preserve the existing AHK cycle: uppercase -> lowercase -> titlecase -> uppercase.
            TextTransformKind.ToggleCase => text == text.ToUpperInvariant() ? text.ToLowerInvariant()
                : text == text.ToLowerInvariant() ? Transform(text, TextTransformKind.TitleCase) : text.ToUpperInvariant(),
            TextTransformKind.SentenceCase => Regex.Replace(text.ToLowerInvariant(), @"(^|[.!?]\s+)(\p{L})", m => m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant(), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)),
            TextTransformKind.TrimLines => Regex.Replace(text, @"(?m)^[ \t]+|[ \t]+(?=\r?$)", "", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)),
            TextTransformKind.NormalizeSpaces => Regex.Replace(text, "[ \\t]+", " ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
    public static string Wrap(string text, WrapKind kind) => Wrap(text, 0, text.Length, kind).Text;
    public static TextEditResult Wrap(string text, int selectionStart, int selectionLength, WrapKind kind)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (selectionStart < 0 || selectionLength < 0 || selectionStart > text.Length - selectionLength)
            throw new ArgumentOutOfRangeException(nameof(selectionStart));
        if (SplitsSurrogate(text, selectionStart) || SplitsSurrogate(text, selectionStart + selectionLength))
            throw new ArgumentException("Выделение не должно разделять Unicode-символ.");
        var selected = text.Substring(selectionStart, selectionLength);
        var (left, right) = kind switch
        {
            WrapKind.RussianQuotes => ("«", "»"), WrapKind.EnglishQuotes => ("“", "”"),
            WrapKind.Parentheses => ("(", ")"), WrapKind.SquareBrackets => ("[", "]"),
            WrapKind.Braces => ("{", "}"), WrapKind.InlineCode => ("`", "`"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        if (kind == WrapKind.RussianQuotes && selected.Length >= 2)
        {
            if (selected.StartsWith('«') && selected.EndsWith('»')) { left = "„"; right = "“"; selected = selected[1..^1]; }
            else if (selected.StartsWith('„') && selected.EndsWith('“')) selected = selected[1..^1];
        }
        var result = text[..selectionStart] + left + selected + right + text[(selectionStart + selectionLength)..];
        return new(result, selectionStart + left.Length, selected.Length);
    }
    private static bool SplitsSurrogate(string text, int index) => index > 0 && index < text.Length && char.IsHighSurrogate(text[index - 1]) && char.IsLowSurrogate(text[index]);
}
