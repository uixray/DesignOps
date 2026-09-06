using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using DesignOps.App.Assistant;

namespace DesignOps.App.Services;

/// <summary>Explicit voice commands to the local DesignOps sidecar. Construction never opens a microphone or starts a process.</summary>
public sealed class VoiceBridge : IDisposable
{
    public const int MaximumResponseBytes = 512_000;
    private readonly Func<RuntimePreferences> _preferences;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _processLock = new();
    private Process? _ownedProcess;
    private Uri? _ownedProcessEndpoint;
    private Uri? _dictationSession;
    private Uri? _assistantSession;
    private volatile bool _disposed;

    public VoiceBridge(Func<RuntimePreferences> preferences, HttpMessageHandler? handler = null)
    {
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(2)
        }) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<HostTextResult> ExecuteAsync(VoiceRequest request, CancellationToken cancellationToken = default)
    {
        if (_disposed) return new(false, Message: "Голосовой модуль завершён.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var ct = linked.Token;
        var acquired = false;
        var action = request.Action;
        Uri? attemptedStart = null;
        var startingDictation = false;
        var startingAssistant = false;
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            acquired = true;
            ct.ThrowIfCancellationRequested();
            if (action == VoiceAction.OpenSystemDictation)
                return new(false, Message: "Системную диктовку можно открыть сочетанием Win+H. Она не использует этот voice backend.");
            var preferences = _preferences();
            var endpoint = ParseEndpoint(preferences.VoiceBackendUrl);
            if (action is VoiceAction.StopDictation or VoiceAction.CancelDictation or VoiceAction.GetPartial or VoiceAction.ToggleDictation)
                endpoint = _dictationSession ?? endpoint;
            if (action is VoiceAction.ToggleAssistant or VoiceAction.GetAssistantStatus)
                endpoint = _assistantSession ?? endpoint;
            var canStart = action is VoiceAction.StartDictation or VoiceAction.ToggleAssistant or VoiceAction.ToggleDictation;
            var mode = await EnsureBackend(endpoint, preferences, canStart, ct).ConfigureAwait(false);
            if (action == VoiceAction.Health)
                return mode == "speechkit" ? new(true, Message: "Локальный voice backend доступен; режим SpeechKit. Микрофон и распознавание этой проверкой не проверялись.")
                    : new(false, Message: "Backend работает в режиме auto/stub. Выберите строгий режим speechkit; пробный текст не считается распознаванием.");

            if (action == VoiceAction.ToggleDictation)
            {
                using var status = await Request(endpoint, "dictation/partial", false, ct).ConfigureAwait(false);
                if (!Ok(status.RootElement) || !HasBoolean(status.RootElement, "active"))
                    throw new VoiceFailure("Не удалось определить состояние диктовки; переключение отменено.");
                action = Active(status.RootElement) ? VoiceAction.StopDictation : VoiceAction.StartDictation;
            }
            if (action == VoiceAction.StartDictation)
            {
                if (mode != "speechkit") return StrictModeRequired();
                using (var status = await Request(endpoint, "dictation/partial", false, ct).ConfigureAwait(false))
                {
                    if (Active(status.RootElement)) return new(true, Message: "Диктовка уже идёт в локальном backend.", IsRecording: true);
                }
                // Mark an attempted start before sending: cancellation may arrive after the sidecar starts recording.
                attemptedStart = endpoint; startingDictation = true; _dictationSession = endpoint;
                using var response = await Request(endpoint, "dictation/start", true, ct).ConfigureAwait(false);
                if (!Ok(response.RootElement)) throw new VoiceFailure("Не удалось начать диктовку. Проверьте зависимости, микрофон и настройки SpeechKit.");
                return new(true, Message: "Диктовка запущена. Микрофон используется; нажмите «Остановить» или «Отменить».", IsRecording: true);
            }
            if (action is VoiceAction.StopDictation or VoiceAction.CancelDictation)
            {
                using var response = await Request(endpoint, "dictation/stop", true, ct, 10).ConfigureAwait(false);
                if (!HasBoolean(response.RootElement, "ok") || Active(response.RootElement)) throw new VoiceFailure("Backend не подтвердил остановку диктовки. Проверьте состояние записи.");
                _dictationSession = null;
                if (action == VoiceAction.CancelDictation) return new(true, Message: "Диктовка остановлена; полученный текст отброшен.", Cancelled: true, IsRecording: false);
                if (mode != "speechkit") return StrictModeRequired() with { IsRecording = false };
                var text = SafeRecognitionText(String(response.RootElement, "text"));
                if (!Ok(response.RootElement) || HasError(response.RootElement)) return new(false, text, text.Length > 0
                    ? "Диктовка остановлена с ошибкой распознавания. Сохранён частичный текст; проверьте его полноту перед вставкой."
                    : "Диктовка остановлена, но распознанный текст не получен. Проверьте микрофон и настройки SpeechKit.", IsRecording: false);
                return text.Length > 0 ? new(true, text, "Диктовка остановлена. Проверьте результат перед вставкой.", IsRecording: false)
                    : new(false, Message: "Диктовка остановлена; распознанный текст отсутствует.", IsRecording: false);
            }
            if (action == VoiceAction.GetPartial)
            {
                if (mode != "speechkit") return StrictModeRequired();
                using var response = await Request(endpoint, "dictation/partial", false, ct).ConfigureAwait(false);
                var active = HasBoolean(response.RootElement, "active") ? Active(response.RootElement) : (bool?)null;
                if (!Ok(response.RootElement) || HasError(response.RootElement)) return new(false, Message: "Ошибка распознавания. Остановите диктовку и проверьте настройки SpeechKit.", IsRecording: active);
                return new(true, SafeRecognitionText(String(response.RootElement, "partial")), active == true ? "Диктовка идёт: микрофон используется." : "Диктовка не активна.", IsRecording: active);
            }
            if (action == VoiceAction.ToggleAssistant)
            {
                using var status = await Request(endpoint, "assistant/status", false, ct).ConfigureAwait(false);
                if (!Ok(status.RootElement)) return new(false, Message: "Не удалось определить состояние голосового ассистента.");
                if (!Active(status.RootElement))
                {
                    attemptedStart = endpoint; startingAssistant = true; _assistantSession = endpoint;
                }
                using var response = await Request(endpoint, "assistant/toggle", true, ct, 10).ConfigureAwait(false);
                if (!Ok(response.RootElement) || HasError(response.RootElement)) throw new VoiceFailure("Не удалось переключить голосового ассистента. Проверьте зависимости и настройки realtime-провайдера.");
                if (!Active(response.RootElement)) _assistantSession = null;
                return AssistantStatus(response.RootElement);
            }
            if (action == VoiceAction.GetAssistantStatus)
            {
                using var response = await Request(endpoint, "assistant/status", false, ct).ConfigureAwait(false);
                if (!Active(response.RootElement)) _assistantSession = null;
                return AssistantStatus(response.RootElement);
            }
            return new(false, Message: "Голосовая команда не поддерживается.");
        }
        catch (OperationCanceledException)
        {
            bool? recordingState = null;
            if (attemptedStart is not null && await CleanupAttempt(attemptedStart, startingDictation, startingAssistant).ConfigureAwait(false)) recordingState = false;
            else if ((action is VoiceAction.CancelDictation or VoiceAction.StopDictation) && _dictationSession is { } recording)
                if (await CleanupAttempt(recording, true, false).ConfigureAwait(false)) recordingState = false;
            return new(false, Message: "Голосовая операция отменена.", Cancelled: true, IsRecording: recordingState);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or ArgumentException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or VoiceFailure)
        {
            bool? recordingState = null;
            if (attemptedStart is not null && await CleanupAttempt(attemptedStart, startingDictation, startingAssistant).ConfigureAwait(false)) recordingState = false;
            return new(false, Message: ex is VoiceFailure failure ? failure.Message
                : "Voice backend недоступен или вернул некорректный ответ. Проверьте локальный адрес, Python, зависимости и конфигурацию sidecar.", IsRecording: recordingState);
        }
        finally { if (acquired) _gate.Release(); }
    }

    private async Task<string> EnsureBackend(Uri endpoint, RuntimePreferences preferences, bool canStart, CancellationToken ct)
    {
        try { return await CheckHealth(endpoint, ct).ConfigureAwait(false); }
        catch (Exception ex) when (canStart && (ex is HttpRequestException or TimeoutException))
        {
            if (string.IsNullOrWhiteSpace(preferences.VoicePythonPath) || string.IsNullOrWhiteSpace(preferences.VoiceBackendPath))
                throw new VoiceFailure("Локальный voice backend не запущен. Укажите установленный Python и backend.py в настройках голоса или запустите sidecar самостоятельно.");
            StartOwnedProcess(endpoint, preferences, ct);
        }
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        startup.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (startup.IsCancellationRequested) throw new VoiceFailure("Voice backend не запустился за 15 секунд. Проверьте Python, зависимости и конфигурацию sidecar.");
            lock (_processLock)
                if (_ownedProcess is null || _ownedProcess.HasExited) throw new VoiceFailure("Voice backend завершился при запуске. Проверьте Python и установленные зависимости.");
            try { return await CheckHealth(endpoint, startup.Token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException) { }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            { throw new VoiceFailure("Истекло время запуска voice backend."); }
            await Task.Delay(250, ct).ConfigureAwait(false);
        }
    }
    private async Task<string> CheckHealth(Uri endpoint, CancellationToken ct)
    {
        using var response = await Request(endpoint, "health", false, ct).ConfigureAwait(false);
        if (!Ok(response.RootElement) || String(response.RootElement, "service") != "designops-voice")
            throw new VoiceFailure("По указанному адресу отвечает другой сервис. Нужен локальный designops-voice backend.");
        return String(response.RootElement, "dictationMode");
    }
    private void StartOwnedProcess(Uri endpoint, RuntimePreferences preferences, CancellationToken ct)
    {
        lock (_processLock)
        {
            ct.ThrowIfCancellationRequested();
            if (_disposed) throw new OperationCanceledException(ct);
            if (_ownedProcess is not null && !_ownedProcess.HasExited)
            {
                if (_ownedProcessEndpoint != endpoint) throw new VoiceFailure("Уже запущен другой управляемый voice backend. Завершите приложение перед изменением адреса.");
                return;
            }
            if (!Path.IsPathFullyQualified(preferences.VoicePythonPath) || !File.Exists(preferences.VoicePythonPath)
                || !Path.IsPathFullyQualified(preferences.VoiceBackendPath) || !File.Exists(preferences.VoiceBackendPath))
                throw new VoiceFailure("Для управляемого запуска нужны существующие абсолютные пути Python и backend.py.");
            var start = new ProcessStartInfo
            {
                FileName = preferences.VoicePythonPath, WorkingDirectory = Path.GetDirectoryName(preferences.VoiceBackendPath)!,
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add("-u"); start.ArgumentList.Add(preferences.VoiceBackendPath);
            start.Environment["VOICE_BACKEND_HOST"] = "127.0.0.1";
            start.Environment["VOICE_BACKEND_PORT"] = endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            start.Environment["VOICE_DICTATION_MODE"] = "speechkit";
            start.Environment["VOICE_SPEECHKIT_WARMUP"] = "0";
            _ownedProcess?.Dispose();
            var process = new Process { StartInfo = start };
            // Drain output without logging server bodies, transcripts, paths or credentials.
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, _) => { };
            if (!process.Start()) { process.Dispose(); throw new VoiceFailure("Не удалось запустить voice backend."); }
            _ownedProcess = process; _ownedProcessEndpoint = endpoint;
            process.BeginOutputReadLine(); process.BeginErrorReadLine();
        }
    }
    private async Task<JsonDocument> Request(Uri endpoint, string route, bool post, CancellationToken ct, int seconds = 3)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            using var request = new HttpRequestMessage(post ? HttpMethod.Post : HttpMethod.Get, new Uri(endpoint, route));
            if (post) request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new VoiceFailure($"Voice backend вернул HTTP {(int)response.StatusCode}. Тело ошибки не выводится.");
            if (response.Content.Headers.ContentLength > MaximumResponseBytes) throw new VoiceFailure("Ответ voice backend превышает допустимый размер.");
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            using var bytes = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(buffer, deadline.Token).ConfigureAwait(false)) != 0)
            {
                if (bytes.Length + count > MaximumResponseBytes) throw new VoiceFailure("Ответ voice backend превышает допустимый размер.");
                bytes.Write(buffer, 0, count);
            }
            var document = JsonDocument.Parse(bytes.ToArray());
            if (document.RootElement.ValueKind != JsonValueKind.Object) { document.Dispose(); throw new VoiceFailure("Voice backend вернул некорректный формат ответа."); }
            return document;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(); }
    }
    private static Uri ParseEndpoint(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "http"
            || (uri.Host != "127.0.0.1" && !uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/")
            throw new VoiceFailure("Voice backend должен иметь локальный адрес http://127.0.0.1:порт без пути, параметров и учётных данных.");
        return new UriBuilder("http", "127.0.0.1", uri.Port).Uri;
    }
    private static string String(JsonElement root, string name) => root.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString()! : "";
    private static bool Ok(JsonElement root) => root.TryGetProperty("ok", out var field) && field.ValueKind == JsonValueKind.True;
    private static bool HasBoolean(JsonElement root, string name) => root.TryGetProperty(name, out var field) && field.ValueKind is JsonValueKind.True or JsonValueKind.False;
    private static bool Active(JsonElement root) => root.TryGetProperty("active", out var field) && field.ValueKind == JsonValueKind.True;
    private static bool HasError(JsonElement root) => String(root, "error").Length > 0;
    private static string SafeRecognitionText(string text) => text.StartsWith("Connecting to SpeechKit", StringComparison.OrdinalIgnoreCase)
        || text.StartsWith("Stub dictation", StringComparison.OrdinalIgnoreCase) || text.StartsWith("Recording...", StringComparison.OrdinalIgnoreCase) ? "" : text;
    private static HostTextResult StrictModeRequired() => new(false, Message: "Для диктовки нужен строгий режим speechkit. Режимы auto/stub отключены, чтобы не выдавать пробный текст за распознавание.");
    private static HostTextResult AssistantStatus(JsonElement root)
    {
        var active = HasBoolean(root, "active") ? Active(root) : (bool?)null;
        if (!Ok(root) || HasError(root) || active is null) return new(false, Message: "Ошибка голосового ассистента. Проверьте настройки realtime-провайдера и доступ к аудиоустройствам.", IsRecording: active);
        if (active == false) return new(true, Message: "Голосовой ассистент выключен.", IsRecording: false);
        return new(true, Message: String(root, "status") == "stopping"
            ? "Голосовой ассистент останавливается. Дождитесь состояния «выключен»."
            : "Голосовой ассистент активен: микрофон используется, возможен ответ голосом. Нажмите ещё раз, чтобы остановить.", IsRecording: true);
    }
    public async Task<HostActionResult> CancelOwnedSessionsAsync(CancellationToken cancellationToken = default)
    {
        try { await _gate.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return new(false, "Остановка голосовых сессий отменена; проверьте состояние записи.", true); }
        try
        {
            var success = true;
            if (_dictationSession is { } dictation) success &= await CleanupAttempt(dictation, true, false).ConfigureAwait(false);
            if (_assistantSession is { } assistant) success &= await CleanupAttempt(assistant, false, true).ConfigureAwait(false);
            return success ? new(true, "Голосовые сессии, начатые Native, остановлены.")
                : new(false, "Backend не подтвердил остановку одной из голосовых сессий. Проверьте запись перед отключением модуля.");
        }
        finally { _gate.Release(); }
    }
    private async Task<bool> CleanupAttempt(Uri endpoint, bool dictation, bool assistant)
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            if (dictation)
            {
                using var response = await Request(endpoint, "dictation/stop", true, cleanup.Token).ConfigureAwait(false);
                if (!HasBoolean(response.RootElement, "ok") || Active(response.RootElement)) return false;
                _dictationSession = null;
            }
            if (assistant)
            {
                using var response = await Request(endpoint, "assistant/stop", true, cleanup.Token).ConfigureAwait(false);
                if (!Ok(response.RootElement) || !HasBoolean(response.RootElement, "active")) return false;
                var active = Active(response.RootElement);
                while (active)
                {
                    await Task.Delay(150, cleanup.Token).ConfigureAwait(false);
                    using var status = await Request(endpoint, "assistant/status", false, cleanup.Token).ConfigureAwait(false);
                    if (!Ok(status.RootElement) || !HasBoolean(status.RootElement, "active")) return false;
                    active = Active(status.RootElement);
                }
                _assistantSession = null;
            }
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException or TimeoutException or VoiceFailure or ObjectDisposedException) { return false; }
    }
    public void Dispose()
    {
        lock (_processLock) { if (_disposed) return; _disposed = true; }
        _lifetime.Cancel();
        var entered = _gate.Wait(TimeSpan.FromSeconds(3));
        try
        {
            if (_dictationSession is { } dictation) CleanupAttempt(dictation, true, false).GetAwaiter().GetResult();
            if (_assistantSession is { } assistant) CleanupAttempt(assistant, false, true).GetAwaiter().GetResult();
            lock (_processLock)
            {
                if (_ownedProcess is { } process)
                {
                    try { if (!process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(1500); } }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                    process.Dispose(); _ownedProcess = null;
                }
            }
            _http.Dispose();
        }
        finally { if (entered) _gate.Release(); }
    }
    private sealed class VoiceFailure(string message) : Exception(message);
}
