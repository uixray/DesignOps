using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using DesignOps.Core.Contracts;
using DesignOps.Core.Settings;
using DesignOps.Windows.Services;

namespace DesignOps.App;

/// <summary>
/// Opt-in desktop acceptance harness. Every input recipient is a separately spawned test
/// process. Personal clipboard data stays in native memory and is never serialized.
/// </summary>
internal static class DesktopIntegrationRunner
{
    private const string InitialText = "DesignOps synthetic selection — Привет, дизайнер! 123";
    private const string PastedText = "DesignOps synthetic paste — новый текст 456";
    private const string UnicodeSuffix = " Ω→✓";
    private const string ClipboardText = "DesignOps synthetic rich clipboard";
    private const string StateFile = "target-state.json";
    private const string StopFile = "stop.target";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Independent real hotkey gate; does not open, read or modify the clipboard.</summary>
    public static async Task<int> RunHotkeyAsync(string outputDirectory, Dispatcher dispatcher)
    {
        dispatcher.VerifyAccess();
        var foreground = DesktopInput.GetForegroundWindow();
        var checks = new Dictionary<string, bool>();
        var report = new Dictionary<string, object?>
        {
            ["mode"] = "isolated-hotkey-integration", ["utc"] = DateTimeOffset.UtcNow,
            ["clipboardUsed"] = false, ["networkUsed"] = false, ["microphoneUsed"] = false,
            ["userWindowContentsRead"] = false, ["initialForegroundAvailable"] = foreground != 0,
            ["userInteractive"] = Environment.UserInteractive, ["checks"] = checks
        };
        var elapsed = Stopwatch.StartNew();
        Window? window = null;
        WindowsHotkeyService? first = null;
        WindowsHotkeyService? second = null;
        string? output = null;
        var stage = "prepare";
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            output = Path.GetFullPath(outputDirectory);
            Directory.CreateDirectory(output);
            window = CreateWindow("DesignOps · проверка горячей клавиши", 100, 100,
                new TextBlock { Text = "Синтетическая проверка Ctrl+Alt+Shift+F24.\nБуфер обмена не используется.",
                    Margin = new Thickness(20), TextWrapping = TextWrapping.Wrap });
            window.ShowActivated = false;
            window.Show();
            var hwnd = new WindowInteropHelper(window).Handle;
            first = new WindowsHotkeyService(preventAutoRepeat: true);
            second = new WindowsHotkeyService(preventAutoRepeat: true);
            var gesture = new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x87);
            var firstSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void ActivateOwnWindow(TaskCompletionSource<bool> signal)
            {
                if (!DesktopInput.IsWindow(hwnd) || DesktopInput.ProcessId(hwnd) != Environment.ProcessId)
                { signal.TrySetResult(false); return; }
                DesktopInput.SetForegroundWindow(hwnd);
                signal.TrySetResult(true);
            }
            void SendRegisteredGesture()
            {
                deadline.Token.ThrowIfCancellationRequested();
                if (!DesktopInput.IsWindow(hwnd) || DesktopInput.ProcessId(hwnd) != Environment.ProcessId)
                    throw new HarnessFailure("hotkey-own-window-invalid");
                if (!DesktopInput.ModifiersReleased()) throw new HarnessFailure("keyboard-modifiers-not-released");
                // Called only after exclusive registration; the key belongs to our listener.
                DesktopInput.SendGesture(gesture);
            }
            async Task<bool> OwnForegroundAsync()
            {
                for (var i = 0; i < 30; i++)
                {
                    if (DesktopInput.GetForegroundWindow() == hwnd && DesktopInput.ModifiersReleased()) return true;
                    await Task.Delay(25, deadline.Token);
                }
                return false;
            }

