using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DesignOps.Core.AI;

namespace DesignOps.Infrastructure.AI;

/// <summary>Explicit text requests only. No automatic provider fallback, tools, uploads or conversation logging.</summary>
public sealed class AiClient(HttpClient http)
{
    private const int MaximumResponseCharacters = 1_000_000;
    public async Task<AiCompletion> CompleteAsync(AiRequest request, string? apiKey,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var invalid = AiValidation.Validate(request.Profile);
        if (invalid is not null) return new(false, Message: invalid);
        if (request.Messages.Count == 0 || request.Messages.Count > 100 || request.Messages.Any(m => m.Role is not ("user" or "assistant") || string.IsNullOrWhiteSpace(m.Content)))
            return new(false, Message: "Добавьте запрос. Диалог должен содержать от 1 до 100 сообщений пользователя и ассистента.");
        if (request.SystemPrompt.Length + request.Messages.Sum(m => (long)m.Content.Length) > 200_000)
            return new(false, Message: "Контекст превышает 200 000 символов. Сократите диалог или начните новый.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            using var message = BuildRequest(request, apiKey);
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new(false, Message: response.StatusCode switch
                {
                    System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden => "Провайдер отклонил доступ. Проверьте ключ и права на модель.",
                    System.Net.HttpStatusCode.TooManyRequests => "Провайдер ограничил запросы или закончилась квота. Проверьте баланс и повторите позже.",
                    _ => $"Провайдер вернул HTTP {(int)response.StatusCode}. Проверьте endpoint, ID модели и её параметры."
                });
            (string Text, bool Truncated) completion;
            if (request.Profile.Protocol != AiProtocol.Yandex && response.Content.Headers.ContentType?.MediaType == "text/event-stream")
                completion = await ReadStreamAsync(response, request.Profile.Protocol, progress, deadline.Token).ConfigureAwait(false);
            else
            {
                var json = await ReadLimitedAsync(response, deadline.Token).ConfigureAwait(false);
                using var document = JsonDocument.Parse(json);
                completion = ParseCompletion(document.RootElement, request.Profile.Protocol);
                if (completion.Text.Length > 0) progress?.Report(completion.Text);
            }
            var text = completion.Text;
            if (completion.Truncated)
                return new(false, text, "Ответ обрезан лимитом токенов или контекста. Частичный текст сохранён; увеличьте лимит или сократите запрос.");
            return string.IsNullOrWhiteSpace(text)
                ? new(false, Message: "Провайдер не вернул текст. Выберите текстовую модель или измените запрос.")
                : new(true, text);
        }
        catch (OperationCanceledException)
        {
            return cancellationToken.IsCancellationRequested
                ? new(false, Message: "Запрос отменён.", Cancelled: true)
                : new(false, Message: "Провайдер не завершил ответ за 2 минуты. Повторите позже или сократите запрос.");
        }
        catch (HttpRequestException) { return new(false, Message: "Не удалось подключиться к провайдеру. Проверьте сеть, endpoint или запуск локальной модели."); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or IOException or ArgumentException or FormatException or KeyNotFoundException or IndexOutOfRangeException)
        { return new(false, Message: "Ответ провайдера имеет неподдерживаемый формат или превышает лимит. Проверьте протокол и модель."); }
    }

