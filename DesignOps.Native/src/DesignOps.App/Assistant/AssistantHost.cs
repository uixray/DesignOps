namespace DesignOps.App.Assistant;

public sealed record HostActionResult(bool Success, string Message = "", bool Cancelled = false);
public sealed record HostTextResult(bool Success, string Text = "", string Message = "", bool Cancelled = false, bool? IsRecording = null);
public sealed record AssistantProviderSettings(
    string Id, string Name, string Protocol, string Endpoint, string Model,
    string? ApiKey = null, double Temperature = 0.4, int MaxTokens = 2048, bool IsActive = false);
public sealed record AssistantMessage(string Role, string Content);
public sealed record AssistantRequest(
    AssistantProviderSettings Provider, IReadOnlyList<AssistantMessage> Messages,
    string SystemPrompt = "", bool IncludeApplicationContext = false);
public sealed record AssistantResponse(bool Success, string Text = "", string Message = "", bool Cancelled = false);
public enum VoiceAction
{
    StartDictation, StopDictation, CancelDictation, ToggleAssistant,
    GetAssistantStatus, GetPartial, Health, OpenSystemDictation, ToggleDictation
}
public sealed record VoiceRequest(VoiceAction Action, string Language = "ru-RU", string? Text = null, string? ProviderId = null);
public sealed record LauncherEntry(string Id, string Title, string Target, string Arguments = "", string Hotkey = "");

/// <summary>Explicit desktop/network actions. Progress contains incremental assistant text chunks.</summary>
public interface IAssistantHost
{
    string ActiveApplicationName { get; }
    string ApplicationContextInstruction { get; }
    Task<HostTextResult> CaptureSelectionAsync(CancellationToken cancellationToken = default);
    Task<HostActionResult> CopyAsync(string text, CancellationToken cancellationToken = default);
    Task<HostActionResult> PasteAsync(string text, CancellationToken cancellationToken = default);
    Task<AssistantResponse> RunAssistantAsync(AssistantRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default);
    Task<HostActionResult> CheckProviderAsync(AssistantProviderSettings provider, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AssistantProviderSettings>> LoadProvidersAsync(CancellationToken cancellationToken = default);
    Task<HostActionResult> SaveProviderAsync(AssistantProviderSettings provider, CancellationToken cancellationToken = default);
    Task<HostActionResult> DeleteProviderAsync(string providerId, CancellationToken cancellationToken = default);
    Task<HostActionResult> DeleteProviderKeyAsync(string providerId, CancellationToken cancellationToken = default);
    Task<HostTextResult> VoiceAsync(VoiceRequest request, CancellationToken cancellationToken = default);
    Task<HostActionResult> OpenLinkAsync(string uri, CancellationToken cancellationToken = default);
    Task<HostActionResult> LaunchAsync(string path, string arguments = "", CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LauncherEntry>> LoadLaunchersAsync(CancellationToken cancellationToken = default);
    Task<HostActionResult> SaveLauncherAsync(LauncherEntry launcher, CancellationToken cancellationToken = default);
    Task<HostActionResult> DeleteLauncherAsync(string launcherId, CancellationToken cancellationToken = default);
    Task<HostActionResult> ImportLegacySettingsAsync(string path, CancellationToken cancellationToken = default);
    Task<HostActionResult> ImportLegacyExtrasAsync(string json, CancellationToken cancellationToken = default);
    Task<HostActionResult> ShowRuntimeSettingsAsync(CancellationToken cancellationToken = default);
}
