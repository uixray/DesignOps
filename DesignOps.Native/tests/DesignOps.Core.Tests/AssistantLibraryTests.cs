using DesignOps.Core.Assistant;

namespace DesignOps.Core.Tests;

public sealed class AssistantLibraryTests
{
    [Fact]
    public void Starter_library_covers_legacy_categories_and_all_recipes_resolve_after_export_roundtrip()
    {
        var library = SeedLibrary.CreateDefault();
        Assert.Equal(13, library.Entries.Count(x => x.Kind == LibraryEntryKind.Prompt));
        Assert.Equal(7, library.Entries.Count(x => x.Kind == LibraryEntryKind.Agent));
        Assert.Equal(8, library.Entries.Count(x => x.Kind == LibraryEntryKind.Skill));
        Assert.Equal(8, library.Entries.Count(x => x.Kind == LibraryEntryKind.Snippet));
        Assert.Equal(23, library.Entries.Count(x => x.Kind == LibraryEntryKind.Block));
        Assert.Equal(4, library.Recipes.Count);
        var restored = LibraryTransfer.Parse(LibraryTransfer.Export(library));
        foreach (var recipe in restored.Recipes)
        {
            var result = PromptComposer.ComposeRecipe(restored, recipe.Id);
            Assert.Empty(result.Warnings);
            foreach (var id in recipe.BlockIds) Assert.Contains(restored.Entries.Single(x => x.Id == id).Text, result.Text);
        }
        Assert.Equal(LibraryTransfer.Export(library), LibraryTransfer.Export(restored));
    }

    [Fact]
    public void Editing_a_referenced_block_changes_composition_and_deletion_cannot_break_the_recipe()
    {
        var original = SeedLibrary.CreateDefault();
        var recipe = original.Recipes[0];
        var block = original.Entries.Single(x => x.Id == recipe.BlockIds[0]);
        var edited = LibraryService.UpsertEntry(original, block with { Title = "Новая роль", Text = "Новая инструкция." });

        Assert.Contains("Новая инструкция.", PromptComposer.ComposeRecipe(edited, recipe.Id).Text);
        Assert.DoesNotContain("Новая инструкция.", PromptComposer.ComposeRecipe(original, recipe.Id).Text);
        Assert.Throws<InvalidOperationException>(() => LibraryService.RemoveEntry(edited, block.Id));
        var withoutRecipes = edited with { Recipes = [] };
        Assert.DoesNotContain(LibraryService.RemoveEntry(withoutRecipes, block.Id).Entries, x => x.Id == block.Id);
    }

    [Fact]
    public void Legacy_import_preserves_text_references_and_skips_executable_and_provider_configuration()
    {
        const string legacy = """
        {"snippets":{"Пример":"Строка 1\n---\nСтрока 2"},"prompts":{"Промпт":{"text":"Инструкция","provider":"never-export-provider-secret","ignore_context":1}},
        "agents":{"Агент":"Роль агента"},"skills":{"Навык":"Правила"},"prompt_blocks":{"roles":{"Роль":"Роль."},"tasks":{"Задача":"Задача."}},
        "recipes":{"Рецепт":{"blocks":["roles.Роль","tasks.Задача"],"text":"Дополнение."}},
        "applications":{"App":{"path":"never-execute-command","key":"Ctrl+P"}},"plugins":{"Plugin":{"cmd":"never-execute-plugin","sub":"payload"}},
        "context_rules":{"private.exe":"never-export-context"},"api_key":"never-export-api-key"}
        """;
        var result = LibraryTransfer.Import(legacy, new AssistantLibrary());
        Assert.Equal(7, result.Added);
        Assert.Equal(4, result.Skipped);
        Assert.NotEmpty(result.Warnings);
        Assert.True(result.Library.Entries.Single(x => x.Kind == LibraryEntryKind.Prompt).IgnoreContext);
        Assert.Null(result.Library.Entries.Single(x => x.Kind == LibraryEntryKind.Prompt).ProviderId);
        Assert.Equal("Строка 1\n---\nСтрока 2", result.Library.Entries.Single(x => x.Kind == LibraryEntryKind.Snippet).Text);
        Assert.Empty(PromptComposer.ComposeRecipe(result.Library, result.Library.Recipes[0].Id).Warnings);
        var exported = LibraryTransfer.Export(result.Library);
        Assert.DoesNotContain("never-export", exported);
        Assert.DoesNotContain("never-execute", exported);
        var again = LibraryTransfer.Import(legacy, result.Library);
        Assert.Equal(0, again.Added);
        Assert.Equal(exported, LibraryTransfer.Export(again.Library));
    }

