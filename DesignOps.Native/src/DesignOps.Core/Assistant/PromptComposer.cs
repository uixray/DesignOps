namespace DesignOps.Core.Assistant;

public static class PromptComposer
{
    public static CompositionResult Compose(AssistantLibrary library, ComposerRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Intelligence)) throw new ArgumentOutOfRangeException(nameof(request));
        var parts = new List<string>();
        var warnings = new List<string>();
        foreach (var id in request.BlockIds)
        {
            var block = library.Entries.FirstOrDefault(x => x.Id == id && x.Kind == LibraryEntryKind.Block);
            if (block is null) warnings.Add("Один из выбранных блоков отсутствует. Проверьте состав промпта.");
            else parts.Add(block.Text);
        }
        parts.Add(request.Intelligence switch
        {
            PromptIntelligence.Fast => "Уровень проработки: быстрый. Дай короткий практический ответ.",
            PromptIntelligence.Advanced => "Уровень проработки: подробный. Проверь ограничения, альтернативы и крайние случаи.",
            PromptIntelligence.Expert => "Уровень проработки: экспертный. Разделяй факты и предположения, обоснуй решения и опиши проверку результата.",
            _ => "Уровень проработки: стандартный. Дай конкретный структурированный результат."
        });
        if (!string.IsNullOrWhiteSpace(request.Context)) parts.Add("Контекст задачи:\n" + request.Context);
        if (request.IncludeBuffer && library.Buffer.Count > 0) parts.Add("Материалы из буфера:\n" + string.Join("\n\n---\n\n", library.Buffer.Select(x => x.Text)));
        return new(string.Join("\n\n", parts), warnings.Distinct().ToArray());
    }
    public static CompositionResult ComposeRecipe(AssistantLibrary library, string recipeId, string context = "",
        PromptIntelligence intelligence = PromptIntelligence.Standard, bool includeBuffer = false)
    {
        var recipe = library.Recipes.FirstOrDefault(x => x.Id == recipeId);
        if (recipe is null) return new("", ["Рецепт не найден."]);
        var result = Compose(library, new(recipe.BlockIds, context, intelligence, includeBuffer));
        return string.IsNullOrWhiteSpace(recipe.ExtraText) ? result : result with { Text = result.Text + "\n\n" + recipe.ExtraText };
    }
}
