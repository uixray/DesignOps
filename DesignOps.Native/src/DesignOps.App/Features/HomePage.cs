using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DesignOps.App.Features;

namespace DesignOps.App;

public partial class MainWindow
{
    private UIElement BuildHomePage()
    {
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 12, 0, 16) };
        foreach (var item in new[]
        {
            ("Привести текст в порядок", "Кавычки, пробелы, тире, регистр и оборачивание выделения.", "text"),
            ("Вставить нужный символ", "57 знаков: тире, кавычки, стрелки, валюты и типографические пробелы.", "symbols"),
            ("Использовать готовый текст", "Сниппеты для интерфейсов, передачи макетов и обратной связи.", "snippets"),
            ("Подготовить запрос к AI", "Промпты, роли, навыки и собственные записи с выбором провайдера.", "prompts"),
            ("Собрать инструкцию из блоков", "Роль + задача + формат + ограничения. Сохраните комбинацию как рецепт.", "composer"),
            ("Поработать с ассистентом", "Диалог, уточнения, контекст приложения и ваши фрагменты.", "assistant")
        })
        {
            var section = item.Item3;
            var content = Ui.Stack(Ui.Text(item.Item1, 18, true), Ui.Text(item.Item2, 14));
            var button = Ui.Action("", () => Navigate(section));
            button.Content = content; button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.MinHeight = 125; button.Margin = new Thickness(0, 0, 14, 14); button.Padding = new Thickness(18);
            grid.Children.Add(button);
        }
        return Ui.Scroll(Ui.Stack(
            Ui.Text("Что нужно сделать?", 26, true),
            Ui.Text("Выделите текст в рабочем приложении и вызовите DesignOps. Или начните с одного из инструментов ниже — локальные функции уже готовы к работе.", 15),
            grid,
            Ui.Text("Уже пользуетесь AHK-версией?", 20, true),
            Ui.Text("Перенесите свой data.json и settings.ini через предпросмотр импорта. Личные записи и ключи сохраняются в вашем профиле, отдельно от программы.", 14),
            Ui.Row(Ui.Action("Перенести мои данные", () => { _showProviders = false; _showTransfer = true; Navigate("settings"); }, true),
                Ui.Action("Горячие клавиши и модули", () => RunUi(async () => { var result = await Host.ShowRuntimeSettingsAsync(); SetFeedback(result.Message); }))),
            Ui.Text("Быстрый доступ", 18, true),
            Ui.Text("F19 — меню у курсора · F15 — AI-промпты · F16 — сниппеты · F17/F18 — роли и навыки · Ctrl+Alt+T — типографика выделения. Сочетания можно изменить в настройках.", 14)));
    }
}
