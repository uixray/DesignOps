using System.IO;
using System.Security;
using System.Text.Json;
using DesignOps.App.Assistant;
using DesignOps.Core.AI;
using DesignOps.Windows.Services;

namespace DesignOps.App.Services;

public sealed record CommandBinding(string Id, string Title, string Gesture, bool Enabled = true);
public sealed record ContextRule(string ProcessName, string Instruction);
public sealed record PluginEntry(string Id, string Title, string Command, string Subcommand = "");
public sealed record RuntimePreferences
{
    public int SchemaVersion { get; init; } = 1;
    public IReadOnlyList<AiProfile> Providers { get; init; } = AiValidation.Defaults;
    public IReadOnlyList<LauncherEntry> Launchers { get; init; } =
    [
        new("figma", "Figma", "https://www.figma.com"),
        new("obsidian", "Obsidian", "obsidian://open"),
        new("eagle", "Eagle", "eagle://"),
        new("designops", "DesignOps · GitHub", "https://github.com/uixray/DesignOps")
    ];
    public IReadOnlyList<ContextRule> ContextRules { get; init; } =
    [
        new("Figma", "Контекст: проектирование интерфейса. Пиши ясно и кратко, используй sentence case."),
        new("Code", "Контекст: редактор кода. Сохраняй имена переменных и синтаксис."),
        new("Obsidian", "Контекст: база знаний. Используй Markdown и понятную структуру."),
        new("Telegram", "Контекст: переписка. Сохраняй естественный тон."),
        new("chrome", "Контекст: работа в браузере. Учитывай задачу из запроса."),
        new("msedge", "Контекст: работа в браузере. Учитывай задачу из запроса."),
        new("Photoshop", "Контекст: работа с изображением. Давай конкретные рекомендации дизайнеру."),
        new("Illustrator", "Контекст: векторная графика. Учитывай масштабирование и экспорт."),
        new("POWERPNT", "Контекст: презентация. Помоги с иерархией и краткими тезисами.")
    ];
    public IReadOnlyList<PluginEntry> Plugins { get; init; } = [new("unsplash", "Unsplash", "Unsplash", "Insert Random")];
    public IReadOnlyList<CommandBinding> Bindings { get; init; } = DefaultBindings;
    public bool LegacyHotkeysEnabled { get; init; } = true;
    public bool SymbolHotkeysEnabled { get; init; }
    public bool AiEnabled { get; init; } = true;
    public bool VoiceEnabled { get; init; } = true;
    public bool PushToTalkEnabled { get; init; }
    public bool SoundsEnabled { get; init; }
    public bool AutostartEnabled { get; init; }
    public string DeniedProcesses { get; init; } = "KeePass;KeePassXC;1Password;Bitwarden";
    public string VoiceBackendUrl { get; init; } = "http://127.0.0.1:8765";
    public string VoicePythonPath { get; init; } = "";
    public string VoiceBackendPath { get; init; } = "";
    public static IReadOnlyList<CommandBinding> DefaultBindings =>
    [
        new("quick", "Быстрое меню у курсора", "F19"),
        new("ai", "AI-промпты", "F15"), new("snippets", "Сниппеты", "F16"),
        new("agents", "Агенты", "F17"), new("skills", "Навыки", "F18"),
        new("buffer-save", "Выделение в буфер контекста", "Ctrl+F19"), new("buffer", "Буфер контекста", "Shift+F19"),
        new("case", "Регистр выделения", "Ctrl+Alt+N"), new("typography", "Типографика выделения", "Ctrl+Alt+T"),
        new("translate", "Перевести выделение", "Ctrl+Alt+L"),
        new("figma", "Открыть выделенную ссылку Figma", "Win+F"), new("plugins", "Плагины Figma", "Alt+P"),
        new("voice", "Голосовой ассистент", "Ctrl+Alt+A"), new("dictation", "Диктовка: начать / закончить", "Ctrl+Alt+D"),
        new("mode", "Design Mode: включить / приостановить", "Ctrl+CapsLock")
    ];
}

