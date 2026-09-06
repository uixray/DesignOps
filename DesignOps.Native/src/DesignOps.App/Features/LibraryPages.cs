using System.Windows;
using System.Windows.Controls;
using DesignOps.App.Features;
using DesignOps.Core.Assistant;
using DesignOps.App.Assistant;

namespace DesignOps.App;

public partial class MainWindow
{
    private UIElement BuildLibraryPage(bool snippets)
    {
        var filter = Ui.Edit();
        var list = new ListBox { DisplayMemberPath = "Title" };
        var title = Ui.Edit(); var body = Ui.Edit(multiline: true);
        var kinds = snippets ? new[] { LibraryEntryKind.Snippet }
            : new[] { LibraryEntryKind.Prompt, LibraryEntryKind.Agent, LibraryEntryKind.Skill, LibraryEntryKind.Block };
        var kind = Ui.Select(kinds.Select(KindLabel));
        var groups = Enum.GetValues<PromptBlockGroup>();
        var group = Ui.Select(new[] { "Не задана", "Роль", "Задача", "Формат ответа", "Ограничение" });
        var ignoreContext = new CheckBox { Content = "Использовать без контекста приложения" };
        var providerOverride = Ui.Select(new[] { new AssistantProviderSettings("", "Активный профиль", "OpenAiCompatible", "", "") }.Concat(_providers).ToArray(), displayMember: "Name");
        providerOverride.MaxWidth = 380;
        string? currentId = null;
        string? providerId = null;
        void Fill(LibraryEntry? entry)
        {
            currentId = entry?.Id; providerId = entry?.ProviderId;
            title.Text = entry?.Title ?? ""; body.Text = entry?.Text ?? "";
            kind.SelectedItem = KindLabel(entry?.Kind ?? kinds[0]);
            group.SelectedIndex = (int)(entry?.BlockGroup ?? PromptBlockGroup.None);
            ignoreContext.IsChecked = entry?.IgnoreContext == true;
            var choice = _providers.FirstOrDefault(p => p.Id == providerId || p.Name == providerId);
            providerOverride.SelectedItem = choice ?? providerOverride.Items[0];
        }
        void Refresh()
        {
            var sourceEntries = string.IsNullOrWhiteSpace(filter.Text) ? _library.Entries : LibraryService.Search(_library, filter.Text);
            var entries = sourceEntries.Where(e => snippets ? e.Kind == LibraryEntryKind.Snippet : e.Kind != LibraryEntryKind.Snippet).ToList();
            list.ItemsSource = entries;
            list.SelectedItem = entries.FirstOrDefault(e => e.Id == _selectedLibraryId) ?? entries.FirstOrDefault();
            if (list.SelectedItem is null) Fill(null);
        }
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is LibraryEntry entry) { _selectedLibraryId = entry.Id; Fill(entry); }
        };
        filter.TextChanged += (_, _) => Refresh();
        var save = Ui.Action("Сохранить", () => RunUi(async () =>
        {
            var selectedKind = kinds[Math.Max(0, kind.SelectedIndex)];
            var entry = new LibraryEntry(currentId ?? Guid.NewGuid().ToString("N"), title.Text.Trim(), body.Text,
                selectedKind, selectedKind == LibraryEntryKind.Block ? groups[Math.Max(0, group.SelectedIndex)] : PromptBlockGroup.None,
                (providerOverride.SelectedItem as AssistantProviderSettings)?.Id is { Length: > 0 } overrideId ? overrideId : null, ignoreContext.IsChecked == true);
            await SaveEntryAsync(entry); _selectedLibraryId = entry.Id; Refresh(); SetFeedback("Запись сохранена.");
        }), true);
        save.IsEnabled = !_libraryReadOnly;
        var remove = Ui.Action("Удалить", () => RunUi(async () =>
        {
            if (currentId is null) return;
            await DeleteEntryAsync(currentId); _selectedLibraryId = null; Refresh(); SetFeedback("Запись удалена. Изменение можно отменить.");
        }));
        remove.IsEnabled = !_libraryReadOnly;
        var fields = snippets ? Ui.Stack(Ui.Field("Название", title))
            : Ui.Stack(Ui.Field("Название", title), Ui.Row(Ui.Field("Тип записи", kind), Ui.Field("Группа блока", group)), Ui.Field("AI-провайдер для этой записи", providerOverride), ignoreContext);
        if (!snippets) { kind.Width = 150; group.Width = 170; kind.Margin = new Thickness(0, 0, 12, 0); }
        string InsertionText() => snippets || ignoreContext.IsChecked == true || string.IsNullOrWhiteSpace(_host?.ApplicationContextInstruction)
            ? body.Text : body.Text + "\n\n" + _host!.ApplicationContextInstruction;
        var actions = Ui.Row(save, Ui.Action("Скопировать", () => RunUi(() => CopyAndReportAsync(InsertionText()))),
            Ui.Action("Вставить", () => RunUi(() => PasteAndReportAsync(InsertionText()))),
            Ui.Action("Ассистенту", () =>
            {
                if (!string.IsNullOrWhiteSpace(providerId) && !_providers.Any(p => p.Id == providerId || p.Name == providerId)
                    && providerOverride.SelectedItem is not AssistantProviderSettings { Id.Length: > 0 })
                { SetFeedback("Профиль этой записи не найден. Выберите провайдера или сохраните запись с активным профилем."); return; }
                if (ignoreContext.IsChecked == true) { _includeAppContext = false; _includeBuffer = false; }
                else _includeAppContext = !snippets;
                _selectedProviderId = providerOverride.SelectedItem is AssistantProviderSettings { Id.Length: > 0 } selectedProvider
                    ? selectedProvider.Id : _providers.FirstOrDefault(p => p.IsActive)?.Id ?? _providers.FirstOrDefault()?.Id ?? "";
                SendToAssistant(body.Text, !snippets);
            }),
            Ui.Action("В буфер", () => RunUi(() => AddBufferAsync(body.Text, title.Text))), remove);
        var sidebar = Ui.Layout(Ui.Stack(Ui.Field("Поиск по библиотеке", filter),
            Ui.Action("Новая запись", () => { list.SelectedItem = null; _selectedLibraryId = null; Fill(null); title.Focus(); })),
            list, Ui.Stack(Ui.Row(
                Ui.Action("Выше", () => RunUi(async () => { if (currentId is not null) { await MoveEntryAsync(currentId, -1); Refresh(); } })),
                Ui.Action("Ниже", () => RunUi(async () => { if (currentId is not null) { await MoveEntryAsync(currentId, 1); Refresh(); } }))),
                Ui.Text("Изменения сохраняются кнопкой «Сохранить».", 12)));
        Refresh();
        return Ui.Split(sidebar, Ui.Layout(fields, body, actions), 245);
    }

    private Task SaveEntryAsync(LibraryEntry entry)
    {
        var index = _library.Entries.ToList().FindIndex(item => item.Id == entry.Id);
        var candidate = LibraryService.UpsertEntry(_library, entry);
        if (index >= 0)
        {
            var ordered = candidate.Entries.Where(item => item.Id != entry.Id).ToList();
            ordered.Insert(Math.Min(index, ordered.Count), entry);
            candidate = candidate with { Entries = ordered };
        }
        return CommitLibraryAsync(candidate);
    }
    private Task DeleteEntryAsync(string id) => CommitLibraryAsync(LibraryService.RemoveEntry(_library, id));
    private async Task MoveEntryAsync(string id, int direction)
    {
        var entries = _library.Entries.ToList();
        var from = entries.FindIndex(entry => entry.Id == id);
        if (from < 0) return;
        var to = from + direction;
        while (to >= 0 && to < entries.Count && entries[to].Kind != entries[from].Kind) to += direction;
        if (to < 0 || to >= entries.Count) return;
        (entries[from], entries[to]) = (entries[to], entries[from]);
        await CommitLibraryAsync(_library with { Entries = entries });
        SetFeedback("Порядок записей сохранён.");
    }

    private UIElement BuildComposerPage()
    {
        var recipes = Ui.Select(new[] { new PromptRecipe("", "Новый рецепт", []) }.Concat(_library.Recipes), displayMember: "Title");
        recipes.SelectedItem = recipes.Items.Cast<PromptRecipe>().FirstOrDefault(r => r.Id == _selectedRecipeId) ?? recipes.Items[0];
        var recipeTitle = Ui.Edit();
        var levelNames = new[] { "Быстро", "Стандартно", "Подробно", "Экспертно" };
        var level = Ui.Select(levelNames, "Стандартно");
        var include = new CheckBox { Content = "Добавить весь буфер контекста" };
        var context = Ui.Edit(multiline: true); context.MinHeight = 110; context.Height = 135;
        var preview = Ui.Edit(multiline: true, readOnly: true);
        var blockPanel = new StackPanel();
        var checks = new Dictionary<string, CheckBox>();
        foreach (var grouping in _library.Entries.Where(e => e.Kind == LibraryEntryKind.Block).GroupBy(e => e.BlockGroup))
        {
            blockPanel.Children.Add(Ui.Text(grouping.Key switch
            {
                PromptBlockGroup.Role => "Роль", PromptBlockGroup.Task => "Задача",
                PromptBlockGroup.OutputFormat => "Формат", PromptBlockGroup.Constraint => "Ограничения", _ => "Другие блоки"
            }, 12, true));
            foreach (var entry in grouping)
            {
                var check = new CheckBox { Content = Ui.Text(entry.Title, 13), Tag = entry.Id, ToolTip = entry.Text, Margin = new Thickness(0, 3, 0, 3) };
                checks[entry.Id] = check; blockPanel.Children.Add(check);
            }
        }
        IReadOnlyList<string> SelectedBlocks() => checks.Where(pair => pair.Value.IsChecked == true).Select(pair => pair.Key).ToList();
        void Update()
        {
            var composed = ComposeDraft(SelectedBlocks(), context.Text, (PromptIntelligence)Math.Max(0, level.SelectedIndex), include.IsChecked == true);
            preview.Text = composed.Text;
            if (composed.Warnings.Count > 0) SetFeedback(string.Join(" ", composed.Warnings));
        }
        void LoadRecipe()
        {
            if (recipes.SelectedItem is not PromptRecipe recipe) return;
            _selectedRecipeId = recipe.Id.Length == 0 ? null : recipe.Id;
            recipeTitle.Text = recipe.Id.Length == 0 ? "" : recipe.Title; context.Text = recipe.ExtraText;
            foreach (var pair in checks) pair.Value.IsChecked = recipe.BlockIds.Contains(pair.Key);
            Update();
        }
        foreach (var check in checks.Values) { check.Checked += (_, _) => Update(); check.Unchecked += (_, _) => Update(); }
        context.TextChanged += (_, _) => Update(); level.SelectionChanged += (_, _) => Update();
        include.Checked += (_, _) => Update(); include.Unchecked += (_, _) => Update(); recipes.SelectionChanged += (_, _) => LoadRecipe();
        var recipeActions = Ui.Row(
            Ui.Action("Сохранить рецепт", () => RunUi(async () =>
            {
                var recipe = new PromptRecipe(_selectedRecipeId ?? Guid.NewGuid().ToString("N"), recipeTitle.Text.Trim(), SelectedBlocks(), context.Text);
                await SaveRecipeAsync(recipe); _selectedRecipeId = recipe.Id; ShowSection("composer"); SetFeedback("Рецепт сохранён.");
            }), true),
            Ui.Action("Удалить", () => RunUi(async () =>
            {
                if (_selectedRecipeId is null) return;
                await CommitLibraryAsync(LibraryService.RemoveRecipe(_library, _selectedRecipeId));
                _selectedRecipeId = null; ShowSection("composer"); SetFeedback("Рецепт удалён.");
            })));
        var left = Ui.Layout(Ui.Stack(Ui.Field("Рецепт", recipes), Ui.Field("Название рецепта", recipeTitle)), Ui.Scroll(blockPanel),
            Ui.Stack(Ui.Field("Уровень подробности", level), recipeActions));
        var right = Ui.Layout(Ui.Stack(Ui.Field("Дополнительная задача и контекст", context), include, Ui.Text("Предпросмотр промпта", 14, true)), preview,
            Ui.Row(Ui.Action("Скопировать", () => RunUi(() => CopyAndReportAsync(preview.Text)), true),
                Ui.Action("Вставить", () => RunUi(() => PasteAndReportAsync(preview.Text))),
                Ui.Action("Ассистенту", () => SendToAssistant(preview.Text)),
                Ui.Action("Развернуть с AI…", () =>
                {
                    _assistantDraft = preview.Text;
                    _includeAppContext = false; _includeBuffer = false;
                    SendToAssistant("Преврати указанные блоки в готовый подробный промпт для AI-ассистента дизайнера. Сохрани роль, задачу, формат ответа и ограничения. Не выполняй саму задачу. Верни только готовый промпт без вступления.", true);
                    SetFeedback("Промпт подготовлен к расширению. Выберите провайдера и нажмите «Отправить».");
                }),
                Ui.Action("В буфер", () => RunUi(() => AddBufferAsync(preview.Text, recipeTitle.Text)))));
        LoadRecipe();
        return Ui.Split(left, right, 285);
    }

    private CompositionResult ComposeDraft(IReadOnlyList<string> blockIds, string context, PromptIntelligence level, bool includeBuffer)
        => PromptComposer.Compose(_library, new ComposerRequest(blockIds, context, level, includeBuffer));
    private Task SaveRecipeAsync(PromptRecipe recipe) => CommitLibraryAsync(LibraryService.UpsertRecipe(_library, recipe));

    private UIElement BuildBufferPage()
    {
        var list = new ListBox { SelectionMode = SelectionMode.Extended };
        foreach (var item in _library.Buffer)
            list.Items.Add(new ListBoxItem
            {
                Content = Ui.Stack(Ui.Text(item.SourceLabel ?? "Фрагмент", 13, true), Ui.Text(item.CreatedAt.ToLocalTime().ToString("dd.MM HH:mm") + " · " + item.Text.Length + " символов", 11)),
                Tag = item
            });
        var label = Ui.Edit();
        var input = Ui.Edit(multiline: true); input.Height = 145;
        string? editingId = null;
        var preview = Ui.Edit(multiline: true, readOnly: true);
        string SelectedText()
        {
            var selectedIds = list.SelectedItems.Cast<ListBoxItem>().Select(i => ((BufferEntry)i.Tag).Id).ToHashSet();
            return string.Join(Environment.NewLine + Environment.NewLine, _library.Buffer.Where(i => selectedIds.Contains(i.Id)).Select(i => i.Text));
        }
        list.SelectionChanged += (_, _) => preview.Text = SelectedText();
        var add = Ui.Action("Добавить фрагмент", () => RunUi(async () =>
        {
            if (editingId is null) await AddBufferAsync(input.Text, string.IsNullOrWhiteSpace(label.Text) ? null : label.Text.Trim());
            else await UpdateBufferAsync(editingId, input.Text, label.Text.Trim());
            ShowSection("buffer");
        }), true);
        var edit = Ui.Action("Редактировать", () =>
        {
            if (list.SelectedItems.Count != 1) { SetFeedback("Для редактирования выберите один фрагмент."); return; }
            var item = (BufferEntry)((ListBoxItem)list.SelectedItem).Tag;
            editingId = item.Id; input.Text = item.Text; label.Text = item.SourceLabel ?? "";
            add.Content = "Сохранить фрагмент"; input.Focus();
        });
        var capture = Ui.Action("Взять выделение", () => RunUi(async () =>
        {
            var result = await CaptureForUiAsync();
            if (result.Success) input.Text = result.Text; SetFeedback(result.Message);
        }));
        var remove = Ui.Action("Удалить выбранное", () => RunUi(async () =>
        {
            var next = _library;
            foreach (ListBoxItem selected in list.SelectedItems) next = LibraryService.RemoveBuffer(next, ((BufferEntry)selected.Tag).Id);
            await CommitLibraryAsync(next); ShowSection("buffer"); SetFeedback("Выбранные фрагменты удалены.");
        }));
        var clear = Ui.Action("Очистить буфер", () => RunUi(async () =>
        {
            await CommitLibraryAsync(LibraryService.ClearBuffer(_library)); ShowSection("buffer"); SetFeedback("Буфер очищен. Доступна отмена.");
        }));
        var left = Ui.Layout(Ui.Text($"{_library.Buffer.Count} фрагментов · Ctrl — выбрать несколько", 12), list, Ui.Row(edit, remove, clear));
        var right = Ui.Layout(Ui.Stack(Ui.Field("Название или источник", label), input, Ui.Row(add, capture), Ui.Text("Выбранный контекст", 14, true)), preview,
            Ui.Row(Ui.Action("Скопировать", () => RunUi(() => CopyAndReportAsync(preview.Text))),
                Ui.Action("Вставить", () => RunUi(() => PasteAndReportAsync(preview.Text))),
                Ui.Action("Ассистенту", () => SendToAssistant(preview.Text), true)));
        return Ui.Split(left, right, 245);
    }
    private Task UpdateBufferAsync(string id, string text, string? label)
        => CommitLibraryAsync(_library with { Buffer = _library.Buffer.Select(item => item.Id == id ? item with { Text = text, SourceLabel = label } : item).ToList() });
}
