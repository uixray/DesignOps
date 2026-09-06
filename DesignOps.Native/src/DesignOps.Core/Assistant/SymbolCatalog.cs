using System.Text;

namespace DesignOps.Core.Assistant;

public static class SymbolCatalog
{
    public static IReadOnlyList<SymbolItem> All { get; } = Create();
    public static IReadOnlyList<SymbolItem> Search(string query) => string.IsNullOrWhiteSpace(query) ? All
        : All.Where(x => $"{x.Id} {x.Name} {x.Category} {x.Unicode} {x.Symbol}".Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
    private static IReadOnlyList<SymbolItem> Create()
    {
        var result = new List<SymbolItem>();
        void Add(string id, string symbol, string name, string category, string? hotkey = null) => result.Add(new(id, symbol, name, category,
            string.Join(" ", symbol.EnumerateRunes().Select(r => $"U+{r.Value:X4}")), hotkey));
        Add("insert.ellipsis", "…", "Многоточие", "Пунктуация", "Alt+Period");
        Add("insert.guillemet-left", "«", "Открывающая кавычка-ёлочка", "Кавычки", "Alt+Comma");
        Add("insert.guillemet-right", "»", "Закрывающая кавычка-ёлочка", "Кавычки", "Alt+Slash");
        Add("insert.ruble", "₽", "Рубль", "Валюты", "Alt+R");
        Add("insert.en-dash", "–", "Среднее тире", "Пунктуация");
        Add("insert.math-minus", "−", "Математический минус", "Математика", "Alt+Shift+Minus");
        Add("insert.arrow-right", "→", "Стрелка вправо", "Стрелки", "Alt+Right");
        Add("insert.check", "✓", "Галочка", "Символы", "Alt+V");
        Add("insert.nbsp", "\u00a0", "Неразрывный пробел", "Пробелы");
        Add("insert.narrow-nbsp", "\u202f", "Узкий неразрывный пробел", "Пробелы");
        Add("insert.em-dash", "—", "Длинное тире", "Пунктуация", "Alt+Minus");
        Add("insert.thin-space", "\u2009", "Тонкий пробел", "Пробелы", "Ctrl+Alt+Space");
        Add("insert.stress", "\u0301", "Комбинируемый знак ударения", "Пунктуация");
        var groups = new (string Category, (string Symbol, string Name)[] Items)[]
        {
            ("Кавычки", [("„", "Нижняя двойная кавычка"), ("“", "Левая двойная кавычка"), ("”", "Правая двойная кавычка"), ("‘", "Левая одинарная кавычка"), ("’", "Правая одинарная кавычка / апостроф")]),
            ("Математика", [("×", "Умножение"), ("÷", "Деление"), ("±", "Плюс-минус"), ("≈", "Приблизительно равно"), ("≠", "Не равно"), ("≤", "Меньше или равно"), ("≥", "Больше или равно"), ("∞", "Бесконечность"), ("·", "Средняя точка"), ("²", "Квадрат"), ("³", "Куб"), ("½", "Одна вторая"), ("⅓", "Одна третья"), ("¼", "Одна четверть")]),
            ("Символы", [("№", "Номер"), ("°", "Градус"), ("‰", "Промилле"), ("©", "Авторское право"), ("®", "Зарегистрированный знак"), ("™", "Товарный знак"), ("§", "Параграф"), ("¶", "Знак абзаца"), ("•", "Маркер списка")]),
            ("Валюты", [("€", "Евро"), ("£", "Фунт"), ("$", "Доллар"), ("¢", "Цент"), ("¥", "Иена / юань")]),
            ("Стрелки", [("←", "Стрелка влево"), ("↑", "Стрелка вверх"), ("↓", "Стрелка вниз"), ("↔", "Стрелка в обе стороны"), ("↗", "Стрелка вправо вверх"), ("⇒", "Следование")]),
            ("Клавиши", [("⌃", "Control"), ("⌥", "Option / Alt"), ("⇧", "Shift"), ("⌘", "Command"), ("↵", "Enter")])
        };
        foreach (var group in groups) foreach (var item in group.Items)
            Add("insert.u" + string.Join("-", item.Symbol.EnumerateRunes().Select(r => r.Value.ToString("x4"))), item.Symbol, item.Name, group.Category);
        return result.AsReadOnly();
    }
}
