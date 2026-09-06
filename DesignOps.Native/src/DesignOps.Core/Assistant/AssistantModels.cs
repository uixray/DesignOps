namespace DesignOps.Core.Assistant;

public enum LibraryEntryKind { Snippet, Prompt, Agent, Skill, Block }
public enum PromptBlockGroup { None, Role, Task, OutputFormat, Constraint }
public sealed record LibraryEntry(string Id, string Title, string Text, LibraryEntryKind Kind,
    PromptBlockGroup BlockGroup = PromptBlockGroup.None, string? ProviderId = null, bool IgnoreContext = false);
public sealed record PromptRecipe(string Id, string Title, IReadOnlyList<string> BlockIds, string ExtraText = "");
public sealed record BufferEntry(string Id, string Text, DateTimeOffset CreatedAt, string? SourceLabel = null);
public sealed record AssistantLibrary
{
    public const int CurrentSchemaVersion = 1;
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public IReadOnlyList<LibraryEntry> Entries { get; init; } = [];
    public IReadOnlyList<PromptRecipe> Recipes { get; init; } = [];
    public IReadOnlyList<BufferEntry> Buffer { get; init; } = [];
}
public enum LibraryLoadStatus { Loaded, DefaultsNotFound, DefaultsInvalidFile, UnsupportedSchema }
public sealed record LibraryLoadResult(AssistantLibrary Library, LibraryLoadStatus Status);
public sealed record LibraryImportResult(AssistantLibrary Library, int Added, int Skipped, IReadOnlyList<string> Warnings);
public sealed record SymbolItem(string Id, string Symbol, string Name, string Category, string Unicode, string? SuggestedHotkey = null);
public enum TextTransformKind { Uppercase, Lowercase, TitleCase, ToggleCase, SentenceCase, TrimLines, NormalizeSpaces }
public enum WrapKind { RussianQuotes, EnglishQuotes, Parentheses, SquareBrackets, Braces, InlineCode }
public sealed record TextEditResult(string Text, int SelectionStart, int SelectionLength);
public enum PromptIntelligence { Fast, Standard, Advanced, Expert }
public sealed record ComposerRequest(IReadOnlyList<string> BlockIds, string Context = "", PromptIntelligence Intelligence = PromptIntelligence.Standard, bool IncludeBuffer = false);
public sealed record CompositionResult(string Text, IReadOnlyList<string> Warnings);
