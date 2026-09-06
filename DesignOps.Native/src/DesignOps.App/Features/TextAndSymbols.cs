using System.Windows;
using System.Windows.Controls;
using DesignOps.App.Features;
using DesignOps.Core.Assistant;
using DesignOps.Core.Typography;

namespace DesignOps.App;

public partial class MainWindow
{
    private string _selectedSymbolId = "";
    private ListBox? _symbolList;

    private UIElement BuildTextPage()
    {
        _sourceEditor = Ui.Edit(_source, multiline: true);
        _resultEditor = Ui.Edit(_result, multiline: true, readOnly: true);
        _profileSelector = Ui.Select(new[] { "Русский", "English" }, _profile == TypographyProfile.English ? "English" : "Русский");
        _profileSelector.Width = 125; _profileSelector.Margin = new Thickness(0, 0, 12, 7);
        _profileSelector.SelectionChanged += (_, _) => { _profile = _profileSelector.SelectedIndex == 1 ? TypographyProfile.English : TypographyProfile.Russian; InvalidatePreview(); };
        _sourceEditor.TextChanged += (_, _) => { _source = _sourceEditor.Text; InvalidatePreview(); };
        var operations = new (string Label, TextTransformKind Kind)[]
        {
            ("ВЕРХНИЙ РЕГИСТР", TextTransformKind.Uppercase), ("нижний регистр", TextTransformKind.Lowercase),
            ("Каждое Слово", TextTransformKind.TitleCase), ("Цикл регистра", TextTransformKind.ToggleCase),
            ("Как в предложении", TextTransformKind.SentenceCase), ("Убрать отступы строк", TextTransformKind.TrimLines),
            ("Очистить пробелы", TextTransformKind.NormalizeSpaces)
        };
        var operation = Ui.Select(operations.Select(o => o.Label)); operation.Width = 180; operation.Margin = new Thickness(0, 0, 8, 7);
        var wrapOptions = new (string Label, WrapKind Kind)[]
        {
            ("«Кавычки»", WrapKind.RussianQuotes), ("“Quotes”", WrapKind.EnglishQuotes), ("(Скобки)", WrapKind.Parentheses),
            ("[Скобки]", WrapKind.SquareBrackets), ("{Скобки}", WrapKind.Braces), ("Код", WrapKind.InlineCode)
        };
        var wrap = Ui.Select(wrapOptions.Select(o => o.Label)); wrap.Width = 135; wrap.Margin = new Thickness(0, 0, 8, 7);
        var tools = Ui.Stack(
            Ui.Row(_profileSelector, Ui.Action("Типографика", Transform, true),
                Ui.Action("Взять выделение", () => RunUi(async () =>
                {
                    var captured = await CaptureForUiAsync();
                    if (captured.Success) SetSource(captured.Text); SetFeedback(captured.Message);
                })),
                Ui.Action("Пример", () => SetSource(ExampleText))),
            Ui.Row(operation, Ui.Action("Применить", () => TransformWith(operations[operation.SelectedIndex].Kind)),
                wrap, Ui.Action("Обернуть", () => WrapSource(wrapOptions[wrap.SelectedIndex].Kind))));
        _copyResultButton = Ui.Action("Скопировать", () => RunUi(() => CopyAndReportAsync(_result)), true);
        _copyResultButton.IsEnabled = _currentResult && (_host is not null || _clipboard is not null);
        var paste = Ui.Action("Вставить в приложение", () => RunUi(async () =>
        {
            if (!_currentResult) { SetFeedback("Сначала обработайте изменённый текст."); return; }
            await PasteAndReportAsync(_result);
        }));
        var left = Ui.Layout(Ui.Text("Исходный текст", 14, true), _sourceEditor,
            Ui.Row(Ui.Action("В буфер контекста", () => RunUi(() => AddBufferAsync(_source, "Редактор"))),
                Ui.Action("Ассистенту", () => SendToAssistant(_source))));
        var right = Ui.Layout(Ui.Text("Результат", 14, true), _resultEditor,
            Ui.Row(_copyResultButton, paste));
        return Ui.Layout(tools, Ui.Split(left, right, 0));
    }

