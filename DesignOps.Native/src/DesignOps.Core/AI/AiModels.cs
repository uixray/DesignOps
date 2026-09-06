namespace DesignOps.Core.AI;

public enum AiProtocol { OpenAiCompatible, Yandex, Anthropic }
public sealed record AiProfile(string Id, string Name, AiProtocol Protocol, string Endpoint, string Model,
    double Temperature = 0.4, int MaxTokens = 2048, bool IsActive = false);
public sealed record AiMessage(string Role, string Content);
public sealed record AiRequest(AiProfile Profile, IReadOnlyList<AiMessage> Messages, string SystemPrompt = "");
public sealed record AiCompletion(bool Success, string Text = "", string Message = "", bool Cancelled = false);

public static class AiValidation
{
    public static string? Validate(AiProfile? profile, bool requireModel = true)
    {
        if (profile is null || string.IsNullOrWhiteSpace(profile.Id) || profile.Id.Length > 100 || string.IsNullOrWhiteSpace(profile.Name))
            return "Укажите название профиля.";
        if (!Enum.IsDefined(profile.Protocol)) return "Неизвестный протокол провайдера.";
        if (!Uri.TryCreate(profile.Endpoint, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0 || uri.Fragment.Length > 0 || uri.Query.Length > 0
            || (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)))
            return "Укажите HTTPS endpoint или HTTP на localhost для локальной модели. Ключ вводится отдельно.";
        if (profile.Model is null || (requireModel && string.IsNullOrWhiteSpace(profile.Model))) return "Укажите ID модели из настроек провайдера.";
        if (profile.Model.Length > 256 || !double.IsFinite(profile.Temperature) || profile.Temperature is < 0 or > 2
            || profile.MaxTokens is < 1 or > 32768) return "Проверьте модель, температуру (0–2) и лимит ответа (1–32768).";
        return null;
    }

    public static IReadOnlyList<AiProfile> Defaults =>
    [
        new("lm-studio", "LM Studio · локально", AiProtocol.OpenAiCompatible, "http://localhost:1234/v1/chat/completions", "", IsActive: true),
        new("ollama", "Ollama · локально", AiProtocol.OpenAiCompatible, "http://localhost:11434/v1/chat/completions", ""),
        new("openrouter", "OpenRouter", AiProtocol.OpenAiCompatible, "https://openrouter.ai/api/v1/chat/completions", ""),
        new("openai", "OpenAI", AiProtocol.OpenAiCompatible, "https://api.openai.com/v1/chat/completions", ""),
        new("deepseek", "DeepSeek", AiProtocol.OpenAiCompatible, "https://api.deepseek.com/chat/completions", ""),
        new("yandex", "YandexGPT", AiProtocol.Yandex, "https://llm.api.cloud.yandex.net/foundationModels/v1/completion", ""),
        new("anthropic", "Claude", AiProtocol.Anthropic, "https://api.anthropic.com/v1/messages", "")
    ];
}
