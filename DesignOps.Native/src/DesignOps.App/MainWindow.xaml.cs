using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesignOps.App.Assistant;
using DesignOps.App.Features;
using DesignOps.Core.Contracts;
using DesignOps.Core.Typography;
using DesignOps.Core.Assistant;
using DesignOps.Infrastructure.Library;
using DesignOps.Windows.Services;

namespace DesignOps.App;

public partial class MainWindow : Window
{
    internal const string ExampleText = "Мы \"делаем\" - интерфейсы...\n\nВ макете важны детали: кавычки, тире и пробелы.\nhttps://example.com/design?size=10&mode=preview";
    private readonly ITypographyService _typography;
    private readonly ITextCopyService? _clipboard;
    private readonly Action _openSettings;
    private IAssistantHost? _host;
    private JsonLibraryStore? _libraryStore;
    private AssistantLibrary _library = SeedLibrary.CreateDefault();
    private AssistantLibrary? _undoLibrary;
    private bool _libraryReadOnly;
    private bool _busy;
    private bool _ready;
    private bool _allowClose;
    private string _section = "text";
    private string _source = "";
    private string _result = "";
    private TypographyProfile _profile;
    private bool _currentResult;
    private TextBox? _sourceEditor;
    private TextBox? _resultEditor;
    private Button? _copyResultButton;
    private ComboBox? _profileSelector;
    private CancellationTokenSource? _assistantCancellation;
    private IReadOnlyList<AssistantProviderSettings> _providers = [];
    private IReadOnlyList<LauncherEntry> _launchers = [];
    private readonly List<AssistantMessage> _conversation = [];
    private string _assistantDraft = "";
    private string _assistantSystemPrompt = "Помогай дизайнеру выполнять рабочие задачи. Отвечай по-русски, конкретно и по существу.";
    private string _assistantResponse = "";
    private string _selectedProviderId = "";
    private bool _includeAppContext;
    private bool _includeBuffer;
    private string? _selectedLibraryId;
    private string? _selectedRecipeId;
    private readonly List<(string Id, string Title, string Description)> _sections =
    [
        ("home", "Рабочий стол", "Частые задачи дизайнера — выделение, текст, библиотеки и AI в одном месте."),
        ("assistant", "AI-ассистент", "Диалог, контекст и рабочие промпты. Отправка начинается по вашей команде."),
        ("text", "Текст", "Типографика, регистр и оборачивание — для выделения или текста в редакторе."),
        ("symbols", "Символы", "Знаки типографики, пробелы, стрелки и специальные символы."),
        ("snippets", "Сниппеты", "Повторяемые тексты: создавайте, редактируйте и используйте в приложениях."),
        ("prompts", "Промпты и роли", "Промпты, агенты, навыки и блоки для конструктора."),
        ("composer", "Конструктор", "Соберите инструкцию из роли, задачи, формата и ограничений."),
        ("buffer", "Буфер контекста", "Храните выбранные фрагменты и собирайте из них контекст."),
        ("launchers", "Ссылки и приложения", "Открывайте Figma-ссылки и свои приложения."),
        ("voice", "Голос", "Диктовка и голосовой ассистент с явным управлением записью."),
        ("settings", "Библиотеки и настройки", "Профили, горячие клавиши, перенос данных и импорт из AHK."),
        ("help", "Помощь", "Как быстрее работать с DesignOps и сообщить о проблеме.")
    ];

    public MainWindow(ITypographyService typography, ITextCopyService? clipboard, Action openSettings, TypographyProfile profile)
    {
        _typography = typography; _clipboard = clipboard; _openSettings = openSettings; _profile = profile;
        InitializeComponent();
        SearchBox.PreviewKeyDown += SearchResults_KeyDown;
        foreach (var item in _sections) NavigationList.Items.Add(new ListBoxItem { Content = item.Title, Tag = item.Id });
        _ready = true;
        ShowSection("text");
    }

    public async Task InitializeCommandCenterAsync(IAssistantHost host, string dataDirectory)
    {
        _host = host;
        _libraryStore = new JsonLibraryStore(Path.Combine(dataDirectory, "library.json"));
        var loaded = await _libraryStore.LoadAsync();
        _library = loaded.Library;
        _libraryReadOnly = loaded.Status == LibraryLoadStatus.UnsupportedSchema;
        _providers = await host.LoadProvidersAsync();
        _launchers = await host.LoadLaunchersAsync();
        _selectedProviderId = _providers.FirstOrDefault(p => p.IsActive)?.Id ?? _providers.FirstOrDefault()?.Id ?? "";
        ShowSection("home");
        if (_libraryReadOnly) SetFeedback("Библиотека создана более новой версией. Чтение доступно, изменения отключены.");
        else if (loaded.Status == LibraryLoadStatus.DefaultsInvalidFile) SetFeedback("Библиотека не прочитана. Загружены встроенные записи; проверьте данные перед сохранением.");
    }

