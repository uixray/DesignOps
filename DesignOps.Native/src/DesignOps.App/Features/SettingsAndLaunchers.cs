using System.IO;
using System.Windows;
using System.Windows.Controls;
using DesignOps.App.Assistant;
using DesignOps.App.Features;
using DesignOps.Core.Assistant;

namespace DesignOps.App;

public partial class MainWindow
{
    private UIElement BuildLaunchersPage()
    {
        var url = Ui.Edit();
        var converted = Ui.Edit(readOnly: true);
        void ConvertLink()
        {
            var source = url.Text.Trim();
            if (!Uri.TryCreate(source, UriKind.Absolute, out var parsed) || (parsed.Scheme != "https" && parsed.Scheme != "http" && parsed.Scheme != "figma"))
                throw new ArgumentException("Введите полную http-, https- или figma-ссылку.");
            converted.Text = (parsed.Host.Equals("figma.com", StringComparison.OrdinalIgnoreCase) || parsed.Host.EndsWith(".figma.com", StringComparison.OrdinalIgnoreCase))
                ? "figma://" + parsed.PathAndQuery.TrimStart('/') + parsed.Fragment : source;
            SetFeedback("Ссылка подготовлена. Выберите открытие или копирование.");
        }
        var linkSection = Ui.Stack(
            Ui.Field("Ссылка", url),
            Ui.Row(Ui.Action("Подготовить Figma-ссылку", () => RunUi(() => { ConvertLink(); return Task.CompletedTask; })),
                Ui.Action("Взять выделение", () => RunUi(async () =>
                {
                    var result = await CaptureForUiAsync();
                    if (result.Success) url.Text = result.Text; SetFeedback(result.Message);
                }))),
            Ui.Field("Ссылка для открытия", converted),
            Ui.Row(Ui.Action("Открыть ссылку", () => RunUi(async () =>
            {
                if (string.IsNullOrWhiteSpace(converted.Text)) ConvertLink();
                var result = await Host.OpenLinkAsync(converted.Text); SetFeedback(result.Message);
            }), true), Ui.Action("Скопировать ссылку", () => RunUi(() => CopyAndReportAsync(converted.Text)))));
        url.TextChanged += (_, _) => converted.Text = "";

        var list = new ListBox { ItemsSource = _launchers, DisplayMemberPath = "Title", Height = 135 };
        var title = Ui.Edit(); var target = Ui.Edit(); var arguments = Ui.Edit();
        var shortcut = Ui.Edit();
        string? id = null;
        void Fill(LauncherEntry? entry)
        {
            id = entry?.Id; title.Text = entry?.Title ?? ""; target.Text = entry?.Target ?? "";
            arguments.Text = entry?.Arguments ?? ""; shortcut.Text = entry?.Hotkey ?? "";
        }
        list.SelectionChanged += (_, _) => Fill(list.SelectedItem as LauncherEntry);
        var executableRow = Ui.Row(Ui.Action("Выбрать EXE…", () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Приложения Windows (*.exe)|*.exe", Title = "Выберите приложение" };
            if (dialog.ShowDialog(this) == true) target.Text = dialog.FileName;
        }), Ui.Action("Новая запись", () => { list.SelectedItem = null; Fill(null); title.Focus(); }));
        var appSection = Ui.Stack(
            Ui.Text("Мои приложения", 19, true), list, executableRow,
            Ui.Field("Название", title), Ui.Field("Путь к приложению или URI", target),
            Ui.Field("Аргументы", arguments),
            Ui.Field("Горячая клавиша", shortcut),
            Ui.Row(
                Ui.Action("Сохранить", () => RunUi(async () =>
                {
                    var entry = new LauncherEntry(id ?? Guid.NewGuid().ToString("N"), title.Text.Trim(), target.Text.Trim(), arguments.Text, shortcut.Text.Trim());
                    var result = await Host.SaveLauncherAsync(entry); SetFeedback(result.Message);
                    if (result.Success)
                    {
                        _launchers = await Host.LoadLaunchersAsync(); list.ItemsSource = _launchers;
                        list.SelectedItem = _launchers.FirstOrDefault(item => item.Id == entry.Id);
                    }
                }), true),
                Ui.Action("Запустить", () => RunUi(async () => { var result = await Host.LaunchAsync(target.Text.Trim(), arguments.Text); SetFeedback(result.Message); })),
                Ui.Action("Удалить", () => RunUi(async () =>
                {
                    if (id is null) return;
                    var result = await Host.DeleteLauncherAsync(id); SetFeedback(result.Message);
                    if (result.Success) { _launchers = await Host.LoadLaunchersAsync(); list.ItemsSource = _launchers; Fill(null); }
                }))),
            Ui.Action("Горячие клавиши и Figma-плагины", () => RunUi(async () => { var result = await Host.ShowRuntimeSettingsAsync(); SetFeedback(result.Message); })));
        return Ui.Split(Ui.Scroll(linkSection), Ui.Scroll(appSection), 350);
    }

    private bool _showTransfer;
    private UIElement BuildSettingsPage()
    {
        var tabs = new TabControl();
        var general = Ui.Scroll(Ui.Stack(
            Ui.Text("Настройте DesignOps под свой рабочий процесс", 20, true),
            Ui.Text("Основная клавиша, профиль типографики и дополнительные действия настраиваются отдельно от библиотек.", 14),
            Ui.Row(Ui.Action("Окно и типографика", _openSettings),
                Ui.Action("Горячие клавиши и приложения", () => RunUi(async () => { var result = await Host.ShowRuntimeSettingsAsync(); SetFeedback(result.Message); }), true)),
            Ui.Text("Локальные библиотеки", 18, true),
            Ui.Text($"{_library.Entries.Count} записей · {_library.Recipes.Count} рецептов · {_library.Buffer.Count} фрагментов контекста", 14),
            Ui.Text("Сниппеты, промпты, рецепты и буфер сохраняются на этом компьютере. Передавать их другому устройству можно через экспорт.", 14),
            Ui.Row(Ui.Action("Открыть сниппеты", () => Navigate("snippets")), Ui.Action("Открыть промпты", () => Navigate("prompts")))));
        tabs.Items.Add(new TabItem { Header = "Основное", Content = general, Padding = new Thickness(15, 8, 15, 8) });
        tabs.Items.Add(new TabItem { Header = "Профили AI", Content = BuildProviderEditor(), Padding = new Thickness(15, 8, 15, 8) });
        tabs.Items.Add(new TabItem { Header = "Импорт и экспорт", Content = BuildTransferPage(), Padding = new Thickness(15, 8, 15, 8) });
        tabs.SelectedIndex = _showTransfer ? 2 : _showProviders ? 1 : 0; _showProviders = false; _showTransfer = false;
        foreach (TabItem tab in tabs.Items)
            if (tab.Content is FrameworkElement content) content.Margin = new Thickness(12, 18, 12, 12);
        return tabs;
    }

    private UIElement BuildTransferPage()
    {
        var pathDisplay = Ui.Edit(readOnly: true);
        var preview = Ui.Edit(multiline: true, readOnly: true);
        string? json = null;
        string? settingsIniPath = null;
        LibraryImportResult? import = null;
        var apply = Ui.Action("Импортировать выбранные данные", () => RunUi(async () =>
        {
            if (settingsIniPath is not null)
            {
                var settingsResult = await Host.ImportLegacySettingsAsync(settingsIniPath);
                SetFeedback(settingsResult.Message);
                if (settingsResult.Success) { _providers = await Host.LoadProvidersAsync(); _launchers = await Host.LoadLaunchersAsync(); }
                return;
            }
            if (import is null || json is null) { SetFeedback("Сначала выберите и проверьте файл."); return; }
            await CommitLibraryAsync(import.Library);
            var extra = await Host.ImportLegacyExtrasAsync(json);
            _launchers = await Host.LoadLaunchersAsync();
            SetFeedback($"Библиотека импортирована: {import.Added} добавлено, {import.Skipped} пропущено. " + extra.Message);
            import = null;
        }), true);
        var choose = Ui.Action("Выбрать файл…", () => RunUi(async () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Импорт библиотеки или настроек AHK",
                Filter = "Данные DesignOps (*.json;*.ini)|*.json;*.ini|JSON (*.json)|*.json|Настройки AHK (*.ini)|*.ini"
            };
            if (dialog.ShowDialog(this) != true) return;
            json = null; import = null; settingsIniPath = null; pathDisplay.Text = dialog.FileName;
            if (new FileInfo(dialog.FileName).Length > 8 * 1024 * 1024) throw new ArgumentException("Выберите файл размером до 8 МБ.");
            if (Path.GetExtension(dialog.FileName).Equals(".ini", StringComparison.OrdinalIgnoreCase))
            {
                settingsIniPath = dialog.FileName;
                preview.Text = "Выбран файл настроек AHK.\n\nБудут импортированы поддерживаемые профили провайдеров и горячие клавиши. Ключи не отображаются в предпросмотре; защищённое сохранение выполняется при импорте.\n\nНажмите «Импортировать», чтобы применить эти данные.";
                return;
            }
            json = await File.ReadAllTextAsync(dialog.FileName);
            import = PreviewLibraryImport(json);
            var existingIds = _library.Entries.Select(entry => entry.Id).ToHashSet();
            var addedTitles = import.Library.Entries.Where(entry => !existingIds.Contains(entry.Id)).Select(entry => "• " + entry.Title);
            preview.Text = $"Будет добавлено: {import.Added}\nПропущено: {import.Skipped}\n\n"
                + string.Join("\n", addedTitles) + "\n\n" + string.Join("\n", import.Warnings)
                + "\n\nПриложения, Figma-плагины и правила контекста из AHK обрабатываются при импорте отдельно.";
        }));
        var export = Ui.Action("Экспортировать библиотеку…", () => RunUi(async () =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Экспорт локальной библиотеки", Filter = "JSON (*.json)|*.json",
                FileName = "designops-library.json", DefaultExt = ".json", AddExtension = true
            };
            if (dialog.ShowDialog(this) != true) return;
            await File.WriteAllTextAsync(dialog.FileName, LibraryTransfer.Export(_library));
            SetFeedback("Библиотека экспортирована. Файл содержит ваши промпты и фрагменты контекста; API-ключи в него не входят.");
        }));
        return Ui.Layout(Ui.Stack(
            Ui.Text("Перенос из AHK и резервная копия", 20, true),
            Ui.Text("Поддерживаются библиотека JSON, старый data.json и настройки settings.ini. Сначала проверьте предпросмотр, затем примените импорт.", 14),
            Ui.Row(choose, export), pathDisplay), preview, Ui.Row(apply));
    }
    private LibraryImportResult PreviewLibraryImport(string json) => LibraryTransfer.Import(json, _library);

    private UIElement BuildHelpPage() => Ui.Scroll(Ui.Stack(
        Ui.Text("Начните с задачи", 22, true),
        Ui.Text("Ctrl+K фокусирует поиск. Введите название инструмента, символа или записи библиотеки. Enter открывает первый результат. В списках поддерживаются стрелки и Enter.", 15),
        Ui.Text("Работа с выделением", 18, true),
        Ui.Text("Выделите текст в приложении и откройте DesignOps основной горячей клавишей. «Взять выделение» переносит его в редактор или запрос. «Вставить в приложение» возвращает результат в сохранённое окно; «Скопировать» оставляет выбор места вставки вам.", 15),
        Ui.Text("Библиотеки и контекст", 18, true),
        Ui.Text("Сохраните повторяемый текст в сниппетах. Роли, навыки и блоки находятся в промптах. Конструктор собирает их в рецепт. Буфер хранит отдельные фрагменты и позволяет выбрать несколько через Ctrl.", 15),
        Ui.Text("Ассистент", 18, true),
        Ui.Text("Добавьте профиль в настройках AI и проверьте соединение. Укажите задачу; при необходимости включите контекст приложения или буфер. Ctrl+Enter отправляет запрос, «Остановить» прекращает ожидание ответа. Без включённого контекста библиотека целиком не отправляется.", 15),
        Ui.Text("Голос", 18, true),
        Ui.Text("Запустите диктовку, произнесите текст и завершите запись. Результат можно исправить, скопировать или передать ассистенту. Проверка сервиса показывает фактическую доступность голосового backend.", 15),
        Ui.Row(Ui.Action("Проверить настройки", () => Navigate("settings"), true),
            Ui.Action("Сообщить о проблеме", () => RunUi(async () => { var result = await Host.OpenLinkAsync("https://github.com/uixray/DesignOps/issues"); SetFeedback(result.Message); }))),
        Ui.Text("В сообщении об ошибке укажите версию приложения, Windows и шаги. Используйте вымышленный текст; не прикладывайте клиентские данные и ключи.", 12)));
}
