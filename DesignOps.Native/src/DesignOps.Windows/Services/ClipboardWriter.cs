using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace DesignOps.Windows.Services;

public enum CopyTextResult { Copied, Cancelled, Unavailable }

public interface ITextCopyService
{
    Task<CopyTextResult> CopyAsync(string text, CancellationToken cancellationToken = default);
}

/// <summary>Writes only on an explicit copy request. Never reads or simulates input.</summary>
public sealed class ClipboardWriter(Dispatcher dispatcher) : ITextCopyService
{
    private const int MaximumAttempts = 4;

    public async Task<CopyTextResult> CopyAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text)) return CopyTextResult.Unavailable;
        try
        {
            for (var attempt = 0; attempt < MaximumAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await dispatcher.InvokeAsync(() => System.Windows.Clipboard.SetText(text), DispatcherPriority.Normal, cancellationToken);
                    return CopyTextResult.Copied;
                }
                catch (ExternalException) when (attempt < MaximumAttempts - 1)
                {
                    await Task.Delay(80 * (attempt + 1), cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) { return CopyTextResult.Cancelled; }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or System.Security.SecurityException)
        {
            return CopyTextResult.Unavailable;
        }
        return CopyTextResult.Unavailable;
    }
}
