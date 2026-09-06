using DesignOps.App.Assistant;
using System.Windows.Threading;

namespace DesignOps.App;

public partial class MainWindow
{
    private CancellationTokenSource? _voiceCancellation;
    private DispatcherTimer? _voicePoll;
    private bool _voicePollBusy;
    private TextBox? _voiceEditor;
    private bool _dictationRecording;
    private bool _assistantRecording;
    public event Action<HostTextResult, bool>? VoiceStateChanged;
    public void UpdateVoiceState(HostTextResult result, bool assistant = false) => ApplyVoiceResult(result, assistant);
    private async Task<HostTextResult> CaptureForUiAsync()
    {
        var captured = await Host.CaptureSelectionAsync();
        if (captured.Success) Activate();
        return captured;
    }

    public void ShowVoiceResult(HostTextResult result, bool assistant = false)
    {
        ApplyVoiceResult(result, assistant);
        NavigateSection("voice");
        SetFeedback(result.Message);
    }
    private void ApplyVoiceResult(HostTextResult result, bool assistant = false)
    {
        if (!assistant && result.Cancelled && result.IsRecording == false)
        {
            _voiceText = "";
            if (_voiceEditor is not null) _voiceEditor.Text = "";
        }
        if (!string.IsNullOrWhiteSpace(result.Text))
        {
            _voiceText = result.Text;
            if (_voiceEditor is not null) _voiceEditor.Text = result.Text;
        }
        if (result.IsRecording is bool recording)
        {
            if (assistant) _assistantRecording = recording; else _dictationRecording = recording;
            if (_dictationRecording || _assistantRecording)
            {
                _voicePoll ??= new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, async (_, _) => await PollVoiceAsync(), Dispatcher);
                _voicePoll.Start();
            }
            else _voicePoll?.Stop();
        }
        VoiceStateChanged?.Invoke(result, assistant);
    }
    private async Task PollVoiceAsync()
    {
        if ((!_dictationRecording && !_assistantRecording) || _voicePollBusy || _voiceCancellation is not null || _host is null) return;
        _voicePollBusy = true;
        try
        {
            if (_dictationRecording)
            {
                var result = await _host.VoiceAsync(new(VoiceAction.GetPartial));
                ApplyVoiceResult(result);
                if (!result.Success) SetFeedback(result.Message);
            }
            if (_assistantRecording)
            {
                var result = await _host.VoiceAsync(new(VoiceAction.GetAssistantStatus));
                ApplyVoiceResult(result, assistant: true);
                SetFeedback(result.Message);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException) { _voicePoll?.Stop(); }
        finally { _voicePollBusy = false; }
    }
    private async void RunVoiceAction(VoiceAction action)
    {
        if (_host is null) { SetFeedback("Голосовой сервис не подключён."); return; }
        if (_voiceCancellation is not null)
        {
            if (action is not (VoiceAction.StopDictation or VoiceAction.CancelDictation)) { SetFeedback("Голосовая команда ещё выполняется."); return; }
            _voiceCancellation.Cancel();
        }
        using var cancellation = new CancellationTokenSource();
        _voiceCancellation = cancellation;
        SetFeedback(action == VoiceAction.StartDictation ? "Запускаю диктовку…" : "Выполняю голосовую команду…");
        try
        {
            var result = await _host.VoiceAsync(new(action), cancellation.Token);
            if (!ReferenceEquals(_voiceCancellation, cancellation)) return;
            ApplyVoiceResult(result, action is VoiceAction.ToggleAssistant or VoiceAction.GetAssistantStatus);
            SetFeedback(result.Message);
        }
        catch (OperationCanceledException) { SetFeedback("Голосовая команда отменена."); }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException) { SetFeedback("Голосовую команду не удалось завершить. Проверьте сервис."); }
        finally { if (ReferenceEquals(_voiceCancellation, cancellation)) _voiceCancellation = null; }
    }

    public async Task PrepareForShutdownAsync()
    {
        IsEnabled = false;
        _voicePoll?.Stop();
        _voiceCancellation?.Cancel();
        _assistantCancellation?.Cancel();
        // Keep the WPF dispatcher alive until UI saves and clipboard transactions have completed.
        while (_busy || _assistantCancellation is not null || _voiceCancellation is not null || _voicePollBusy)
            await Task.Delay(40);
    }
}
