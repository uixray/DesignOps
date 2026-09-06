using DesignOps.App.Assistant;

namespace DesignOps.App.Services;

/// <summary>Read-only fixture for the isolated WPF smoke path. Any external action fails the smoke.</summary>
internal sealed class SmokeAssistantHost : IAssistantHost
{
    public string ActiveApplicationName => "Smoke fixture";
    public string ApplicationContextInstruction => "";
    private static Exception Forbidden() => new InvalidOperationException("External actions are forbidden in isolated smoke mode.");
    public Task<HostTextResult> CaptureSelectionAsync(CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostActionResult> CopyAsync(string text, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostActionResult> PasteAsync(string text, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<AssistantResponse> RunAssistantAsync(AssistantRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostActionResult> CheckProviderAsync(AssistantProviderSettings provider, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<IReadOnlyList<AssistantProviderSettings>> LoadProvidersAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AssistantProviderSettings>>([new("fixture", "Локальная модель · пример настройки", "OpenAiCompatible", "http://localhost:1234/v1/chat/completions", "your-model-id", IsActive: true)]);
    public Task<HostActionResult> SaveProviderAsync(AssistantProviderSettings provider, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostActionResult> DeleteProviderAsync(string providerId, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostActionResult> DeleteProviderKeyAsync(string providerId, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostTextResult> VoiceAsync(VoiceRequest request, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostActionResult> OpenLinkAsync(string uri, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostActionResult> LaunchAsync(string path, string arguments = "", CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<IReadOnlyList<LauncherEntry>> LoadLaunchersAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<LauncherEntry>>([new("figma", "Figma", "https://figma.com")]);
    public Task<HostActionResult> SaveLauncherAsync(LauncherEntry launcher, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostActionResult> DeleteLauncherAsync(string launcherId, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostActionResult> ImportLegacySettingsAsync(string path, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostActionResult> ImportLegacyExtrasAsync(string json, CancellationToken cancellationToken = default) => throw Forbidden();
    public Task<HostActionResult> ShowRuntimeSettingsAsync(CancellationToken cancellationToken = default) => throw Forbidden();
}
