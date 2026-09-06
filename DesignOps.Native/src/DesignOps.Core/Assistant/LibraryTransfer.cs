using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesignOps.Core.Assistant;

/// <summary>Explicit, in-memory interchange. This service never reads files or executes imported commands.</summary>
public static class LibraryTransfer
{
    public const int MaximumJsonLength = 20_000_000;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    public static string Export(AssistantLibrary library) => JsonSerializer.Serialize(LibraryService.Checked(library), Options);
    public static AssistantLibrary Parse(string json)
    {
        using var document = Read(json);
        ValidateSchema(document.RootElement);
        foreach (var collection in new[] { "entries", "recipes", "buffer" })
            if (document.RootElement.EnumerateObject().Count(x => x.Name.Equals(collection, StringComparison.OrdinalIgnoreCase)) != 1)
                throw new ArgumentException("Отсутствуют обязательные коллекции библиотеки или обнаружены повторяющиеся поля.");
        return LibraryService.Checked(document.RootElement.Deserialize<AssistantLibrary>(Options)
            ?? throw new ArgumentException("Библиотека отсутствует."));
    }
    public static LibraryImportResult Import(string json, AssistantLibrary current)
    {
        LibraryService.Checked(current);
        using var document = Read(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("Нужен JSON-объект библиотеки.");
        var warnings = new List<string>();
        var entries = current.Entries.ToList();
        var recipes = current.Recipes.ToList();
        var buffer = current.Buffer.ToList();
        var remapped = new Dictionary<string, string>(StringComparer.Ordinal);
        var added = 0;
        var skipped = 0;
        string AddEntry(LibraryEntry entry)
        {
            var existing = entries.FirstOrDefault(x => x.Id == entry.Id || (x.Kind == entry.Kind && x.BlockGroup == entry.BlockGroup
                && x.Title.Trim().Equals(entry.Title.Trim(), StringComparison.OrdinalIgnoreCase)));
            if (existing is not null) { skipped++; return existing.Id; }
            var candidate = current with { Entries = entries.Append(entry).ToArray(), Recipes = recipes, Buffer = buffer };
            if (LibraryService.Validate(candidate).Count > 0) { skipped++; warnings.Add("Некорректная запись пропущена."); return ""; }
            entries.Add(entry); added++; return entry.Id;
        }
        void AddRecipe(PromptRecipe recipe)
        {
            if (recipes.Any(x => x.Id == recipe.Id || x.Title.Trim().Equals(recipe.Title.Trim(), StringComparison.OrdinalIgnoreCase))) { skipped++; return; }
            var candidate = current with { Entries = entries, Recipes = recipes.Append(recipe).ToArray(), Buffer = buffer };
            if (LibraryService.Validate(candidate).Count > 0) { skipped++; warnings.Add("Рецепт пропущен: проверьте название и ссылки на блоки."); return; }
            recipes.Add(recipe); added++;
        }
        var hasSchema = document.RootElement.EnumerateObject().Any(x => x.Name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase));
        if (hasSchema)
        {
            var source = Parse(json);
            foreach (var entry in source.Entries) remapped[entry.Id] = AddEntry(entry);
            foreach (var recipe in source.Recipes) AddRecipe(recipe with { BlockIds = recipe.BlockIds.Select(id => remapped.GetValueOrDefault(id, id)).ToArray() });
            foreach (var item in source.Buffer)
            {
                if (buffer.Any(x => x.Id == item.Id) || buffer.Count >= LibraryService.MaximumBufferEntries) { skipped++; continue; }
                var candidate = current with { Entries = entries, Recipes = recipes, Buffer = buffer.Append(item).ToArray() };
                if (LibraryService.Validate(candidate).Count > 0) { skipped++; warnings.Add("Некорректная запись буфера пропущена."); continue; }
                buffer.Add(item); added++;
            }
        }
        else
        {
            var knownLegacySections = new[] { "snippets", "prompts", "agents", "skills", "prompt_blocks", "recipes", "applications", "plugins", "context_rules" };
            if (!document.RootElement.EnumerateObject().Any(x => knownLegacySections.Contains(x.Name, StringComparer.Ordinal)))
                throw new ArgumentException("Формат не распознан. Выберите экспорт библиотеки или legacy data.json.");
            foreach (var (section, kind) in new[] { ("snippets", LibraryEntryKind.Snippet), ("prompts", LibraryEntryKind.Prompt), ("agents", LibraryEntryKind.Agent), ("skills", LibraryEntryKind.Skill) })
            {
                if (!document.RootElement.TryGetProperty(section, out var values)) continue;
                if (values.ValueKind != JsonValueKind.Object) { warnings.Add("Некорректный раздел библиотеки пропущен."); skipped++; continue; }
                foreach (var property in values.EnumerateObject())
                {
                    var text = ReadText(property.Value);
                    if (text is null) { skipped++; continue; }
                    var ignore = property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("ignore_context", out var ignoreValue)
                        && (ignoreValue.ValueKind == JsonValueKind.True || (ignoreValue.ValueKind == JsonValueKind.Number && ignoreValue.TryGetInt32(out var flag) && flag != 0));
                    AddEntry(new(StableId(section, property.Name), property.Name, text, kind, IgnoreContext: ignore));
                }
            }
            if (document.RootElement.TryGetProperty("prompt_blocks", out var groups) && groups.ValueKind == JsonValueKind.Object)
            {
                foreach (var (name, group) in new[] { ("roles", PromptBlockGroup.Role), ("tasks", PromptBlockGroup.Task), ("output_formats", PromptBlockGroup.OutputFormat), ("constraints", PromptBlockGroup.Constraint) })
                {
                    if (!groups.TryGetProperty(name, out var values) || values.ValueKind != JsonValueKind.Object) continue;
                    foreach (var property in values.EnumerateObject())
                    {
                        var text = ReadText(property.Value);
                        if (text is null) { skipped++; continue; }
                        remapped[name + "." + property.Name] = AddEntry(new(StableId(name, property.Name), property.Name, text, LibraryEntryKind.Block, group));
                    }
                }
            }
            if (document.RootElement.TryGetProperty("recipes", out var legacyRecipes) && legacyRecipes.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in legacyRecipes.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String)
                        AddRecipe(new(StableId("recipes", property.Name), property.Name, [], property.Value.GetString()!));
                    else if (property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("blocks", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
                    {
                        var references = blocks.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? remapped.GetValueOrDefault(x.GetString()!, "") : "").ToArray();
                        var extra = property.Value.TryGetProperty("text", out var extraValue) && extraValue.ValueKind == JsonValueKind.String ? extraValue.GetString()! : "";
                        AddRecipe(new(StableId("recipes", property.Name), property.Name, references, extra));
                    }
                    else { skipped++; warnings.Add("Некорректный рецепт пропущен."); }
                }
            }
            var supported = new HashSet<string>(["snippets", "prompts", "agents", "skills", "prompt_blocks", "recipes"], StringComparer.Ordinal);
            foreach (var section in document.RootElement.EnumerateObject().Where(x => !supported.Contains(x.Name)))
            {
                skipped += section.Value.ValueKind == JsonValueKind.Object ? section.Value.EnumerateObject().Count() : 1;
                warnings.Add("Неподдерживаемый раздел не импортирован. Запуск приложений, плагины, правила окон и настройки AI настраиваются отдельно.");
            }
            warnings.Add("Перенесены только текстовые библиотеки и рецепты. Ключи, настройки провайдеров и команды запуска не импортируются.");
        }
        var result = LibraryService.Checked(current with { Entries = entries.ToArray(), Recipes = recipes.ToArray(), Buffer = buffer.ToArray() });
        return new(result, added, skipped, warnings.Distinct().ToArray());
    }
    private static string? ReadText(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()
        : value.ValueKind == JsonValueKind.Object && value.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
    private static string StableId(string section, string title) => "import." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(section + "\0" + title)))[..24].ToLowerInvariant();
    private static JsonDocument Read(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > MaximumJsonLength) throw new ArgumentException("Файл библиотеки превышает допустимый размер.");
        return JsonDocument.Parse(json.TrimStart('\uFEFF'));
    }
    private static void ValidateSchema(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new ArgumentException("Нужен JSON-объект библиотеки.");
        var count = 0;
        var invalid = false;
        foreach (var property in root.EnumerateObject())
        {
            if (!property.Name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase)) continue;
            count++;
            if (property.Value.ValueKind != JsonValueKind.Number) { invalid = true; continue; }
            if (!property.Value.TryGetInt32(out var version) || version > AssistantLibrary.CurrentSchemaVersion) throw new NotSupportedException("Библиотека создана более новой версией приложения.");
            invalid |= version != AssistantLibrary.CurrentSchemaVersion;
        }
        if (count != 1 || invalid) throw new ArgumentException("Некорректная версия библиотеки.");
    }
}