            stage = "register";
            checks["hotkeyRegistered"] = first.RegisterHotkey(31010, gesture.Modifiers, gesture.VirtualKey,
                () => ActivateOwnWindow(firstSignal));
            if (!checks["hotkeyRegistered"]) throw new HarnessFailure("hotkey-unavailable");
            checks["hotkeyCollisionDetected"] = !second.RegisterHotkey(31011, gesture.Modifiers, gesture.VirtualKey,
                () => ActivateOwnWindow(secondSignal));
            if (!checks["hotkeyCollisionDetected"]) throw new HarnessFailure("hotkey-collision-not-rejected");
            stage = "first-delivery";
            SendRegisteredGesture();
            checks["hotkeyDeliveredFromRealInput"] = await AwaitSignalAsync(firstSignal.Task, deadline.Token);
            checks["ownWindowForegroundFromHotkey"] = await OwnForegroundAsync();
            first.UnregisterHotkey(31010);
            stage = "reregister";
            checks["hotkeyReleasedAndReregistered"] = second.RegisterHotkey(31011, gesture.Modifiers, gesture.VirtualKey,
                () => ActivateOwnWindow(secondSignal));
            if (!checks["hotkeyReleasedAndReregistered"]) throw new HarnessFailure("hotkey-not-released");
            SendRegisteredGesture();
            checks["reregisteredHotkeyDeliveredFromRealInput"] = await AwaitSignalAsync(secondSignal.Task, deadline.Token);
            checks["ownWindowForegroundAfterReregister"] = await OwnForegroundAsync();
            second.UnregisterHotkey(31011);
            checks["hotkeyUnregistered"] = true;
            stage = "completed";
        }
        catch (Exception ex) { report["failure"] = FailureReport(stage, ex); }
        finally
        {
            try { first?.Dispose(); checks["firstListenerDisposed"] = true; }
            catch (Exception ex) { checks["firstListenerDisposed"] = false; report["firstCleanupFailureType"] = ex.GetType().Name; }
            try { second?.Dispose(); checks["secondListenerDisposed"] = true; }
            catch (Exception ex) { checks["secondListenerDisposed"] = false; report["secondCleanupFailureType"] = ex.GetType().Name; }
            try { window?.Close(); checks["ownWindowClosed"] = true; }
            catch (Exception ex) { checks["ownWindowClosed"] = false; report["windowCleanupFailureType"] = ex.GetType().Name; }
            if (foreground != 0 && DesktopInput.IsWindow(foreground))
            {
                DesktopInput.SetForegroundWindow(foreground);
                for (var i = 0; i < 10 && DesktopInput.GetForegroundWindow() != foreground; i++) await Task.Delay(30);
                checks["originalForegroundRestored"] = DesktopInput.GetForegroundWindow() == foreground;
            }
            else checks["originalForegroundRestored"] = foreground == 0;
            report["elapsedMilliseconds"] = elapsed.ElapsedMilliseconds;
            report["passed"] = stage == "completed" && checks.Values.All(value => value);
            if (output is not null)
            {
                try { await File.WriteAllTextAsync(Path.Combine(output, "hotkey-report.json"), JsonSerializer.Serialize(report, JsonOptions)); }
                catch { report["passed"] = false; }
            }
        }
        return report["passed"] is true ? 0 : 1;
    }

    public static async Task<int> RunAsync(string outputDirectory, Dispatcher dispatcher)
    {
        dispatcher.VerifyAccess();
        var checks = new Dictionary<string, bool>();
        var report = new Dictionary<string, object?>
        {
            ["mode"] = "isolated-desktop-integration", ["utc"] = DateTimeOffset.UtcNow,
            ["networkUsed"] = false, ["microphoneUsed"] = false, ["userWindowContentsRead"] = false,
            ["clipboardDataSerialized"] = false, ["checks"] = checks
        };
        var foreground = DesktopInput.GetForegroundWindow();
        report["initialForegroundAvailable"] = foreground != 0;
        report["userInteractive"] = Environment.UserInteractive;
        var stopwatch = Stopwatch.StartNew();
        Window? ownerWindow = null;
        Process? child = null;
        SelectionBridge? bridge = null;
        WindowsHotkeyService? firstHotkeys = null;
        WindowsHotkeyService? secondHotkeys = null;
        ClipboardSnapshot? originalClipboard = null;
        HashSet<uint>? originalFormats = null;
        nint ownerHwnd = 0;
        var clipboardTouched = false;
        uint originalSequence = 0;
        var originalClipboardRestored = false;
        var targetStopped = true;
        var stage = "prepare";
        string? output = null;
        string? targetDirectory = null;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            output = Path.GetFullPath(outputDirectory);
            Directory.CreateDirectory(output);
            targetDirectory = Path.Combine(output, $"desktop-run-{Guid.NewGuid():N}");
            Directory.CreateDirectory(targetDirectory);
            ownerWindow = CreateWindow("DesignOps · проверка интеграции", 650, 360,
                new TextBlock { Text = "Проверяется только соседнее тестовое окно.\nБуфер обмена и фокус будут восстановлены.",
                    Margin = new Thickness(20), TextWrapping = TextWrapping.Wrap });
            ownerWindow.ShowActivated = false;
            ownerWindow.Show();
            ownerHwnd = new WindowInteropHelper(ownerWindow).Handle;

            stage = "save-original-clipboard";
            await ClipboardRetryAsync(() =>
            {
                using var open = ClipboardAccess.Open(ownerHwnd);
                // Take must run while open and BEFORE any call that empties the clipboard.
                originalClipboard?.Dispose();
                originalClipboard = null;
                originalClipboard = ClipboardSnapshot.Take();
                originalFormats = GetFormats();
                originalSequence = ClipboardAccess.Sequence;
            }, deadline.Token);
            checks["originalAllFormatsSnapshotTaken"] = originalClipboard is not null;

            stage = "start-owned-target";
            child = StartTarget(targetDirectory);
            targetStopped = false;
            var ready = await WaitForStateAsync(targetDirectory, state => state.Ready && state.ProcessId == child.Id && state.KnownSynthetic && state.Text == InitialText,
                TimeSpan.FromSeconds(5), deadline.Token);
            var target = new TargetIdentity(child.Id, new nint(ready.Window));
            CheckTarget(target, child);
            checks["targetUsesSeparateOwnedProcess"] = child.Id != Environment.ProcessId;
            report["focusAcquisition"] = await FocusTargetAsync(target, child, deadline.Token);
            bridge = new SelectionBridge(dispatcher);
            GuardInput(target, child);
            bridge.RememberTarget();
            checks["targetRemembered"] = bridge.HasTarget;

            var htmlFormat = RegisterClipboardFormat("HTML Format");
            if (htmlFormat == 0) throw new ExternalException("Cannot register test format.");
            var html = CreateSyntheticHtml();
            stage = "seed-rich-clipboard";
            await SeedRichClipboardAsync(ownerHwnd, htmlFormat, html, () =>
            {
                if (ClipboardAccess.Sequence != originalSequence)
                    throw new InvalidOperationException("Clipboard changed since snapshot; test aborted before mutation.");
                clipboardTouched = true;
            }, deadline.Token);
            checks["syntheticRichClipboardPrepared"] = await RichClipboardMatchesAsync(ownerHwnd, htmlFormat, html, deadline.Token);

            stage = "capture";
            GuardInput(target, child);
            var captured = await bridge.CaptureAsync(deadline.Token);
            report["captureDiagnosticCode"] = captured.DiagnosticCode;
            checks["selectionCaptureAcknowledged"] = captured.Success && captured.Text == InitialText;
            checks["capturePreservedRichClipboard"] = await RichClipboardMatchesAsync(ownerHwnd, htmlFormat, html, deadline.Token);

            stage = "pre-cancelled-input";
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                GuardInput(target, child);
                var captureCancelled = await bridge.CaptureAsync(cancelled.Token);
                var pasteCancelled = await bridge.PasteAsync(PastedText, cancelled.Token);
                var unicodeCancelled = await bridge.DirectUnicodeAsync(UnicodeSuffix, cancelled.Token);
                checks["preCancelledCommandsRejected"] = !captureCancelled.Success && !pasteCancelled.Success && !unicodeCancelled.Success;
            }
            checks["preCancellationPreservedTarget"] = (await ReadStateAsync(targetDirectory)).Text == InitialText;
            checks["preCancellationPreservedRichClipboard"] = await RichClipboardMatchesAsync(ownerHwnd, htmlFormat, html, deadline.Token);

            stage = "cancel-inflight-capture";
            GuardInput(target, child);
            using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token))
            {
                var captureStartSequence = ClipboardAccess.Sequence;
                var operation = bridge.CaptureAsync(cancellation.Token);
                var observedCopy = false;
                try
                {
                    // Cancel only after the OWN target has processed Ctrl+C. This checks the
                    // real restore path between input delivery and the first clipboard read.
                    while (!operation.IsCompleted && !deadline.IsCancellationRequested)
                    {
                        if (ClipboardAccess.Sequence != captureStartSequence && DesktopInput.ProcessId(ClipboardAccess.Owner) == target.ProcessId)
                        {
                            observedCopy = true;
                            cancellation.Cancel();
                            break;
                        }
                        await Task.Delay(2, deadline.Token);
                    }
                    var cancelledCapture = await operation;
                    checks["inflightCaptureCancellationExercised"] = observedCopy && !cancelledCapture.Success;
                }
                finally
                {
                    // A polling timeout must not leave the bridge restoring its scratch
                    // snapshot after our outer cleanup has restored the user's clipboard.
                    cancellation.Cancel();
                    await operation;
                }
            }
            checks["inflightCancellationPreservedTarget"] = (await ReadStateAsync(targetDirectory)).Text == InitialText;
            checks["inflightCancellationPreservedRichClipboard"] = await RichClipboardMatchesAsync(ownerHwnd, htmlFormat, html, deadline.Token);

            // Continue independent checks after a restoration assertion fails, but only
            // while the clipboard is still owned by one of our two test processes.
            await SeedRichClipboardAsync(ownerHwnd, htmlFormat, html, () =>
            {
                RequireOwnedClipboard(child); // Check under the same open clipboard lock as the write.
                clipboardTouched = true;
            }, deadline.Token);
            stage = "paste";
            GuardInput(target, child);
            var pasted = await bridge.PasteAsync(PastedText, deadline.Token);
            checks["pasteCommandAccepted"] = pasted.Success;
            report["pasteDiagnosticCode"] = pasted.DiagnosticCode;
            if (!pasted.Success) throw new HarnessFailure("paste-command-rejected");
            var pasteState = await WaitForStateAsync(targetDirectory, state => state.Text == PastedText,
                TimeSpan.FromSeconds(2), deadline.Token);
            checks["pasteAcknowledgedByTarget"] = pasted.Success && pasteState.Text == PastedText;
            checks["pastePreservedRichClipboard"] = await RichClipboardMatchesAsync(ownerHwnd, htmlFormat, html, deadline.Token);

            stage = "unicode-input";
            GuardInput(target, child);
            var typed = await bridge.DirectUnicodeAsync(UnicodeSuffix, deadline.Token);
            var unicodeState = await WaitForStateAsync(targetDirectory, state => state.Text == PastedText + UnicodeSuffix,
                TimeSpan.FromSeconds(2), deadline.Token);
            checks["directUnicodeAcknowledgedByTarget"] = typed.Success && unicodeState.Text == PastedText + UnicodeSuffix;
            checks["directUnicodePreservedRichClipboard"] = await RichClipboardMatchesAsync(ownerHwnd, htmlFormat, html, deadline.Token);

            stage = "hotkey-registration";
            var gesture = new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x87); // F24
            firstHotkeys = new WindowsHotkeyService(preventAutoRepeat: true);
            secondHotkeys = new WindowsHotkeyService(preventAutoRepeat: true);
            var firstDelivered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondDelivered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            checks["hotkeyRegistered"] = firstHotkeys.RegisterHotkey(31000, gesture.Modifiers, gesture.VirtualKey,
                () => firstDelivered.TrySetResult(true));
            if (!checks["hotkeyRegistered"]) throw new InvalidOperationException("Test hotkey is unavailable.");
            checks["hotkeyCollisionDetected"] = !secondHotkeys.RegisterHotkey(31001, gesture.Modifiers, gesture.VirtualKey,
                () => secondDelivered.TrySetResult(true));
            if (!checks["hotkeyCollisionDetected"]) throw new InvalidOperationException("Hotkey collision was not rejected.");
            GuardInput(target, child);
            DesktopInput.SendGesture(gesture);
            checks["hotkeyDeliveredFromRealInput"] = await AwaitSignalAsync(firstDelivered.Task, deadline.Token);
            firstHotkeys.UnregisterHotkey(31000);
            checks["hotkeyReleasedAndReregistered"] = secondHotkeys.RegisterHotkey(31001, gesture.Modifiers, gesture.VirtualKey,
                () => secondDelivered.TrySetResult(true));
            if (!checks["hotkeyReleasedAndReregistered"]) throw new InvalidOperationException("Test hotkey was not released.");
            GuardInput(target, child);
            DesktopInput.SendGesture(gesture);
            checks["reregisteredHotkeyDeliveredFromRealInput"] = await AwaitSignalAsync(secondDelivered.Task, deadline.Token);
            secondHotkeys.UnregisterHotkey(31001);
            stage = "completed";
        }
        catch (Exception ex)
        {
            // No raw messages, stacks or arbitrary Exception.Data fields are persisted.
            report["failure"] = FailureReport(stage, ex);
        }
        finally
        {
            deadline.Cancel();
            if (bridge is not null) await bridge.WaitForIdleAsync();
            // Restore before destroying the clipboard-owner windows or target process.
            if (originalClipboard is not null)
            {
                try
                {
                    if (clipboardTouched)
                    {
                        await ClipboardRetryAsync(() =>
                        {
                            using var open = ClipboardAccess.Open(ownerHwnd);
                            // Do not overwrite a new clipboard selection made by the user during the test.
                            RequireOwnedClipboard(child);
                            originalClipboard.Restore();
                            originalClipboardRestored = originalFormats!.SetEquals(GetFormats());
                        }, CancellationToken.None);
                    }
                    else originalClipboardRestored = true;
                }
                catch (Exception ex)
                {
                    report["clipboardCleanupFailureType"] = ex.GetType().Name;
                    report["clipboardCleanupFailure"] = FailureReport("restore-original-clipboard", ex);
                }
                finally { originalClipboard.Dispose(); }
            }
            else originalClipboardRestored = !clipboardTouched;
            try { firstHotkeys?.Dispose(); secondHotkeys?.Dispose(); checks["hotkeyServicesDisposed"] = true; }
            catch (Exception ex) { checks["hotkeyServicesDisposed"] = false; report["hotkeyCleanupFailureType"] = ex.GetType().Name; }
            try { bridge?.Dispose(); }
            catch (Exception ex) { report["bridgeCleanupFailureType"] = ex.GetType().Name; }
            if (child is not null)
            {
                try
                {
                    if (targetDirectory is not null) await File.WriteAllTextAsync(Path.Combine(targetDirectory, StopFile), "stop");
                    using var stopDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    try { await child.WaitForExitAsync(stopDeadline.Token); }
                    catch (OperationCanceledException)
                    {
                        // This Process came directly from StartTarget; never discover or kill by name.
                        if (!child.HasExited) child.Kill();
                        using var killedDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        await child.WaitForExitAsync(killedDeadline.Token);
                        report["ownedTargetRequiredTermination"] = true;
                    }
                    targetStopped = child.HasExited;
                    checks["ownedTargetExitedCleanly"] = targetStopped && child.ExitCode == 0;
                }
                catch (Exception ex) { report["targetCleanupFailureType"] = ex.GetType().Name; }
                finally { child.Dispose(); }
            }
            try { ownerWindow?.Close(); }
            catch (Exception ex) { report["windowCleanupFailureType"] = ex.GetType().Name; }
            checks["originalClipboardRestoredAllFormats"] = originalClipboardRestored;
            checks["ownedTargetStopped"] = targetStopped;
            if (foreground != 0 && DesktopInput.IsWindow(foreground))
            {
                DesktopInput.SetForegroundWindow(foreground);
                for (var i = 0; i < 10 && DesktopInput.GetForegroundWindow() != foreground; i++) await Task.Delay(30);
                checks["originalForegroundRestored"] = DesktopInput.GetForegroundWindow() == foreground;
            }
            else checks["originalForegroundRestored"] = foreground == 0;
            report["elapsedMilliseconds"] = stopwatch.ElapsedMilliseconds;
            report["passed"] = stage == "completed" && checks.Values.All(value => value) && !report.Keys.Any(key => key.EndsWith("FailureType", StringComparison.Ordinal));
            if (output is not null)
            {
                try { await File.WriteAllTextAsync(Path.Combine(output, "desktop-report.json"), JsonSerializer.Serialize(report, JsonOptions)); }
                catch { report["passed"] = false; }
            }
        }
        return report["passed"] is true ? 0 : 1;
    }

    public static async Task<int> RunTargetAsync(string outputDirectory, Dispatcher dispatcher)
    {
        dispatcher.VerifyAccess();
        var output = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(output);
        var editor = new TextBox { Text = InitialText, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(18), FontSize = 18 };
        var window = CreateWindow("DesignOps · синтетическое поле", 100, 100, editor);
        window.Width = 520;
        window.Height = 220;
        var closed = false;
        window.Closed += (_, _) => closed = true;
        var dirty = true;
        editor.TextChanged += (_, _) => dirty = true;
        window.Show();
        var hwnd = new WindowInteropHelper(window).Handle;
        window.Activate();
        editor.Focus();
        Keyboard.Focus(editor);
        editor.SelectAll();
        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var lifetime = Stopwatch.StartNew();
        try
        {
            while (!closed && lifetime.Elapsed < TimeSpan.FromSeconds(25) && !File.Exists(Path.Combine(output, StopFile)))
            {
                if (dirty)
                {
                    dirty = false;
                    // Only exact allowlisted synthetic values can ever leave this process.
                    var known = IsSyntheticText(editor.Text);
                    var state = new TargetState(Environment.ProcessId, hwnd.ToInt64(), true,
                        known ? editor.Text : null, known);
                    await WriteStateAsync(output, state);
                }
                await Task.Delay(20);
            }
            return 0;
        }
        finally { if (!closed) window.Close(); }
    }

    private static Window CreateWindow(string title, double left, double top, UIElement content) => new()
    {
        Title = title, Width = 420, Height = 180, Left = left, Top = top,
        WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false,
        ResizeMode = ResizeMode.NoResize, Content = content, Topmost = false
    };

    private static Process StartTarget(string directory)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("No executable path.");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Assembly.GetEntryAssembly()?.Location ?? throw new InvalidOperationException("No assembly path."));
        start.ArgumentList.Add("--desktop-test-target");
        start.ArgumentList.Add(directory);
        return Process.Start(start) ?? throw new InvalidOperationException("Target did not start.");
    }

    private static async Task<string> FocusTargetAsync(TargetIdentity target, Process child, CancellationToken token)
    {
        CheckTarget(target, child);
        if (!IsWindowVisible(target.Window)) throw new HarnessFailure("owned-target-not-visible");
        if (IsIconic(target.Window)) throw new HarnessFailure("owned-target-minimized");
        DesktopInput.SetForegroundWindow(target.Window);
        for (var i = 0; i < 30; i++)
        {
            CheckTarget(target, child);
            if (DesktopInput.GetForegroundWindow() == target.Window && DesktopInput.ModifiersReleased()) return "direct";
            await Task.Delay(30, token);
        }
        if (!DesktopInput.ModifiersReleased()) throw new HarnessFailure("keyboard-modifiers-not-released");

        // A background process may not activate a window directly. A real, exclusively
        // registered hotkey provides the same activation entry point as the product.
        // There is no AttachThreadInput, Alt-key trick or input directed at a user field.
        const int activationId = 30998;
        var gesture = new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x87);
        using var activationHotkey = new WindowsHotkeyService(preventAutoRepeat: true);
        var delivered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!activationHotkey.RegisterHotkey(activationId, gesture.Modifiers, gesture.VirtualKey, () =>
        {
            try
            {
                CheckTarget(target, child);
                DesktopInput.SetForegroundWindow(target.Window);
                delivered.TrySetResult(true);
            }
            catch (Exception) { delivered.TrySetResult(false); }
        })) throw new HarnessFailure("activation-hotkey-unavailable");
        try
        {
            token.ThrowIfCancellationRequested();
            CheckTarget(target, child);
            if (!DesktopInput.ModifiersReleased()) throw new HarnessFailure("keyboard-modifiers-not-released");
            // Registration succeeded first: Windows routes F24 to our own listener.
            DesktopInput.SendGesture(gesture);
            if (!await AwaitSignalAsync(delivered.Task, token)) throw new HarnessFailure("activation-hotkey-not-delivered");
            for (var i = 0; i < 30; i++)
            {
                CheckTarget(target, child);
                if (DesktopInput.GetForegroundWindow() == target.Window && DesktopInput.ModifiersReleased()) return "registered-hotkey";
                await Task.Delay(30, token);
            }
            throw new HarnessFailure(DesktopInput.GetForegroundWindow() != target.Window
                ? "owned-target-foreground-denied-after-hotkey" : "keyboard-modifiers-not-released");
        }
        finally { activationHotkey.UnregisterHotkey(activationId); }
    }

    private static void CheckTarget(TargetIdentity target, Process child)
    {
        if (child.HasExited) throw new HarnessFailure("owned-target-exited");
        if (child.Id != target.ProcessId || target.ProcessId == Environment.ProcessId)
            throw new HarnessFailure("owned-target-process-mismatch");
        if (target.Window == 0 || !DesktopInput.IsWindow(target.Window))
            throw new HarnessFailure("owned-target-window-invalid");
        if (DesktopInput.ProcessId(target.Window) != target.ProcessId)
            throw new HarnessFailure("owned-target-window-process-mismatch");
    }

    private static void GuardInput(TargetIdentity target, Process child)
    {
        CheckTarget(target, child);
        if (DesktopInput.GetForegroundWindow() != target.Window) throw new HarnessFailure("owned-target-focus-changed");
        if (!DesktopInput.ModifiersReleased()) throw new HarnessFailure("keyboard-modifiers-not-released");
    }

    private static void RequireOwnedClipboard(Process? child)
    {
        var pid = DesktopInput.ProcessId(ClipboardAccess.Owner);
        if (pid != Environment.ProcessId && (child is null || child.HasExited || pid != child.Id))
            throw new InvalidOperationException("Clipboard changed outside the harness; it was left untouched.");
    }

    private static async Task<bool> AwaitSignalAsync(Task<bool> signal, CancellationToken token)
    {
        var winner = await Task.WhenAny(signal, Task.Delay(1200, token));
        token.ThrowIfCancellationRequested();
        return winner == signal && await signal;
    }

    private static async Task<TargetState> ReadStateAsync(string directory)
    {
        var path = Path.Combine(directory, StateFile);
        if (!File.Exists(path) || new FileInfo(path).Length > 8192) return new(0, 0, false, null, false);
        try
        {
            // Permit the target to atomically replace its state while this reader holds
            // the previous snapshot open (the Windows default sharing mode does not).
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
            if (stream.Length > 8192) return new(0, 0, false, null, false);
            return await JsonSerializer.DeserializeAsync<TargetState>(stream) ?? new(0, 0, false, null, false);
        }
        catch (JsonException) { return new(0, 0, false, null, false); }
        catch (IOException) { return new(0, 0, false, null, false); }
    }

    private static async Task<TargetState> WaitForStateAsync(string directory, Func<TargetState, bool> predicate, TimeSpan timeout, CancellationToken token)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < timeout)
        {
            token.ThrowIfCancellationRequested();
            var state = await ReadStateAsync(directory);
            if (predicate(state)) return state;
            await Task.Delay(25, token);
        }
        throw new TimeoutException("Owned target acknowledgement timed out.");
    }

    private static async Task WriteStateAsync(string directory, TargetState state)
    {
        var path = Path.Combine(directory, StateFile);
        var temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(temporary, path, overwrite: true);
    }

    private static bool IsSyntheticText(string value) => value == InitialText || value == PastedText || value == PastedText + UnicodeSuffix;

    private static async Task ClipboardRetryAsync(Action action, CancellationToken token)
    {
        for (var i = 0; ; i++)
        {
            token.ThrowIfCancellationRequested();
            try { action(); return; }
            catch (ExternalException) when (i < 7) { await Task.Delay(40, token); }
        }
    }

    private static async Task SeedRichClipboardAsync(nint hwnd, uint htmlFormat, byte[] html, Action beforeMutation, CancellationToken token)
    {
        await ClipboardRetryAsync(() =>
        {
            using var open = ClipboardAccess.Open(hwnd);
            beforeMutation();
            ClipboardAccess.SetText(ClipboardText);
            SetBytes(htmlFormat, html);
        }, token);
    }

    private static async Task<bool> RichClipboardMatchesAsync(nint hwnd, uint htmlFormat, byte[] html, CancellationToken token)
    {
        var matches = false;
        await ClipboardRetryAsync(() =>
        {
            using var open = ClipboardAccess.Open(hwnd);
            // Read only scratch data whose owner is this harness (bridge restores into this PID).
            if (DesktopInput.ProcessId(ClipboardAccess.Owner) != Environment.ProcessId) return;
            matches = ClipboardAccess.ReadText() == ClipboardText && BytesMatch(htmlFormat, html);
        }, token);
        return matches;
    }

    private static HashSet<uint> GetFormats()
    {
        var formats = new HashSet<uint>();
        uint format = 0;
        while (true)
        {
            Marshal.SetLastPInvokeError(0);
            format = ClipboardAccess.EnumClipboardFormats(format);
            if (format == 0)
            {
                if (Marshal.GetLastPInvokeError() != 0) throw new ExternalException("Format enumeration failed.");
                return formats;
            }
            if (!formats.Add(format) || formats.Count > 128) throw new InvalidOperationException("Unexpected clipboard formats.");
        }
    }

    private static byte[] CreateSyntheticHtml()
    {
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string prefix = "<html><body><!--StartFragment-->";
        const string fragment = "<b>DesignOps synthetic clipboard</b>";
        const string suffix = "<!--EndFragment--></body></html>";
        var startHtml = Encoding.UTF8.GetByteCount(string.Format(System.Globalization.CultureInfo.InvariantCulture, header, 0, 0, 0, 0));
        var startFragment = startHtml + Encoding.UTF8.GetByteCount(prefix);
        var endFragment = startFragment + Encoding.UTF8.GetByteCount(fragment);
        var endHtml = endFragment + Encoding.UTF8.GetByteCount(suffix);
        return Encoding.UTF8.GetBytes(string.Format(System.Globalization.CultureInfo.InvariantCulture, header,
            startHtml, endHtml, startFragment, endFragment) + prefix + fragment + suffix + '\0');
    }

    private static void SetBytes(uint format, byte[] bytes)
    {
        var handle = GlobalAlloc(2, (nuint)bytes.Length);
        if (handle == 0) throw new ExternalException("Test allocation failed.");
        try
        {
            var pointer = GlobalLock(handle);
            if (pointer == 0) throw new ExternalException("Test allocation lock failed.");
            try { Marshal.Copy(bytes, 0, pointer, bytes.Length); }
            finally { GlobalUnlock(handle); }
            if (ClipboardAccess.SetClipboardData(format, handle) == 0) throw new ExternalException("Test format write failed.");
            handle = 0;
        }
        finally { if (handle != 0) ClipboardAccess.GlobalFree(handle); }
    }

    private static bool BytesMatch(uint format, byte[] expected)
    {
        var handle = ClipboardAccess.GetClipboardData(format);
        if (handle == 0 || ClipboardAccess.GlobalSize(handle) < (nuint)expected.Length) return false;
        var pointer = GlobalLock(handle);
        if (pointer == 0) throw new ExternalException("Test format read failed.");
        try
        {
            var actual = new byte[expected.Length];
            Marshal.Copy(pointer, actual, 0, actual.Length);
            return actual.AsSpan().SequenceEqual(expected);
        }
        finally { GlobalUnlock(handle); }
    }

    private static IReadOnlyDictionary<string, object?> FailureReport(string stage, Exception exception)
    {
        var result = new Dictionary<string, object?>
        {
            ["stage"] = stage, ["type"] = exception.GetType().Name,
            ["code"] = exception is HarnessFailure failure ? failure.Code : "unclassified"
        };
        Exception? current = exception;
        for (var depth = 0; depth < 8 && current is not null; depth++, current = current.InnerException)
        {
            if (current.Data["ClipboardFailureCode"] is not string code || !ClipboardFailure.AllowedCodes.Contains(code)) continue;
            result["code"] = code;
            if (current.Data["ClipboardFailureStage"] is string clipboardStage && ClipboardFailure.AllowedStages.Contains(clipboardStage))
                result["clipboardStage"] = clipboardStage;
            if (current.Data["ClipboardFailureFormat"] is uint format && format <= ushort.MaxValue)
                result["clipboardFormat"] = format;
            if (current.Data["ClipboardFailureNativeError"] is int error && error >= 0)
                result["nativeError"] = error;
            if (current.Data["ClipboardFailureZeroSizedMemory"] is bool zeroSizedMemory)
                result["zeroSizedMemory"] = zeroSizedMemory;
            break;
        }
        return result;
    }

    private sealed record TargetIdentity(int ProcessId, nint Window);
    private sealed record TargetState(int ProcessId, long Window, bool Ready, string? Text, bool KnownSynthetic);
    private sealed class HarnessFailure(string code) : InvalidOperationException
    {
        public string Code { get; } = code;
    }
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string format);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint handle);
}
