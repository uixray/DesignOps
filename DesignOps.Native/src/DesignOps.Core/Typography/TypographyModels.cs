namespace DesignOps.Core.Typography;

public enum TypographyProfile
{
    Russian,
    English
}

public sealed record TypographyOptions(TypographyProfile Profile = TypographyProfile.Russian);

public sealed record TypographyResult(
    string OriginalText,
    string Text,
    bool Changed,
    IReadOnlyList<string> Warnings);
