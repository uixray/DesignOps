using System.Threading.Tasks;
using DesignOps.Core.Contracts;

namespace DesignOps.App.Workflows;

public class TypographWorkflow
{
    private readonly IClipboardService _clipboardService;
    private readonly IBackendClient _backendClient;
    private readonly System.IServiceProvider _serviceProvider;

    public TypographWorkflow(IClipboardService clipboardService, IBackendClient backendClient, System.IServiceProvider serviceProvider)
    {
        _clipboardService = clipboardService;
        _backendClient = backendClient;
        _serviceProvider = serviceProvider;
    }

    public async Task ExecuteAsync()
    {
        var originalText = _clipboardService.GetText();

        await Task.Delay(50);
        await _clipboardService.TriggerCopy();
        await Task.Delay(100);

        var selectedText = _clipboardService.GetText();
        if (string.IsNullOrEmpty(selectedText))
        {
            if (!string.IsNullOrEmpty(originalText))
            {
                _clipboardService.SetText(originalText);
            }
            return;
        }

        string result;
        try
        {
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IOverlayService>(_serviceProvider).ShowCursorLoader("Причесываю текст...");
            var minDelayTask = Task.Delay(300);
            var typographTask = _backendClient.TypographAsync(selectedText);
            await Task.WhenAll(minDelayTask, typographTask);
            result = typographTask.Result;
        }
        catch (Exception)
        {
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IOverlayService>(_serviceProvider).HideCursorLoader();
            return;
        }

        _clipboardService.SetText(result);

        await Task.Delay(50);
        await _clipboardService.TriggerPaste();
        await Task.Delay(100);

        if (!string.IsNullOrEmpty(originalText))
        {
            _clipboardService.SetText(originalText);
        }

        Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IOverlayService>(_serviceProvider).ShowCursorSuccess("Готово!");
    }
}