    private void SetSource(string text)
    {
        _source = text;
        if (_sourceEditor is not null) _sourceEditor.Text = text;
        InvalidatePreview();
    }
    private void InvalidatePreview()
    {
        _currentResult = false;
        if (_copyResultButton is not null) _copyResultButton.IsEnabled = false;
    }
    private bool ValidateText()
    {
        if (string.IsNullOrWhiteSpace(_source)) { SetFeedback("Вставьте текст или возьмите выделение из приложения."); return false; }
        if (_source.Length > 200000) { SetFeedback("Обработайте текст частями до 200 000 символов. Исходник сохранён целиком."); return false; }
        return true;
    }
    private void SetResult(string text, string message)
    {
        _result = text; _currentResult = true;
        if (_resultEditor is not null) _resultEditor.Text = text;
        if (_copyResultButton is not null) _copyResultButton.IsEnabled = _host is not null || _clipboard is not null;
        SetFeedback(message);
    }
    private void Transform()
    {
        if (!ValidateText()) return;
        var result = _typography.Transform(_source, new TypographyOptions(_profile));
        SetResult(result.Text, result.Warnings.Count > 0 ? string.Join(" ", result.Warnings)
            : result.Changed ? "Типографика обновлена. Проверьте результат перед вставкой." : "Изменения не потребовались.");
    }
    private void TransformWith(TextTransformKind kind)
    {
        if (ValidateText()) SetResult(TextTools.Transform(_source, kind), "Преобразование выполнено.");
    }
    private void WrapSource(WrapKind kind)
    {
        if (!ValidateText()) return;
        var start = _sourceEditor?.SelectionStart ?? 0;
        var length = _sourceEditor?.SelectionLength ?? 0;
        if (length == 0) length = _source.Length;
        else start = Math.Clamp(start, 0, _source.Length);
        if ((_sourceEditor?.SelectionLength ?? 0) == 0) start = 0;
        var edit = TextTools.Wrap(_source, start, length, kind);
        SetResult(edit.Text, "Текст обёрнут. Проверьте результат перед вставкой.");
    }
    internal void LoadExampleAndTransform()
    {
        Navigate("text"); SetSource(ExampleText); Transform();
    }
    internal bool CheckPreviewTransitionsForSmoke()
    {
        var rendered = _currentResult && _copyResultButton?.IsEnabled == true;
        SetSource(_source + " "); var staleSource = !_currentResult && _copyResultButton?.IsEnabled == false;
        LoadExampleAndTransform(); SetProfile(TypographyProfile.English);
        var staleProfile = !_currentResult && _copyResultButton?.IsEnabled == false;
        Transform(); var english = _currentResult;
        SetProfile(TypographyProfile.Russian); Transform();
        return rendered && staleSource && staleProfile && english;
    }

    private UIElement BuildSymbolsPage()
    {
        var query = Ui.Edit();
        var categories = new[] { "Все категории" }.Concat(SymbolCatalog.All.Select(s => s.Category).Distinct()).ToArray();
        var category = Ui.Select(categories);
        _symbolList = new ListBox { DisplayMemberPath = "Name" };
        var details = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        void ShowSymbol()
        {
            if (_symbolList.SelectedItem is not SymbolItem symbol) return;
            _selectedSymbolId = symbol.Id;
            var shown = string.IsNullOrWhiteSpace(symbol.Symbol) ? "␠" : symbol.Symbol;
            details.Content = Ui.Stack(
                Ui.Text(shown, 72), Ui.Text(symbol.Name, 22, true),
                Ui.Text(symbol.Category + " · " + symbol.Unicode, 13),
                Ui.Text(string.IsNullOrWhiteSpace(symbol.Symbol) ? "Это специальный пробел. Значок ␠ используется только для отображения." : symbol.SuggestedHotkey is null ? "" : "Сочетание из AHK: " + symbol.SuggestedHotkey, 12),
                Ui.Row(Ui.Action("Скопировать символ", () => RunUi(() => CopyAndReportAsync(symbol.Symbol)), true),
                    Ui.Action("Вставить", () => RunUi(() => PasteAndReportAsync(symbol.Symbol)))),
                Ui.Action("Добавить в редактор", () => { SetSource(_source + symbol.Symbol); Navigate("text"); }));
        }
        void Filter()
        {
            var selected = category.SelectedItem as string;
            _symbolList.ItemsSource = SymbolCatalog.Search(query.Text).Where(s => selected == categories[0] || s.Category == selected).ToList();
            _symbolList.SelectedItem = _symbolList.Items.Cast<SymbolItem>().FirstOrDefault(s => s.Id == _selectedSymbolId)
                ?? _symbolList.Items.Cast<SymbolItem>().FirstOrDefault();
        }
        _symbolList.SelectionChanged += (_, _) => ShowSymbol();
        query.TextChanged += (_, _) => Filter(); category.SelectionChanged += (_, _) => Filter();
        Filter();
        return Ui.Split(Ui.Layout(Ui.Stack(Ui.Field("Найти символ", query), Ui.Field("Категория", category)), _symbolList), Ui.Scroll(details), 280);
    }
    private void SelectSymbol(string id)
    {
        _selectedSymbolId = id;
        if (_symbolList is not null) _symbolList.SelectedItem = _symbolList.Items.Cast<SymbolItem>().FirstOrDefault(s => s.Id == id);
    }
}
