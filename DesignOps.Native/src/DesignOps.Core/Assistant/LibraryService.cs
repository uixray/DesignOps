namespace DesignOps.Core.Assistant;

public static class LibraryService
{
    public const int MaximumTextLength = 200_000;
    public const int MaximumEntries = 10_000;
    public const int MaximumBufferEntries = 500;

    public static IReadOnlyList<string> Validate(AssistantLibrary library)
    {
        var errors = new List<string>();
        if (library is null) return ["Библиотека отсутствует."];
        if (library.SchemaVersion != AssistantLibrary.CurrentSchemaVersion) errors.Add("Неподдерживаемая версия библиотеки.");
        if (library.Entries is null || library.Recipes is null || library.Buffer is null) return ["Отсутствуют обязательные коллекции библиотеки."];
        if (library.Entries.Count > MaximumEntries || library.Recipes.Count > MaximumEntries || library.Buffer.Count > MaximumBufferEntries)
            errors.Add("Превышен лимит записей библиотеки.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in library.Entries)
        {
            if (item is null) { errors.Add("Пустая запись библиотеки."); continue; }
            if (string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id)) errors.Add("ID записей должны быть уникальными.");
            if (string.IsNullOrWhiteSpace(item.Title) || item.Title.Length > 200 || !names.Add($"{item.Kind}:{item.BlockGroup}:{item.Title.Trim()}")) errors.Add("Название отсутствует, слишком длинное или повторяется в категории.");
            if (string.IsNullOrWhiteSpace(item.Text) || item.Text.Length > MaximumTextLength) errors.Add("Текст отсутствует или превышает лимит.");
            if (!Enum.IsDefined(item.Kind) || !Enum.IsDefined(item.BlockGroup)
                || (item.Kind == LibraryEntryKind.Block) != (item.BlockGroup != PromptBlockGroup.None)) errors.Add("Некорректный тип записи или группа блока.");
        }
        var blockIds = library.Entries.Where(x => x is { Kind: LibraryEntryKind.Block }).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        names.Clear();
        foreach (var recipe in library.Recipes)
        {
            if (recipe is null) { errors.Add("Пустой рецепт."); continue; }
            if (string.IsNullOrWhiteSpace(recipe.Id) || !ids.Add(recipe.Id)) errors.Add("ID рецепта должен быть уникальным.");
            if (string.IsNullOrWhiteSpace(recipe.Title) || recipe.Title.Length > 200 || !names.Add(recipe.Title.Trim())) errors.Add("Некорректное или повторяющееся название рецепта.");
            if (recipe.BlockIds is null || recipe.BlockIds.Any(id => !blockIds.Contains(id))) errors.Add("Рецепт ссылается на отсутствующий блок.");
            if (recipe.ExtraText is null || recipe.ExtraText.Length > MaximumTextLength) errors.Add("Некорректный дополнительный текст рецепта.");
        }
        foreach (var item in library.Buffer)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id)
                || string.IsNullOrWhiteSpace(item.Text) || item.Text.Length > MaximumTextLength
                || item.SourceLabel?.Length > 500) errors.Add("Некорректная запись буфера.");
        }
        return errors.Distinct().ToArray();
    }

    public static IReadOnlyList<LibraryEntry> Search(AssistantLibrary library, string query, LibraryEntryKind? kind = null) =>
        library.Entries.Where(x => (kind is null || x.Kind == kind)
            && (string.IsNullOrWhiteSpace(query) || x.Title.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)
                || x.Text.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)))
        .OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToArray();

    public static AssistantLibrary UpsertEntry(AssistantLibrary library, LibraryEntry entry) => Checked(library with
    { Entries = library.Entries.Where(x => x.Id != entry.Id).Append(entry).ToArray() });
    public static AssistantLibrary RemoveEntry(AssistantLibrary library, string id)
    {
        if (library.Recipes.Any(r => r.BlockIds.Contains(id))) throw new InvalidOperationException("Блок используется в рецепте. Сначала измените рецепт.");
        return Checked(library with { Entries = library.Entries.Where(x => x.Id != id).ToArray() });
    }
    public static AssistantLibrary UpsertRecipe(AssistantLibrary library, PromptRecipe recipe) => Checked(library with
    { Recipes = library.Recipes.Where(x => x.Id != recipe.Id).Append(recipe).ToArray() });
    public static AssistantLibrary RemoveRecipe(AssistantLibrary library, string id) => Checked(library with
    { Recipes = library.Recipes.Where(x => x.Id != id).ToArray() });
    public static AssistantLibrary AddBuffer(AssistantLibrary library, string text, string? sourceLabel = null) => Checked(library with
    { Buffer = library.Buffer.Append(new BufferEntry(Guid.NewGuid().ToString("N"), text, DateTimeOffset.UtcNow, sourceLabel)).ToArray() });
    public static AssistantLibrary RemoveBuffer(AssistantLibrary library, string id) => Checked(library with
    { Buffer = library.Buffer.Where(x => x.Id != id).ToArray() });
    public static AssistantLibrary ClearBuffer(AssistantLibrary library) => library with { Buffer = [] };
    public static AssistantLibrary Checked(AssistantLibrary library)
    {
        var errors = Validate(library);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(library));
        return library;
    }
}
