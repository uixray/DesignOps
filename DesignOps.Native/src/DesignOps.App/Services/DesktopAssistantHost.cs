using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using DesignOps.App.Assistant;
using DesignOps.Core.AI;
using DesignOps.Infrastructure.AI;
using DesignOps.Windows.Services;

namespace DesignOps.App.Services;

public sealed class DesktopAssistantHost : IAssistantHost, IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly RuntimePreferencesStore _store;
    private readonly WindowsSecretStore _secrets;
    private readonly SelectionBridge _selection;
    private readonly ClipboardWriter _copy;
    private readonly HttpClient _http;
    private readonly AiClient _ai;
    private readonly VoiceBridge _voice;
    private readonly Action _showRuntimeSettings;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private string? _preferencesNotificationNotice;
    public RuntimePreferences Preferences { get; private set; }
    public string? PreferencesNotice => _store.Notice ?? _preferencesNotificationNotice;
    public string ActiveApplicationName => _selection.TargetProcessName;
    public string ApplicationContextInstruction => TargetDenied ? "" : Preferences.ContextRules.FirstOrDefault(r =>
        string.Equals(Path.GetFileNameWithoutExtension(r.ProcessName), ActiveApplicationName, StringComparison.OrdinalIgnoreCase))?.Instruction ?? "";
    public event Action? PreferencesChanged;
    public SelectionBridge Selection => _selection;

    public DesktopAssistantHost(Dispatcher dispatcher, string dataDirectory, RuntimePreferencesStore store,
        RuntimePreferences preferences, Action showRuntimeSettings)
    {
        _dispatcher = dispatcher;
        _store = store;
        Preferences = preferences;
        _secrets = new WindowsSecretStore(Path.Combine(dataDirectory, "credentials.dpapi.json"));
        _selection = new SelectionBridge(dispatcher);
        _copy = new ClipboardWriter(dispatcher);
        _http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(10) }) { Timeout = Timeout.InfiniteTimeSpan };
        _ai = new AiClient(_http);
        _voice = new VoiceBridge(() => Preferences);
        _showRuntimeSettings = showRuntimeSettings;
    }

    public void RememberTarget() => _selection.RememberTarget();
    public bool TargetDenied => Preferences.DeniedProcesses.Split([';', ',', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Any(p => string.Equals(Path.GetFileNameWithoutExtension(p), ActiveApplicationName, StringComparison.OrdinalIgnoreCase));

    public async Task<HostTextResult> CaptureSelectionAsync(CancellationToken cancellationToken = default)
    {
        if (TargetDenied) return new(false, Message: "Это приложение исключено из работы с выделением в настройках.");
        try
        {
            var result = await _selection.CaptureAsync(cancellationToken);
            return new(result.Success, result.Text, result.Message, cancellationToken.IsCancellationRequested);
        }
        catch (Exception ex) when (IsLocalFailure(ex)) { return new(false, Message: "Не удалось завершить захват и восстановление буфера. Проверьте буфер перед следующей командой."); }
    }
    public async Task<HostActionResult> CopyAsync(string text, CancellationToken cancellationToken = default)
    {
        var result = await _copy.CopyAsync(text, cancellationToken);
        return new(result == CopyTextResult.Copied, result switch
        { CopyTextResult.Copied => "Скопировано.", CopyTextResult.Cancelled => "Копирование отменено.", _ => "Буфер обмена недоступен. Повторите копирование." }, result == CopyTextResult.Cancelled);
    }
    public async Task<HostActionResult> PasteAsync(string text, CancellationToken cancellationToken = default)
    {
        if (TargetDenied) return new(false, "Это приложение исключено из работы с выделением в настройках.");
        try
        {
            var result = await _selection.PasteAsync(text, cancellationToken);
            return new(result.Success, result.Message, cancellationToken.IsCancellationRequested);
        }
        catch (Exception ex) when (IsLocalFailure(ex)) { return new(false, "Не удалось завершить вставку и восстановление буфера. Проверьте исходное приложение и буфер."); }
    }

    public async Task<AssistantResponse> RunAssistantAsync(AssistantRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!Preferences.AiEnabled) return new(false, Message: "AI-модуль отключён. Включите его в настройках модулей.");
        try
        {
            var profile = FromUi(request.Provider);
            var key = request.Provider.ApiKey;
            if (string.IsNullOrEmpty(key)) key = await _secrets.ReadAsync(SecretScope(profile), cancellationToken);
            var system = request.SystemPrompt;
            if (request.IncludeApplicationContext && !TargetDenied)
            {
                var rule = Preferences.ContextRules.FirstOrDefault(r => string.Equals(Path.GetFileNameWithoutExtension(r.ProcessName), ActiveApplicationName, StringComparison.OrdinalIgnoreCase));
                if (rule is not null) system += "\n\n" + rule.Instruction;
            }
            var result = await _ai.CompleteAsync(new(profile, request.Messages.Select(m => new AiMessage(m.Role, m.Content)).ToArray(), system), key, progress, cancellationToken);
            return new(result.Success, result.Text, result.Message, result.Cancelled);
        }
        catch (Exception ex) when (IsLocalFailure(ex)) { return new(false, Message: "Не удалось прочитать профиль или ключ. Сохраните настройки провайдера заново."); }
    }

    public async Task<HostActionResult> CheckProviderAsync(AssistantProviderSettings provider, CancellationToken cancellationToken = default)
    {
        // This explicit button performs one small real request, not a misleading unauthenticated ping.
        var result = await RunAssistantAsync(new(provider, [new("user", "Reply OK.")], "Reply with OK only."), cancellationToken: cancellationToken);
        return new(result.Success, result.Success ? "Провайдер вернул текстовый ответ. Подключение работает." : result.Message, result.Cancelled);
    }

    public Task<IReadOnlyList<AssistantProviderSettings>> LoadProvidersAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AssistantProviderSettings>>(Preferences.Providers.Select(ToUi).ToArray());

    public async Task<HostActionResult> SaveProviderAsync(AssistantProviderSettings provider, CancellationToken cancellationToken = default)
    {
        try
        {
            var profile = FromUi(provider);
            if (AiValidation.Validate(profile, false) is { } invalid) return new(false, invalid);
            await _saveGate.WaitAsync(cancellationToken);
            try
            {
                var profiles = Preferences.Providers.Where(p => p.Id != profile.Id).Select(p => profile.IsActive ? p with { IsActive = false } : p).Append(profile).ToArray();
                if (!profiles.Any(p => p.IsActive)) profiles[0] = profiles[0] with { IsActive = true };
                var secretChanges = string.IsNullOrWhiteSpace(provider.ApiKey) ? Array.Empty<(string Scope, string Value)>() : new[] { (SecretScope(profile), provider.ApiKey!) };
                await ChangeSecretsAndCommitAsync(secretChanges, () => SaveUnlockedAsync(Preferences with { Providers = profiles }, cancellationToken), cancellationToken);
                return new(true, await NotifyPreferencesChangedAsync("Профиль сохранён. Ключ защищён Windows и не входит в экспорт библиотек."));
            }
            finally { _saveGate.Release(); }
        }
        catch (OperationCanceledException) { return new(false, "Сохранение отменено.", true); }
        catch (Exception ex) when (IsLocalFailure(ex)) { return new(false, "Не удалось сохранить профиль. Проверьте endpoint и доступ к папке настроек."); }
    }
    public async Task<HostActionResult> DeleteProviderAsync(string providerId, CancellationToken cancellationToken = default)
    {
        return await ChangeAsync(async () =>
        {
            var profiles = Preferences.Providers.Where(p => p.Id != providerId).ToArray();
            if (profiles.Length > 0 && !profiles.Any(p => p.IsActive)) profiles[0] = profiles[0] with { IsActive = true };
            await Task.CompletedTask;
            return Preferences with { Providers = profiles };
        }, "Профиль удалён.", cancellationToken,
            Preferences.Providers.Where(p => p.Id == providerId).Select(p => (SecretScope(p), "")).ToArray());
    }
    public async Task<HostActionResult> DeleteProviderKeyAsync(string providerId, CancellationToken cancellationToken = default)
    {
        try
        {
            var profile = Preferences.Providers.FirstOrDefault(p => p.Id == providerId);
            if (profile is not null) await _secrets.SaveAsync(SecretScope(profile), "", cancellationToken);
            return new(true, "Сохранённый ключ удалён.");
        }
        catch (Exception ex) when (IsLocalFailure(ex)) { return new(false, "Не удалось удалить ключ."); }
    }

    public async Task<HostTextResult> VoiceAsync(VoiceRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Action == VoiceAction.OpenSystemDictation)
        {
            var opened = await _selection.OpenSystemDictationAsync(cancellationToken);
            return new(opened.Success, Message: opened.Message);
        }
        return Preferences.VoiceEnabled || request.Action is VoiceAction.StopDictation or VoiceAction.CancelDictation or VoiceAction.GetPartial or VoiceAction.GetAssistantStatus
            ? await _voice.ExecuteAsync(request, cancellationToken) : new(false, Message: "Голосовой модуль отключён в настройках.");
    }

    public Task<HostActionResult> StopVoiceAsync(CancellationToken cancellationToken = default) => _voice.CancelOwnedSessionsAsync(cancellationToken);

    public Task<HostActionResult> OpenLinkAsync(string uri, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = DesktopActions.OpenLink(uri);
        return Task.FromResult(new HostActionResult(result.Success, result.Message));
    }
    public Task<HostActionResult> LaunchAsync(string path, string arguments = "", CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "figma" or "obsidian" or "eagle"
            ? DesktopActions.OpenLink(path) : DesktopActions.Launch(path, arguments);
        return Task.FromResult(new HostActionResult(result.Success, result.Message));
    }
    public Task<IReadOnlyList<LauncherEntry>> LoadLaunchersAsync(CancellationToken cancellationToken = default) => Task.FromResult(Preferences.Launchers);
    public Task<HostActionResult> SaveLauncherAsync(LauncherEntry launcher, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(launcher.Id) || string.IsNullOrWhiteSpace(launcher.Title) || string.IsNullOrWhiteSpace(launcher.Target))
            return Task.FromResult(new HostActionResult(false, "Заполните название и путь приложения или ссылку."));
        return ChangeAsync(() => Task.FromResult(Preferences with { Launchers = Preferences.Launchers.Where(x => x.Id != launcher.Id).Append(launcher).ToArray() }), "Приложение сохранено.", cancellationToken);
    }
    public Task<HostActionResult> DeleteLauncherAsync(string launcherId, CancellationToken cancellationToken = default) =>
        ChangeAsync(() => Task.FromResult(Preferences with { Launchers = Preferences.Launchers.Where(x => x.Id != launcherId).ToArray() }), "Запись приложения удалена.", cancellationToken);

    public Task<HostActionResult> SavePreferencesAsync(RuntimePreferences preferences, CancellationToken ct = default) =>
        ChangeAsync(() => Task.FromResult(preferences), "Настройки сохранены.", ct);

    public Task<HostActionResult> ShowRuntimeSettingsAsync(CancellationToken cancellationToken = default)
    { _showRuntimeSettings(); return Task.FromResult(new HostActionResult(true)); }

    public async Task<HostActionResult> ImportLegacySettingsAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            if (new FileInfo(path).Length > 2_000_000) return new(false, "Файл INI превышает допустимый размер.");
            var sections = LegacyIni.Parse(await File.ReadAllTextAsync(path, cancellationToken));
            var skipped = 0;
            var importedProfiles = new List<(AiProfile Profile, string Key)>();
            var active = sections.TryGetValue("AI_General", out var general) ? general.GetValueOrDefault("ActiveProvider") : "";
            foreach (var section in sections.Where(s => s.Key.StartsWith("AI_", StringComparison.OrdinalIgnoreCase) && !s.Key.Equals("AI_General", StringComparison.OrdinalIgnoreCase)))
            {
                var name = section.Key[3..];
                var values = section.Value;
                var endpoint = values.GetValueOrDefault("BaseURL", "");
                var protocol = endpoint.Contains("foundationModels", StringComparison.OrdinalIgnoreCase) ? AiProtocol.Yandex
                    : endpoint.Contains("anthropic.com", StringComparison.OrdinalIgnoreCase) ? AiProtocol.Anthropic : AiProtocol.OpenAiCompatible;
                var temperature = double.TryParse(values.GetValueOrDefault("Temperature"), NumberStyles.Float, CultureInfo.InvariantCulture, out var t) ? t : 0.4;
                var profile = new AiProfile(StableId("legacy-provider", name), name, protocol, endpoint, values.GetValueOrDefault("Model", ""), temperature, 2048, name == active);
                if (AiValidation.Validate(profile, false) is not null || Preferences.Providers.Any(p => p.Id == profile.Id)) { skipped++; continue; }
                importedProfiles.Add((profile, LegacyIni.DecodeLegacyKey(values.GetValueOrDefault("API_Key", ""))));
            }
            return await ChangeAsync(async () =>
            {
                await Task.CompletedTask;
                var providers = Preferences.Providers.Select(p => importedProfiles.Any(x => x.Profile.IsActive) ? p with { IsActive = false } : p).Concat(importedProfiles.Select(x => x.Profile)).ToArray();
                var bindings = Preferences.Bindings.ToArray();
                if (sections.TryGetValue("Hotkeys", out var hotkeys))
                {
                    bindings = LegacyHotkeyBindings.Import(bindings, hotkeys);
                }
                return Preferences with { Providers = providers, Bindings = bindings };
            }, $"Импортировано профилей: {importedProfiles.Count}; пропущено: {skipped}. Ключи защищены Windows; исходный INI сохранён.", cancellationToken,
                importedProfiles.Where(p => p.Key.Length > 0).Select(p => (SecretScope(p.Profile), p.Key)).ToArray());
        }
        catch (Exception ex) when (IsLocalFailure(ex)) { return new(false, "Не удалось импортировать INI. Проверьте выбранный файл и доступ к настройкам."); }
    }

    public async Task<HostActionResult> ImportLegacyExtrasAsync(string json, CancellationToken cancellationToken = default)
    {
        try
        {
            if (json.Length > 4_000_000) return new(false, "Импортируемый файл слишком большой.");
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var launchers = Preferences.Launchers.ToList(); var plugins = Preferences.Plugins.ToList(); var contexts = Preferences.ContextRules.ToList();
            var imported = 0;
            if (root.TryGetProperty("applications", out var apps) && apps.ValueKind == JsonValueKind.Object)
                foreach (var entry in apps.EnumerateObject())
                {
                    var id = StableId("legacy-app", entry.Name);
                    if (entry.Value.ValueKind != JsonValueKind.Object || launchers.Any(x => x.Id == id)) continue;
                    var target = StringValue(entry.Value, "path");
                    if (target.Length == 0) continue;
                    launchers.Add(new(id, entry.Name, target, "", StringValue(entry.Value, "key"))); imported++;
                }
            if (root.TryGetProperty("plugins", out var legacyPlugins) && legacyPlugins.ValueKind == JsonValueKind.Object)
                foreach (var entry in legacyPlugins.EnumerateObject())
                {
                    var id = StableId("legacy-plugin", entry.Name);
                    if (entry.Value.ValueKind != JsonValueKind.Object || plugins.Any(x => x.Id == id)) continue;
                    var command = StringValue(entry.Value, "cmd");
                    if (command.Length == 0) continue;
                    plugins.Add(new(id, entry.Name, command, StringValue(entry.Value, "sub"))); imported++;
                }
            if (root.TryGetProperty("context_rules", out var rules) && rules.ValueKind == JsonValueKind.Object)
                foreach (var entry in rules.EnumerateObject())
                {
                    if (entry.Value.ValueKind != JsonValueKind.String) continue;
                    var name = Path.GetFileNameWithoutExtension(entry.Name);
                    contexts.RemoveAll(x => string.Equals(Path.GetFileNameWithoutExtension(x.ProcessName), name, StringComparison.OrdinalIgnoreCase));
                    contexts.Add(new(name, entry.Value.GetString()!)); imported++;
                }
            if (imported == 0) return new(true, "Дополнительных настроек AHK для импорта нет.");
            return await SavePreferencesAsync(Preferences with { Launchers = launchers, Plugins = plugins, ContextRules = contexts }, cancellationToken)
                is { Success: true } ? new(true, $"Приложения, плагины и контекст: импортировано {imported} записей.") : new(false, "Дополнительные настройки не удалось сохранить.");
        }
        catch (Exception ex) when (IsLocalFailure(ex)) { return new(false, "Не удалось импортировать дополнительные настройки AHK."); }
    }

    private async Task<HostActionResult> ChangeAsync(Func<Task<RuntimePreferences>> change, string success, CancellationToken ct,
        IReadOnlyList<(string Scope, string Value)>? secretChanges = null)
    {
        try
        {
            await _saveGate.WaitAsync(ct);
            try
            {
                var candidate = await change();
                await ChangeSecretsAndCommitAsync(secretChanges ?? [], () => SaveUnlockedAsync(candidate, ct), ct);
                return new(true, await NotifyPreferencesChangedAsync(success));
            }
            finally { _saveGate.Release(); }
        }
        catch (OperationCanceledException) { return new(false, "Операция отменена.", true); }
        catch (Exception ex) when (IsLocalFailure(ex)) { return new(false, "Не удалось сохранить изменения. Проверьте данные и доступ к папке настроек."); }
    }
    private async Task ChangeSecretsAndCommitAsync(IReadOnlyList<(string Scope, string Value)> changes, Func<Task> commit, CancellationToken ct)
    {
        if (_store.ReadOnly) throw new InvalidOperationException("Настройки доступны только для чтения.");
        var original = new List<(string Scope, string Value)>();
        try
        {
            foreach (var change in changes)
            {
                original.Add((change.Scope, await _secrets.ReadAsync(change.Scope, ct) ?? ""));
                await _secrets.SaveAsync(change.Scope, change.Value, ct);
            }
            await commit();
        }
        catch
        {
            var rollbackFailed = false;
            foreach (var old in original.AsEnumerable().Reverse())
            {
                try { await _secrets.SaveAsync(old.Scope, old.Value, CancellationToken.None); }
                catch (Exception ex) when (IsLocalFailure(ex)) { rollbackFailed = true; }
            }
            if (rollbackFailed) throw new InvalidOperationException("Не удалось восстановить прежний API-ключ после ошибки записи. Сохраните ключ заново.");
            throw;
        }
    }
    private async Task SaveUnlockedAsync(RuntimePreferences preferences, CancellationToken ct)
    {
        if (Preferences.VoiceEnabled && !preferences.VoiceEnabled)
        {
            var stopped = await _voice.CancelOwnedSessionsAsync(ct);
            if (!stopped.Success) throw new InvalidOperationException("Сначала остановите голосовую сессию; её завершение не подтверждено.");
        }
        await _store.SaveAsync(preferences, ct);
        Preferences = preferences;
    }
    private async Task<string> NotifyPreferencesChangedAsync(string success)
    {
        // Durable preferences and credentials are already committed. Observer failures must never compensate them.
        _preferencesNotificationNotice = null;
        var notified = await PreferencesNotification.DeliverAsync(PreferencesChanged, action =>
        {
            if (!_dispatcher.CheckAccess()) return _dispatcher.InvokeAsync(action).Task;
            action();
            return Task.CompletedTask;
        });
        if (notified) return success;
        _preferencesNotificationNotice = "Настройки сохранены, но применить их к интерфейсу полностью не удалось. Перезапустите DesignOps.";
        return success + " " + _preferencesNotificationNotice;
    }
    private static string SecretScope(AiProfile p) => p.Id + "|" + p.Endpoint;
    private static string StableId(string prefix, string value) => prefix + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16].ToLowerInvariant();
    private static string StringValue(JsonElement value, string name) => value.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() ?? "" : "";
    private static bool IsLocalFailure(Exception ex) => ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Security.SecurityException or JsonException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or CryptographicException or FormatException;
    private static AiProfile FromUi(AssistantProviderSettings p) => new(p.Id, p.Name,
        Enum.TryParse<AiProtocol>(p.Protocol, true, out var protocol) ? protocol : throw new ArgumentException("Unknown provider protocol."), p.Endpoint, p.Model, p.Temperature, p.MaxTokens, p.IsActive);
    private static AssistantProviderSettings ToUi(AiProfile p) => new(p.Id, p.Name, p.Protocol.ToString(), p.Endpoint, p.Model, null, p.Temperature, p.MaxTokens, p.IsActive);
    public void Dispose() { _voice.Dispose(); _selection.Dispose(); _http.Dispose(); _saveGate.Dispose(); }
}