    [Fact]
    public void Import_collisions_keep_existing_text_and_remap_recipe_links_instead_of_losing_them()
    {
        var current = new AssistantLibrary { Entries = [new("existing-role", "Роль", "Мой текст", LibraryEntryKind.Block, PromptBlockGroup.Role)] };
        var source = new AssistantLibrary
        {
            Entries = [new("incoming-role", "роль", "Входящий текст", LibraryEntryKind.Block, PromptBlockGroup.Role)],
            Recipes = [new("incoming-recipe", "Рецепт", ["incoming-role"])]
        };
        var result = LibraryTransfer.Import(LibraryTransfer.Export(source), current);
        Assert.Equal(1, result.Added);
        Assert.Equal(1, result.Skipped);
        Assert.Equal("existing-role", result.Library.Recipes[0].BlockIds[0]);
        Assert.Contains("Мой текст", PromptComposer.ComposeRecipe(result.Library, "incoming-recipe").Text);
        Assert.DoesNotContain("Входящий текст", LibraryTransfer.Export(result.Library));
    }

    [Fact]
    public void Invalid_legacy_recipe_reports_missing_blocks_without_creating_a_partial_recipe()
    {
        var result = LibraryTransfer.Import("""{"recipes":{"Missing":{"blocks":["roles.missing"]}}}""", new AssistantLibrary());
        Assert.Equal(0, result.Added);
        Assert.Equal(1, result.Skipped);
        Assert.Empty(result.Library.Recipes);
        Assert.Contains(result.Warnings, x => x.Contains("Рецепт"));
    }

    [Fact]
    public void Buffer_is_explicit_and_keeps_separator_like_text_intact_through_export_and_composition()
    {
        const string content = "---\ndate: пользовательский текст\n---\n# Заголовок\nМатериал";
        var original = SeedLibrary.CreateDefault();
        var buffered = LibraryService.AddBuffer(original, content);
        Assert.Empty(original.Buffer);
        var restored = LibraryTransfer.Parse(LibraryTransfer.Export(buffered));
        Assert.Equal(content, Assert.Single(restored.Buffer).Text);
        Assert.DoesNotContain(content, PromptComposer.Compose(restored, new([])).Text);
        Assert.Contains(content, PromptComposer.Compose(restored, new([], IncludeBuffer: true)).Text);
        Assert.Empty(LibraryService.RemoveBuffer(restored, restored.Buffer[0].Id).Buffer);
        Assert.Empty(LibraryService.ClearBuffer(restored).Buffer);
    }

    [Fact]
    public void Duplicate_names_and_invalid_block_groups_are_rejected_before_save()
    {
        var library = new AssistantLibrary { Entries = [new("a", "Название", "Текст", LibraryEntryKind.Snippet)] };
        Assert.Throws<ArgumentException>(() => LibraryService.UpsertEntry(library, new("b", " название ", "Другой", LibraryEntryKind.Snippet)));
        Assert.Throws<ArgumentException>(() => LibraryService.UpsertEntry(library, new("b", "Блок", "Текст", LibraryEntryKind.Block)));
        Assert.Throws<ArgumentException>(() => LibraryService.UpsertRecipe(library, new("recipe", "Рецепт", ["a"])));
        Assert.Equal("a", Assert.Single(LibraryService.Search(library, "текст", LibraryEntryKind.Snippet)).Id);
    }

    [Fact]
    public void Unrelated_json_is_not_silently_accepted_as_an_empty_library()
    {
        Assert.Throws<ArgumentException>(() => LibraryTransfer.Parse("""{"schemaVersion":1,"modules":[]}"""));
        Assert.Throws<ArgumentException>(() => LibraryTransfer.Import("{}", new AssistantLibrary()));
    }
}
