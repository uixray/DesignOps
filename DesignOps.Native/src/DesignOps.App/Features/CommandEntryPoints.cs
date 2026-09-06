using System.IO;
using DesignOps.Core.Assistant;
using DesignOps.Infrastructure.Library;

namespace DesignOps.App;

public partial class MainWindow
{
    public void NavigateSection(string section)
    {
        var id = section switch
        {
            "translate" => "assistant", "ai" or "agents" or "skills" => "prompts",
            "typography" or "case" => "text", "plugins" => "launchers", _ => section
        };
        if (section is "ai" or "agents" or "skills")
            _selectedLibraryId = _library.Entries.FirstOrDefault(e => e.Kind == (section == "agents" ? LibraryEntryKind.Agent : section == "skills" ? LibraryEntryKind.Skill : LibraryEntryKind.Prompt))?.Id;
        Navigate(_sections.Any(item => item.Id == id) ? id : "help");
    }

    public void SetCommandInput(string text)
    {
        SetSource(text); _assistantDraft = text;
        if (_section == "assistant") ShowSection("assistant");
    }

    public Task AddSelectionToBufferAsync(string text, string source) => AddBufferAsync(text, source);

    public Task OpenCommandAsync(string id, string? capturedText = null)
    {
        if (capturedText is not null) { SetSource(capturedText); _assistantDraft = capturedText; }
        if (id == "translate")
            _assistantSystemPrompt = "Переведи текст пользователя: русский на английский, другой язык на русский. Сохрани смысл, структуру и форматирование. Верни только перевод.";
        NavigateSection(id);
        return Task.CompletedTask;
    }

    internal async Task<IReadOnlyDictionary<string, bool>> RunCommandCenterSmokeAsync(string outputDirectory)
    {
        var originalStore = _libraryStore; var originalLibrary = _library;
        var originalReadOnly = _libraryReadOnly; var originalUndo = _undoLibrary;
        var results = new Dictionary<string, bool>();
        try
        {
            _libraryStore = new JsonLibraryStore(Path.Combine(outputDirectory, "command-center-library-" + Guid.NewGuid().ToString("N") + ".json"));
            var loaded = await _libraryStore.LoadAsync(); _library = loaded.Library; _libraryReadOnly = false;
            Navigate("text"); SetSource("Smoke текст"); TransformWith(TextTransformKind.Uppercase);
            results["textCase"] = _result == "SMOKE ТЕКСТ";
            WrapSource(WrapKind.RussianQuotes); results["textWrap"] = _result.Contains("«Smoke текст»", StringComparison.Ordinal);
            LoadExampleAndTransform(); results["typography"] = _currentResult && _result != ExampleText;
            Navigate("symbols"); var firstSymbol = SymbolCatalog.All.First(); SelectSymbol(firstSymbol.Id);
            results["symbols"] = _symbolList?.SelectedItem is SymbolItem;
            var snippet = new LibraryEntry("smoke.snippet", "Smoke snippet", "Reusable smoke text", LibraryEntryKind.Snippet);
            await SaveEntryAsync(snippet); _selectedLibraryId = snippet.Id; Navigate("snippets");
            results["snippetCrud"] = LibraryService.Search(_library, "Smoke snippet").Any(e => e.Text == snippet.Text);
            var prompt = new LibraryEntry("smoke.prompt", "Smoke prompt", "Explain the supplied text.", LibraryEntryKind.Prompt);
            await SaveEntryAsync(prompt); Navigate("prompts");
            results["promptCrud"] = _library.Entries.Any(e => e.Id == prompt.Id);
            var role = _library.Entries.First(e => e.Kind == LibraryEntryKind.Block && e.BlockGroup == PromptBlockGroup.Role);
            var recipe = new PromptRecipe("smoke.recipe", "Smoke recipe", new[] { role.Id }, "Smoke context");
            await SaveRecipeAsync(recipe); _selectedRecipeId = recipe.Id; Navigate("composer");
            var composed = ComposeDraft(recipe.BlockIds, recipe.ExtraText, PromptIntelligence.Standard, false);
            results["composer"] = composed.Text.Contains("Smoke context", StringComparison.Ordinal) && composed.Text.Contains(role.Text, StringComparison.Ordinal);
            await AddBufferAsync("Smoke buffer text", "Smoke"); Navigate("buffer");
            results["buffer"] = _library.Buffer.Any(b => b.Text == "Smoke buffer text");
            var exported = LibraryTransfer.Export(_library);
            var reimport = PreviewLibraryImport(exported);
            results["libraryImportExport"] = reimport.Added == 0 && reimport.Skipped > 0;
            await DeleteEntryAsync(snippet.Id);
            results["delete"] = !_library.Entries.Any(e => e.Id == snippet.Id);
            var reloaded = await _libraryStore.LoadAsync();
            results["libraryPersistence"] = reloaded.Library.Recipes.Any(r => r.Id == recipe.Id)
                && reloaded.Library.Buffer.Any(b => b.Text == "Smoke buffer text");
            foreach (var section in new[] { "assistant", "voice", "launchers", "settings", "help" })
            {
                Navigate(section); UpdateLayout(); results[section + "View"] = PageContent.Content is not null;
            }
            UpdateVoiceState(new(true, IsRecording: true));
            UpdateVoiceState(new(true, IsRecording: false), assistant: true);
            results["voiceSessionIsolation"] = _dictationRecording && !_assistantRecording;
            UpdateVoiceState(new(true, IsRecording: false));
            UpdateVoiceState(new(true, IsRecording: true), assistant: true);
            UpdateVoiceState(new(true, IsRecording: false));
            results["voiceSessionIsolation"] &= !_dictationRecording && _assistantRecording;
            UpdateVoiceState(new(true, IsRecording: false), assistant: true);
            UpdateVoiceState(new(true, "Synthetic partial", IsRecording: true));
            UpdateVoiceState(new(true, Cancelled: true, IsRecording: false));
            results["voiceCancelClearsText"] = _voiceText.Length == 0 && _voiceEditor?.Text.Length == 0;
            SearchBox.Text = "Smoke prompt"; results["globalSearch"] = _searchResults.Count > 0;
            SearchBox.Text = ""; LoadExampleAndTransform();
            return results;
        }
        finally
        {
            _libraryStore = originalStore; _library = originalLibrary; _libraryReadOnly = originalReadOnly; _undoLibrary = originalUndo;
            UndoLibraryButton.Visibility = originalUndo is null ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        }
    }
}
