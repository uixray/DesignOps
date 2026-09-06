using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesignOps.App.Assistant;
using DesignOps.App.Features;

namespace DesignOps.App;

public partial class MainWindow
{
    private UIElement BuildAssistantPage()
    {
        var provider = Ui.Select(_providers, displayMember: "Name");
        provider.SelectedItem = _providers.FirstOrDefault(p => p.Id == _selectedProviderId) ?? _providers.FirstOrDefault();
        _selectedProviderId = (provider.SelectedItem as AssistantProviderSettings)?.Id ?? "";
        provider.MinWidth = 200; provider.Margin = new Thickness(0, 0, 10, 7);
        provider.SelectionChanged += (_, _) => { if (provider.SelectedItem is AssistantProviderSettings selected) _selectedProviderId = selected.Id; };
        var useApp = new CheckBox { Content = "Контекст приложения", IsChecked = _includeAppContext, Margin = new Thickness(0, 4, 14, 7) };
        var useBuffer = new CheckBox { Content = $"Буфер: {_library.Buffer.Count} фрагм.", IsChecked = _includeBuffer, Margin = new Thickness(0, 4, 14, 7) };
        useApp.Checked += (_, _) => _includeAppContext = true; useApp.Unchecked += (_, _) => _includeAppContext = false;
        useBuffer.Checked += (_, _) => _includeBuffer = true; useBuffer.Unchecked += (_, _) => _includeBuffer = false;
        var system = Ui.Edit(_assistantSystemPrompt, multiline: true); system.Height = 100;
        system.TextChanged += (_, _) => _assistantSystemPrompt = system.Text;
        var contextInfo = Ui.Text(_host is null ? "Выберите провайдер и задачу." : "Приложение: " + _host.ActiveApplicationName + ". Текст отправляется выбранному провайдеру только кнопкой «Отправить».", 12);
        var options = new Expander { Header = "Инструкция и контекст", Content = Ui.Stack(Ui.Field("Системная инструкция", system), Ui.Row(useApp, useBuffer), contextInfo), Margin = new Thickness(0, 0, 0, 12) };
        var history = Ui.Edit(RenderConversation(), multiline: true, readOnly: true);
        var input = Ui.Edit(_assistantDraft, multiline: true); input.Height = 105; input.Margin = new Thickness(0, 12, 0, 8);
        input.TextChanged += (_, _) => _assistantDraft = input.Text;
        var stop = Ui.Action("Остановить", () => _assistantCancellation?.Cancel());
        stop.IsEnabled = _assistantCancellation is not null;
        var send = Ui.Action("Отправить · Ctrl+Enter", () => RunUi(async () =>
        {
            stop.IsEnabled = true;
            try
            {
                await RunAssistantAsync(history, input);
            }
            finally { stop.IsEnabled = false; }
        }), true);
        input.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true; } };
        var top = Ui.Stack(Ui.Row(provider, Ui.Action("Профили AI", () => { _showProviders = true; Navigate("settings"); }),
            Ui.Action("Взять выделение", () => RunUi(async () =>
            {
                var captured = await CaptureForUiAsync();
                if (captured.Success) input.Text = captured.Text; SetFeedback(captured.Message);
            }))), options);
        var bottom = Ui.Stack(input,
            Ui.Row(send, stop, Ui.Action("Новый диалог", () =>
            {
                if (_assistantCancellation is not null) { SetFeedback("Сначала остановите текущий ответ."); return; }
                _conversation.Clear(); _assistantResponse = ""; history.Text = ""; SetFeedback("Открыт новый диалог.");
            }),
            Ui.Action("Копировать ответ", () => RunUi(() => CopyAndReportAsync(_assistantResponse))),
            Ui.Action("Вставить ответ", () => RunUi(() => PasteAndReportAsync(_assistantResponse))),
            Ui.Action("Ответ в буфер", () => RunUi(() => AddBufferAsync(_assistantResponse, "Ответ ассистента")))));
        if (_providers.Count == 0) SetFeedback("Добавьте профиль AI: endpoint, модель и ключ. Офлайн-инструменты уже доступны.");
        return Ui.Layout(top, history, bottom);
    }

    private string RenderConversation() => string.Join("\n\n", _conversation.Select(m => (m.Role == "user" ? "Вы" : "Ассистент") + "\n" + m.Content));
    private async Task RunAssistantAsync(TextBox history, TextBox input)
    {
        if (string.IsNullOrWhiteSpace(input.Text)) { SetFeedback("Напишите задачу для ассистента."); return; }
        var provider = _providers.FirstOrDefault(p => p.Id == _selectedProviderId);
        if (provider is null) { _showProviders = true; Navigate("settings"); SetFeedback("Добавьте и выберите профиль AI."); return; }
        var userText = input.Text;
        var systemPrompt = _assistantSystemPrompt;
        if (_includeBuffer && _library.Buffer.Count > 0)
            systemPrompt += "\n\nКонтекст пользователя:\n" + string.Join("\n\n", _library.Buffer.Select(item => item.Text));
        var requestMessages = _conversation.Concat(new[] { new AssistantMessage("user", userText) }).ToList();
        using var cancellation = new CancellationTokenSource();
        _assistantCancellation = cancellation;
        _assistantResponse = "";
        var prefix = RenderConversation();
        if (prefix.Length > 0) prefix += "\n\n";
        prefix += "Вы\n" + userText + "\n\nАссистент\n";
        history.Text = prefix;
        var responseFinished = false;
        var progress = new Progress<string>(delta =>
        {
            if (responseFinished || _assistantCancellation != cancellation) return;
            _assistantResponse += delta; history.Text = prefix + _assistantResponse; history.ScrollToEnd();
        });
        SetFeedback("Ассистент отвечает…");
        try
        {
            var response = await Host.RunAssistantAsync(new AssistantRequest(provider, requestMessages, systemPrompt, _includeAppContext), progress, cancellation.Token);
            responseFinished = true;
            if (!string.IsNullOrEmpty(response.Text)) _assistantResponse = response.Text;
            history.Text = prefix + _assistantResponse;
            if (response.Success)
            {
                _conversation.Add(new AssistantMessage("user", userText));
                _conversation.Add(new AssistantMessage("assistant", _assistantResponse));
                input.Text = "";
                SetFeedback(response.Message.Length > 0 ? response.Message : "Ответ готов.");
            }
            else SetFeedback(response.Message.Length > 0 ? response.Message : response.Cancelled ? "Ответ остановлен." : "Запрос не выполнен. Проверьте профиль AI.");
        }
        finally { responseFinished = true; _assistantCancellation = null; }
    }

    private bool _showProviders;
    private UIElement BuildProviderEditor()
    {
        var profiles = new ListBox { ItemsSource = _providers, DisplayMemberPath = "Name" };
        var name = Ui.Edit(); var endpoint = Ui.Edit(); var model = Ui.Edit();
        var protocol = Ui.Select(new[] { "OpenAiCompatible", "Yandex", "Anthropic" });
        var key = new PasswordBox();
        var temperature = Ui.Edit("0.4"); var maxTokens = Ui.Edit("2048");
        var active = new CheckBox { Content = "Использовать этот профиль по умолчанию", IsChecked = true };
        string currentId = Guid.NewGuid().ToString("N");
        void Fill(AssistantProviderSettings? settings)
        {
            currentId = settings?.Id ?? Guid.NewGuid().ToString("N");
            name.Text = settings?.Name ?? ""; endpoint.Text = settings?.Endpoint ?? ""; model.Text = settings?.Model ?? "";
            protocol.SelectedItem = settings?.Protocol ?? "OpenAiCompatible";
            temperature.Text = (settings?.Temperature ?? 0.4).ToString(CultureInfo.InvariantCulture);
            maxTokens.Text = (settings?.MaxTokens ?? 2048).ToString(CultureInfo.InvariantCulture);
            key.Clear(); active.IsChecked = settings?.IsActive ?? true;
        }
        AssistantProviderSettings Read()
        {
            if (string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(endpoint.Text) || string.IsNullOrWhiteSpace(model.Text))
                throw new ArgumentException("Укажите название, endpoint и модель.");
            if (!double.TryParse(temperature.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var temp) || temp < 0 || temp > 2)
                throw new ArgumentException("Температура должна быть числом от 0 до 2.");
            if (!int.TryParse(maxTokens.Text, out var tokens) || tokens < 1 || tokens > 32768)
                throw new ArgumentException("Лимит ответа должен быть от 1 до 32 768 токенов.");
            return new AssistantProviderSettings(currentId, name.Text.Trim(), protocol.SelectedItem?.ToString() ?? "OpenAiCompatible",
                endpoint.Text.Trim(), model.Text.Trim(), string.IsNullOrEmpty(key.Password) ? null : key.Password, temp, tokens, active.IsChecked == true);
        }
        profiles.SelectionChanged += (_, _) => Fill(profiles.SelectedItem as AssistantProviderSettings);
        profiles.SelectedItem = _providers.FirstOrDefault(p => p.Id == _selectedProviderId) ?? _providers.FirstOrDefault();
        if (profiles.SelectedItem is null) Fill(null);
        var form = Ui.Stack(
            Ui.Field("Название профиля", name), Ui.Field("Протокол", protocol),
            Ui.Field("Endpoint API", endpoint), Ui.Field("Модель", model),
            Ui.Field("API-ключ", key), Ui.Text("Пустое поле сохраняет прежний ключ. Новый ключ записывается только кнопкой «Сохранить».", 12),
            new Expander { Header = "Параметры ответа", Content = Ui.Stack(Ui.Field("Температура", temperature), Ui.Field("Максимум токенов ответа", maxTokens)), Margin = new Thickness(0, 6, 0, 10) },
            active,
            Ui.Row(Ui.Action("Сохранить профиль", () => RunUi(async () =>
            {
                var saved = Read(); var result = await Host.SaveProviderAsync(saved); SetFeedback(result.Message);
                if (result.Success)
                {
                    key.Clear(); _providers = await Host.LoadProvidersAsync(); _selectedProviderId = saved.Id;
                    profiles.ItemsSource = _providers; profiles.SelectedItem = _providers.FirstOrDefault(p => p.Id == saved.Id);
                }
            }), true),
            Ui.Action("Проверить соединение", () => RunUi(async () => { SetFeedback("Проверка провайдера…"); var result = await Host.CheckProviderAsync(Read()); SetFeedback(result.Message); }))),
            Ui.Row(Ui.Action("Удалить ключ", () => RunUi(async () => { var result = await Host.DeleteProviderKeyAsync(currentId); key.Clear(); SetFeedback(result.Message); })),
            Ui.Action("Удалить профиль", () => RunUi(async () =>
            {
                var result = await Host.DeleteProviderAsync(currentId); SetFeedback(result.Message);
                if (result.Success) { _providers = await Host.LoadProvidersAsync(); profiles.ItemsSource = _providers; Fill(null); }
            }))));
        var left = Ui.Layout(Ui.Action("Новый профиль", () => { profiles.SelectedItem = null; Fill(null); name.Focus(); }), profiles);
        return Ui.Split(left, Ui.Scroll(form), 220);
    }

    private string _voiceText = "";
    private UIElement BuildVoicePage()
    {
        var transcript = Ui.Edit(_voiceText, multiline: true);
        _voiceEditor = transcript;
        transcript.TextChanged += (_, _) => _voiceText = transcript.Text;
        var top = Ui.Stack(
            Ui.Text("Для облачной диктовки подключите SpeechKit, для диалога голосом — Yandex Realtime. Инструкция и голосовой модуль находятся в папке voice-sidecar рядом с приложением. Диктовка Windows доступна отдельной кнопкой.", 13),
            Ui.Row(Ui.Action("Настроить голос", () => RunUi(async () => { var result = await Host.ShowRuntimeSettingsAsync(); SetFeedback(result.Message); }))),
            Ui.Row(Ui.Action("Начать диктовку", () => RunVoiceAction(VoiceAction.StartDictation), true),
                Ui.Action("Завершить и получить текст", () => RunVoiceAction(VoiceAction.StopDictation)),
                Ui.Action("Отменить запись", () => RunVoiceAction(VoiceAction.CancelDictation))),
            Ui.Row(Ui.Action("Промежуточный текст", () => RunVoiceAction(VoiceAction.GetPartial)),
                Ui.Action("Голосовой ассистент: вкл./выкл.", () => RunVoiceAction(VoiceAction.ToggleAssistant)),
                Ui.Action("Статус", () => RunVoiceAction(VoiceAction.GetAssistantStatus)),
                Ui.Action("Проверить сервис", () => RunVoiceAction(VoiceAction.Health))),
            Ui.Row(Ui.Action("Системная диктовка Windows", () => RunVoiceAction(VoiceAction.OpenSystemDictation))),
            Ui.Text("Распознанный текст можно исправить перед использованием. Во время диктовки промежуточный текст обновляется автоматически.", 12));
        return Ui.Layout(top, transcript, Ui.Row(
            Ui.Action("Скопировать", () => RunUi(() => CopyAndReportAsync(transcript.Text)), true),
            Ui.Action("Вставить", () => RunUi(() => PasteAndReportAsync(transcript.Text))),
            Ui.Action("Ассистенту", () => SendToAssistant(transcript.Text)),
            Ui.Action("В буфер", () => RunUi(() => AddBufferAsync(transcript.Text, "Диктовка")))));
    }
}