public static class LegacyHotkeyBindings
{
    private static readonly IReadOnlyDictionary<string, string> KeysByCommand = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["figma"] = "KeyDeepLink", ["ai"] = "KeyAIMenu", ["snippets"] = "KeySnippetMenu",
        ["case"] = "KeyCaseSwitch", ["plugins"] = "KeyPluginMenu", ["agents"] = "KeyAgentMenu",
        ["skills"] = "KeySkillMenu", ["buffer-save"] = "KeyPromptBufferSave", ["buffer"] = "KeyPromptBufferMenu"
    };

    public static CommandBinding[] Import(IReadOnlyList<CommandBinding> current, IReadOnlyDictionary<string, string> hotkeys) =>
        current.Select(binding => KeysByCommand.TryGetValue(binding.Id, out var key)
            && hotkeys.TryGetValue(key, out var gesture) && GestureParser.TryParse(gesture, out _)
                ? binding with { Gesture = gesture }
                : binding).ToArray();
}

public sealed class RuntimePreferencesStore(string path)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string? Notice { get; private set; }
    public bool ReadOnly { get; private set; }
    public async Task<RuntimePreferences> LoadAsync(CancellationToken ct = default)
    {
        try
        {
            if (new FileInfo(path).Length > 4_000_000) throw new InvalidDataException();
            var data = JsonSerializer.Deserialize<RuntimePreferences>(await File.ReadAllTextAsync(path, ct), Json) ?? throw new InvalidDataException();
            if (data.SchemaVersion != 1) { ReadOnly = true; Notice = "Настройки ассистента созданы другой версией. Сохранение отключено."; return new(); }
            Validate(data);
            return data;
        }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or SecurityException)
        { ReadOnly = true; Notice = "Настройки ассистента недоступны или повреждены. Исходный файл не изменён; сохранение отключено."; return new(); }
    }
    public async Task SaveAsync(RuntimePreferences value, CancellationToken ct = default)
    {
        if (ReadOnly) throw new InvalidOperationException(Notice);
        Validate(value);
        if (File.Exists(path))
        {
            using var current = JsonDocument.Parse(await File.ReadAllTextAsync(path, ct));
            if (!current.RootElement.TryGetProperty(nameof(RuntimePreferences.SchemaVersion), out var version) || version.GetInt32() != 1)
                throw new InvalidOperationException("Настройки изменены другой версией; сохранение отменено.");
        }
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".assistant-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(value, Json), ct);
            if (File.Exists(path)) File.Copy(path, path + ".bak", true);
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private static void Validate(RuntimePreferences? data)
    {
        if (data is null || data.SchemaVersion != 1 || data.Providers is null || data.Launchers is null || data.ContextRules is null || data.Bindings is null || data.Plugins is null
            || data.Providers.Count > 100 || data.Launchers.Count > 200 || data.Bindings.Count > 100 || data.ContextRules.Count > 200 || data.Plugins.Count > 200)
            throw new ArgumentException("Некорректные настройки ассистента.");
        if (data.DeniedProcesses is null || data.VoiceBackendUrl is null || data.VoicePythonPath is null || data.VoiceBackendPath is null
            || data.Launchers.Any(p => p is null || string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.Title)
                || p.Target is null || p.Arguments is null || p.Hotkey is null)
            || data.ContextRules.Any(p => p is null || p.ProcessName is null || p.Instruction is null)
            || data.Bindings.Any(p => p is null || string.IsNullOrWhiteSpace(p.Id) || p.Title is null || p.Gesture is null)
            || data.Plugins.Any(p => p is null || string.IsNullOrWhiteSpace(p.Id) || p.Title is null || p.Command is null || p.Subcommand is null))
            throw new ArgumentException("Настройки ассистента содержат незаполненные записи.");
        foreach (var provider in data.Providers) if (AiValidation.Validate(provider, false) is { } invalid) throw new ArgumentException(invalid);
        if (data.Providers.Select(p => p.Id).Distinct().Count() != data.Providers.Count
            || data.Launchers.Select(p => p.Id).Distinct().Count() != data.Launchers.Count
            || data.Bindings.Select(p => p.Id).Distinct().Count() != data.Bindings.Count
            || data.Plugins.Select(p => p.Id).Distinct().Count() != data.Plugins.Count)
            throw new ArgumentException("Идентификаторы записей должны быть уникальны.");
    }
}