    internal static HttpRequestMessage BuildRequest(AiRequest request, string? apiKey)
    {
        var p = request.Profile;
        var message = new HttpRequestMessage(HttpMethod.Post, p.Endpoint);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        object payload;
        if (p.Protocol == AiProtocol.Yandex)
        {
            if (!string.IsNullOrWhiteSpace(apiKey)) message.Headers.Authorization = new AuthenticationHeaderValue("Api-Key", apiKey);
            var messages = new List<object>();
            if (request.SystemPrompt.Length > 0) messages.Add(new { role = "system", text = request.SystemPrompt });
            messages.AddRange(request.Messages.Select(m => (object)new { role = m.Role, text = m.Content }));
            payload = new { modelUri = p.Model, completionOptions = new { stream = false, temperature = Math.Min(p.Temperature, 1), maxTokens = p.MaxTokens }, messages };
        }
        else if (p.Protocol == AiProtocol.Anthropic)
        {
            if (!string.IsNullOrWhiteSpace(apiKey)) message.Headers.Add("x-api-key", apiKey);
            message.Headers.Add("anthropic-version", "2023-06-01");
            payload = new { model = p.Model, system = request.SystemPrompt, max_tokens = p.MaxTokens, temperature = Math.Min(p.Temperature, 1), stream = true,
                messages = request.Messages.Select(m => new { role = m.Role, content = m.Content }) };
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(apiKey)) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            var messages = new List<object>();
            if (request.SystemPrompt.Length > 0) messages.Add(new { role = "system", content = request.SystemPrompt });
            messages.AddRange(request.Messages.Select(m => (object)new { role = m.Role, content = m.Content }));
            var directOpenAi = string.Equals(new Uri(p.Endpoint).Host, "api.openai.com", StringComparison.OrdinalIgnoreCase);
            var body = new Dictionary<string, object>
            {
                ["model"] = p.Model, ["messages"] = messages, ["stream"] = true,
                [directOpenAi ? "max_completion_tokens" : "max_tokens"] = p.MaxTokens
            };
            // Temperature is omitted for the documented reasoning families; compatible servers keep their own contract.
            if (!directOpenAi || !IsOpenAiReasoningFamily(p.Model)) body["temperature"] = p.Temperature;
            payload = body;
        }
        message.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        return message;
    }

    private static bool IsOpenAiReasoningFamily(string model) => new[] { "o1", "o3", "o4", "gpt-5" }.Any(family =>
        model.Equals(family, StringComparison.OrdinalIgnoreCase) || model.StartsWith(family + "-", StringComparison.OrdinalIgnoreCase)
        || model.StartsWith(family + ".", StringComparison.OrdinalIgnoreCase));

    private static bool IsTruncated(JsonElement value, string property) => value.TryGetProperty(property, out var reason)
        && reason.ValueKind == JsonValueKind.String && reason.GetString() is "length" or "max_tokens" or "model_context_window_exceeded" or "ALTERNATIVE_STATUS_TRUNCATED_FINAL";

    private static async Task<(string Text, bool Truncated)> ReadStreamAsync(HttpResponseMessage response, AiProtocol protocol, IProgress<string>? progress, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var result = new StringBuilder();
        var readCharacters = 0;
        var finished = false;
        var truncated = false;
        while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            readCharacters += line.Length;
            if (readCharacters > MaximumResponseCharacters * 8) throw new InvalidDataException("Stream exceeds limit.");
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line[5..].TrimStart();
            if (data == "[DONE]") { finished = true; break; }
            if (data.Length == 0) continue;
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out _) || (root.TryGetProperty("type", out var errorType) && errorType.GetString() == "error"))
                throw new InvalidDataException("Provider stream error.");
            var delta = "";
            if (protocol == AiProtocol.Anthropic)
            {
                if (root.TryGetProperty("type", out var type) && type.GetString() == "message_stop") finished = true;
                if (root.TryGetProperty("delta", out var part))
                {
                    truncated |= IsTruncated(part, "stop_reason");
                    if (part.TryGetProperty("text", out var text)) delta = text.GetString() ?? "";
                }
            }
            else if (root.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
            {
                var choice = choices[0];
                if (choice.TryGetProperty("finish_reason", out var finish) && finish.ValueKind == JsonValueKind.String) finished = true;
                truncated |= IsTruncated(choice, "finish_reason");
                if (choice.TryGetProperty("delta", out var part) && part.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String) delta = content.GetString() ?? "";
            }
            result.Append(delta);
            if (result.Length > MaximumResponseCharacters) throw new InvalidDataException("Response exceeds limit.");
            if (delta.Length > 0) progress?.Report(delta);
        }
        if (!finished) throw new InvalidDataException("Incomplete stream.");
        return (result.ToString(), truncated);
    }

    private static (string Text, bool Truncated) ParseCompletion(JsonElement root, AiProtocol protocol)
    {
        if (root.TryGetProperty("error", out _)) throw new InvalidDataException("Provider error.");
        if (protocol == AiProtocol.Yandex)
        {
            var alternative = root.GetProperty("result").GetProperty("alternatives")[0];
            return (alternative.GetProperty("message").GetProperty("text").GetString() ?? "", IsTruncated(alternative, "status"));
        }
        if (protocol == AiProtocol.Anthropic)
            return (string.Concat(root.GetProperty("content").EnumerateArray().Where(x => x.TryGetProperty("type", out var t) && t.GetString() == "text").Select(x => x.GetProperty("text").GetString())), IsTruncated(root, "stop_reason"));
        var choice = root.GetProperty("choices")[0];
        return (choice.GetProperty("message").GetProperty("content").GetString() ?? "", IsTruncated(choice, "finish_reason"));
    }

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var result = new StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
        {
            result.Append(buffer, 0, count);
            if (result.Length > MaximumResponseCharacters) throw new InvalidDataException("Response exceeds limit.");
        }
        return result.ToString();
    }
}