    public TypographyProfile SelectedProfile => _profile;
    internal string PreviewText => _result;
    public void SetProfile(TypographyProfile profile)
    {
        if (_profile == profile) return;
        _profile = profile; InvalidatePreview();
        if (_profileSelector is not null) _profileSelector.SelectedIndex = profile == TypographyProfile.English ? 1 : 0;
    }
    public void SetRuntimeStatus(string shortcut, bool paused, bool hotkeyAvailable, string? notice)
    {
        ShortcutText.Text = paused ? "Горячие клавиши на паузе · Окно доступно из трея"
            : hotkeyAvailable ? $"{shortcut} — открыть DesignOps · Закрытие окна сворачивает приложение в трей"
            : "Горячая клавиша недоступна · Используйте значок в трее";
        AppNotice.Text = notice ?? "";
        AppNoticePanel.Visibility = string.IsNullOrWhiteSpace(notice) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowSection(string id)
    {
        _section = id;
        var section = _sections.First(item => item.Id == id);
        SectionTitle.Text = section.Title; SectionDescription.Text = section.Description;
        foreach (ListBoxItem item in NavigationList.Items)
            if ((string)item.Tag == id) { NavigationList.SelectedItem = item; break; }
        PageContent.Content = id switch
        {
            "home" => BuildHomePage(), "text" => BuildTextPage(), "symbols" => BuildSymbolsPage(),
            "snippets" => BuildLibraryPage(true), "prompts" => BuildLibraryPage(false),
            "composer" => BuildComposerPage(), "buffer" => BuildBufferPage(),
            "assistant" => BuildAssistantPage(), "voice" => BuildVoicePage(),
            "launchers" => BuildLaunchersPage(), "settings" => BuildSettingsPage(),
            _ => BuildHelpPage()
        };
    }
    private void Navigate(string id)
    {
        SearchBox.Text = "";
        ShowSection(id);
    }
    private void Navigation_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || NavigationList.SelectedItem is not ListBoxItem item || (string)item.Tag == _section) return;
        Navigate((string)item.Tag);
    }
    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        if (string.IsNullOrWhiteSpace(SearchBox.Text)) { ShowSection(_section); return; }
        var query = SearchBox.Text.Trim();
        var results = new List<(string Label, Action Action)>();
        foreach (var section in _sections.Where(s => Contains(s.Title + " " + s.Description, query)))
            results.Add((section.Title + "  /  раздел", () => Navigate(section.Id)));
        foreach (var symbol in SymbolCatalog.Search(query).Take(20))
            results.Add(($"{symbol.Symbol}  {symbol.Name}  /  символ", () => { Navigate("symbols"); SelectSymbol(symbol.Id); }));
        foreach (var entry in LibraryService.Search(_library, query).Take(30))
            results.Add(($"{entry.Title}  /  {KindLabel(entry.Kind)}", () => { _selectedLibraryId = entry.Id; Navigate(entry.Kind == LibraryEntryKind.Snippet ? "snippets" : "prompts"); }));
        foreach (var launcher in _launchers.Where(l => Contains(l.Title, query)))
            results.Add(($"{launcher.Title}  /  приложение", () => Navigate("launchers")));
        var list = new ListBox();
        foreach (var result in results)
        {
            var item = new ListBoxItem { Content = Ui.Text(result.Label), Tag = result.Action };
            item.MouseDoubleClick += (_, _) => result.Action();
            list.Items.Add(item);
        }
        list.KeyDown += (_, e2) => { if (e2.Key == Key.Enter && list.SelectedItem is ListBoxItem li && li.Tag is Action action) action(); };
        _searchResults = results.Select(r => r.Action).ToList();
        SectionTitle.Text = "Результаты поиска";
        SectionDescription.Text = $"{results.Count} совпадений · Выберите действие и нажмите Enter или откройте двойным щелчком.";
        PageContent.Content = results.Count == 0 ? Ui.Text("Совпадений нет. Попробуйте «тире», «сниппет», «контекст» или название инструмента.", 16) : list;
    }
    private List<Action> _searchResults = [];
    private void SearchResults_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Enter || string.IsNullOrWhiteSpace(SearchBox.Text)) return;
        e.Handled = true; _searchResults.FirstOrDefault()?.Invoke();
    }
    private static bool Contains(string value, string query) => value.Contains(query, StringComparison.OrdinalIgnoreCase);
    private static string KindLabel(LibraryEntryKind kind) => kind switch
    {
        LibraryEntryKind.Snippet => "Сниппет", LibraryEntryKind.Prompt => "Промпт", LibraryEntryKind.Agent => "Агент",
        LibraryEntryKind.Skill => "Навык", _ => "Блок"
    };
    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.Escape)
        {
            if (!string.IsNullOrEmpty(SearchBox.Text)) SearchBox.Text = "";
            else if (_assistantCancellation is not null) _assistantCancellation.Cancel();
            else Hide();
            e.Handled = true;
        }
    }
    private void Settings_Click(object sender, RoutedEventArgs e) => Navigate("settings");
    private void SetFeedback(string message) => FeedbackText.Text = message;
    private async void RunUi(Func<Task> action)
    {
        if (_busy) { SetFeedback("Дождитесь завершения текущего действия."); return; }
        _busy = true;
        try { await action(); }
        catch (OperationCanceledException) { SetFeedback("Действие отменено."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or System.Text.Json.JsonException or System.ComponentModel.Win32Exception)
        { SetFeedback(ex.Message); }
        finally { _busy = false; }
    }
    private Task<HostActionResult> CopyTextAsync(string text, CancellationToken ct = default) => _host is not null
        ? _host.CopyAsync(text, ct) : CopyFallbackAsync(text, ct);
    private async Task<HostActionResult> CopyFallbackAsync(string text, CancellationToken ct)
    {
        if (_clipboard is null) return new(false, "Копирование недоступно в этом режиме.");
        var result = await _clipboard.CopyAsync(text, ct);
        return result == CopyTextResult.Copied ? new(true, "Текст скопирован.")
            : new(false, result == CopyTextResult.Cancelled ? "Копирование отменено." : "Буфер обмена недоступен.", result == CopyTextResult.Cancelled);
    }
    private async Task CopyAndReportAsync(string text)
    {
        if (string.IsNullOrEmpty(text)) { SetFeedback("Сначала выберите или создайте текст."); return; }
        var result = await CopyTextAsync(text); SetFeedback(result.Message.Length > 0 ? result.Message : result.Success ? "Текст скопирован." : "Копирование не выполнено.");
    }
    private IAssistantHost Host => _host ?? throw new InvalidOperationException("В этом режиме внешние действия отключены.");
    private async Task PasteAndReportAsync(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        var result = await Host.PasteAsync(text); SetFeedback(result.Message);
    }
    private async Task CommitLibraryAsync(AssistantLibrary candidate)
    {
        if (_libraryReadOnly) throw new InvalidOperationException("Изменения отключены: библиотека создана более новой версией.");
        if (_libraryStore is null) throw new InvalidOperationException("Хранилище библиотеки не подключено.");
        await _libraryStore.SaveAsync(candidate);
        _undoLibrary = _library; _library = candidate;
        UndoLibraryButton.Visibility = Visibility.Visible;
    }
    private async void UndoLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_undoLibrary is null || _libraryStore is null || _busy) return;
        try
        {
            await _libraryStore.SaveAsync(_undoLibrary); _library = _undoLibrary; _undoLibrary = null;
            UndoLibraryButton.Visibility = Visibility.Collapsed; ShowSection(_section); SetFeedback("Изменение отменено.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { SetFeedback(ex.Message); }
    }
    private async Task AddBufferAsync(string text, string? label = null)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Добавьте текст перед сохранением в буфер.");
        await CommitLibraryAsync(LibraryService.AddBuffer(_library, text, label)); SetFeedback("Фрагмент добавлен в буфер контекста.");
    }
    private void SendToAssistant(string text, bool systemPrompt = false)
    {
        if (_assistantCancellation is not null) { SetFeedback("Сначала остановите текущий ответ."); return; }
        _conversation.Clear(); _assistantResponse = "";
        if (systemPrompt) _assistantSystemPrompt = text;
        else
        {
            _assistantSystemPrompt = "Помогай дизайнеру выполнять рабочие задачи. Отвечай по-русски, конкретно и по существу.";
            _assistantDraft = text;
        }
        Navigate("assistant");
    }
    internal void CloseForShutdown()
    {
        _assistantCancellation?.Cancel(); _allowClose = true; Close();
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }
}
