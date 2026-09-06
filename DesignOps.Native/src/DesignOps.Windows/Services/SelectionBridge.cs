using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;
using DesignOps.Core.Contracts;
using DesignOps.Core.Settings;

namespace DesignOps.Windows.Services;

public sealed record SelectionResult(bool Success, string Text = "", string Message = "", string ProcessName = "", string DiagnosticCode = "");
public sealed record SelectionActionResult(bool Success, string Message = "", string DiagnosticCode = "");

/// <summary>Explicit desktop operations only. RememberTarget never reads the clipboard.</summary>
public sealed class SelectionBridge : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly HwndSource _owner;
    private Target? _target;
    private bool _disposed;
    private sealed record Target(nint Window, uint ProcessId, string ProcessName, nint Focus);
    private sealed record PendingCopy(uint ProcessId, long SentAt);

    public SelectionBridge(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _owner = dispatcher.Invoke(() => new HwndSource(new HwndSourceParameters("DesignOpsClipboardOwner")
        { WindowStyle = 0, ParentWindow = new nint(-3) }));
    }

    public string TargetProcessName => _target?.ProcessName ?? "";
    public bool HasTarget => _target is { } target && IsValid(target);

    public void RememberTarget()
    {
        _dispatcher.VerifyAccess();
        var hwnd = DesktopInput.GetForegroundWindow();
        var pid = DesktopInput.ProcessId(hwnd);
        if (hwnd == 0 || pid == 0 || pid == Environment.ProcessId) return;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            _target = new(hwnd, pid, process.ProcessName, DesktopInput.FocusedWindow(hwnd));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { _target = null; }
    }

    public async Task<SelectionResult> CaptureAsync(CancellationToken cancellationToken = default)
    {
        if (!await EnterAsync(cancellationToken)) return new(false, Message: "Другая команда ещё выполняется или отменена.");
        ClipboardSnapshot? snapshot = null;
        uint ownedSequence = 0;
        PendingCopy? pendingCopy = null;
        try
        {
            var target = _target;
            var error = await PrepareTargetAsync(target, cancellationToken);
            if (error is not null) return new(false, Message: error);
            var sentinel = "DesignOps capture " + Guid.NewGuid().ToString("N");
            await WithClipboardAsync(() =>
            {
                snapshot = ClipboardSnapshot.Take(); // Materialize every format before the first write.
                try { ownedSequence = ClipboardAccess.SetText(sentinel); }
                finally { if (ClipboardAccess.Owner == _owner.Handle) ownedSequence = ClipboardAccess.Sequence; }
                return true;
            }, () => RequireTarget(target!, cancellationToken), cancellationToken, () =>
            {
                var completedSequence = ClipboardAccess.Sequence;
                if (ClipboardAccess.Owner == _owner.Handle) ownedSequence = completedSequence;
            });

            await _dispatcher.InvokeAsync(() =>
            {
                RequireTarget(target!, cancellationToken);
                DesktopInput.SendGesture(new(HotkeyModifiers.Control, 0x43));
                // Record delivery inside the dispatch callback: cancellation may win before its await resumes.
                pendingCopy = new(target!.ProcessId, Stopwatch.GetTimestamp());
            }, DispatcherPriority.Normal, cancellationToken);
            for (var attempt = 0; attempt < 20; attempt++)
            {
                await Task.Delay(45, cancellationToken);
                var read = await WithClipboardAsync(() =>
                {
                    if (ClipboardAccess.Sequence == ownedSequence) return (Text: (string?)null, Sequence: 0u);
                    // A clipboard write by another process must never be mistaken for Ctrl+C.
                    if (DesktopInput.ProcessId(ClipboardAccess.Owner) != target!.ProcessId)
                    {
                        pendingCopy = null; // Once an unrelated writer is observed, never adopt a later write.
                        throw new InvalidOperationException("Буфер изменило другое приложение. Выделение не захвачено.");
                    }
                    ownedSequence = ClipboardAccess.Sequence;
                    pendingCopy = null;
                    var text = ClipboardAccess.ReadText();
                    return (Text: text, Sequence: ClipboardAccess.Sequence);
                }, () => RequireTarget(target!, cancellationToken), cancellationToken);
                if (read.Sequence == 0) continue;
                ownedSequence = read.Sequence;
                if (string.IsNullOrEmpty(read.Text) || read.Text == sentinel)
                    return new(false, Message: "Выделите текст в исходном приложении.", ProcessName: target!.ProcessName);
                return new(true, read.Text, "Выделение получено.", target!.ProcessName);
            }
            return new(false, Message: "Приложение не скопировало новое выделение. Старый буфер не использован.");
        }
        catch (OperationCanceledException) { return new(false, Message: "Захват отменён."); }
        catch (Exception ex) when (IsExpected(ex)) { return new(false, Message: ex.Message, DiagnosticCode: DiagnosticCode(ex)); }
        finally
        {
            try { if (snapshot is not null) await RestoreAsync(snapshot, ownedSequence, pendingCopy); }
            finally { DesktopInput.Gate.Release(); }
        }
    }

    public async Task<SelectionActionResult> PasteAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text) || text.Length > ClipboardAccess.MaximumTextChars) return new(false, "Нет текста для вставки или превышен лимит 1 млн символов.", "paste-text-invalid");
        if (!await EnterAsync(cancellationToken)) return new(false, "Другая команда ещё выполняется или отменена.", "desktop-command-unavailable");
        ClipboardSnapshot? snapshot = null;
        uint ownedSequence = 0;
        try
        {
            var target = _target;
            var error = await PrepareTargetAsync(target, cancellationToken);
            if (error is not null) return new(false, error, "paste-target-unavailable");
            await WithClipboardAsync(() =>
            {
                snapshot = ClipboardSnapshot.Take();
                try { ownedSequence = ClipboardAccess.SetText(text); }
                finally { if (ClipboardAccess.Owner == _owner.Handle) ownedSequence = ClipboardAccess.Sequence; }
                return true;
            }, () => RequireTarget(target!, cancellationToken), cancellationToken, () =>
            {
                // CloseClipboard can synthesize additional formats and advance the sequence.
                // Observe the completed write before yielding; a different owner's write is never adopted.
                var completedSequence = ClipboardAccess.Sequence;
                if (ClipboardAccess.Owner == _owner.Handle) ownedSequence = completedSequence;
            });
            await _dispatcher.InvokeAsync(() =>
            {
                RequireTarget(target!, cancellationToken);
                if (ClipboardAccess.Sequence != ownedSequence) throw new InvalidOperationException("Буфер изменился. Вставка отменена.");
                DesktopInput.SendGesture(new(HotkeyModifiers.Control, 0x56));
            }, DispatcherPriority.Normal, cancellationToken);
            // Input delivery is not a cross-application acknowledgement. Keep data alive while the target handles it.
            await Task.Delay(350, cancellationToken);
            await _dispatcher.InvokeAsync(() => RequireTarget(target!, cancellationToken));
            return new(true, $"Команда вставки передана в {target!.ProcessName}. Проверьте результат в приложении.", "paste-command-sent");
        }
        catch (OperationCanceledException) { return new(false, "Команда отменена. Если ввод уже передан, проверьте исходное приложение.", "paste-cancelled"); }
        catch (Exception ex) when (IsExpected(ex))
        {
            return new(false, ex.Message, DiagnosticCode(ex));
        }
        finally
        {
            try { if (snapshot is not null) await RestoreAsync(snapshot, ownedSequence); }
            finally { DesktopInput.Gate.Release(); }
        }
    }

    public async Task<SelectionResult> ReadClipboardAsync(CancellationToken cancellationToken = default)
    {
        if (!await EnterAsync(cancellationToken)) return new(false, Message: "Другая команда ещё выполняется или отменена.");
        try
        {
            return await WithClipboardAsync(() =>
            {
                var text = ClipboardAccess.ReadText();
                return string.IsNullOrEmpty(text) ? new SelectionResult(false, Message: "В буфере нет текста.") : new SelectionResult(true, text, ProcessName: TargetProcessName);
            }, cancellationToken.ThrowIfCancellationRequested, cancellationToken);
        }
        catch (OperationCanceledException) { return new(false, Message: "Чтение отменено."); }
        catch (Exception ex) when (IsExpected(ex)) { return new(false, Message: ex.Message); }
        finally { DesktopInput.Gate.Release(); }
    }

    public async Task<SelectionActionResult> DirectUnicodeAsync(string text, CancellationToken cancellationToken = default)
    {
        if (!DesktopInput.ValidUnicode(text) || text.Length > 4096) return new(false, "Некорректный или слишком длинный текст для прямого ввода.");
        if (!await EnterAsync(cancellationToken)) return new(false, "Другая команда ещё выполняется или отменена.");
        try
        {
            var target = _target;
            var error = await PrepareTargetAsync(target, cancellationToken);
            if (error is not null) return new(false, error);
            await _dispatcher.InvokeAsync(() =>
            {
                RequireTarget(target!, cancellationToken);
                DesktopInput.SendUnicode(text);
            }, DispatcherPriority.Normal, cancellationToken);
            return new(true, $"Символ передан в {target!.ProcessName}.");
        }
        catch (OperationCanceledException) { return new(false, "Ввод отменён."); }
        catch (Exception ex) when (IsExpected(ex)) { return new(false, ex.Message); }
        finally { DesktopInput.Gate.Release(); }
    }

    /// <summary>Call after stopping new UI commands, before shutting down the dispatcher or disposing this bridge.</summary>
    public async Task WaitForIdleAsync(CancellationToken cancellationToken = default)
    {
        await DesktopInput.Gate.WaitAsync(cancellationToken);
        DesktopInput.Gate.Release();
    }

    /// <summary>Explicit Windows voice typing shortcut; does not start a DesignOps/backend recording.</summary>
    public async Task<SelectionActionResult> OpenSystemDictationAsync(CancellationToken cancellationToken = default)
    {
        if (!await EnterAsync(cancellationToken)) return new(false, "Другая команда ещё выполняется или отменена.");
        try
        {
            var target = _target;
            var error = await PrepareTargetAsync(target, cancellationToken);
            if (error is not null) return new(false, error);
            await SendGestureAsync(target!, new(HotkeyModifiers.Win, 0x48), cancellationToken);
            return new(true, "Сочетание Win+H передано Windows. Проверьте панель голосового ввода в исходном приложении.");
        }
        catch (OperationCanceledException) { return new(false, "Открытие голосового ввода отменено."); }
        catch (Exception ex) when (IsExpected(ex)) { return new(false, ex.Message); }
        finally { DesktopInput.Gate.Release(); }
    }

    private async Task<bool> EnterAsync(CancellationToken token)
    {
        if (_disposed) return false;
        try { return await DesktopInput.Gate.WaitAsync(0, token); }
        catch (OperationCanceledException) { return false; }
    }

    private async Task<string?> PrepareTargetAsync(Target? target, CancellationToken token)
    {
        if (target is null || !IsValid(target)) return "Сначала выберите текстовое поле в другом приложении и вызовите DesignOps.";
        var canActivate = await _dispatcher.InvokeAsync(() =>
        {
            var foreground = DesktopInput.GetForegroundWindow();
            if (foreground == target.Window) return true;
            // An explicit action may return from our own UI, never steal focus from a third app.
            if (DesktopInput.ProcessId(foreground) != Environment.ProcessId) return false;
            return DesktopInput.SetForegroundWindow(target.Window);
        }, DispatcherPriority.Normal, token);
        if (!canActivate) return "Фокус перешёл в другое приложение. Повторно выберите исходное поле.";
        for (var attempt = 0; attempt < 30; attempt++)
        {
            token.ThrowIfCancellationRequested();
            if (DesktopInput.GetForegroundWindow() != target.Window) return "Исходное приложение не получило фокус.";
            if (DesktopInput.ModifiersReleased()) return null;
            await Task.Delay(30, token);
        }
        return "Отпустите Ctrl, Alt, Shift и Win и повторите команду.";
    }

    private void RequireTarget(Target target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(target, _target) || !IsValid(target) || DesktopInput.GetForegroundWindow() != target.Window)
            throw new InvalidOperationException("Фокус или исходное приложение изменились. Ввод отменён.");
        if (target.Focus != 0 && DesktopInput.FocusedWindow(target.Window) != target.Focus)
            throw new InvalidOperationException("Поле ввода изменилось. Выберите его заново.");
        if (!DesktopInput.ModifiersReleased()) throw new InvalidOperationException("Отпустите клавиши-модификаторы и повторите команду.");
    }

    private Task SendGestureAsync(Target target, HotkeyGesture gesture, CancellationToken token) => _dispatcher.InvokeAsync(() =>
    { RequireTarget(target, token); DesktopInput.SendGesture(gesture); }, DispatcherPriority.Normal, token).Task;

    private static bool IsValid(Target target) => DesktopInput.IsWindow(target.Window) && DesktopInput.ProcessId(target.Window) == target.ProcessId;
    private static bool IsExpected(Exception ex) => ex is ExternalException or InvalidOperationException or System.Security.SecurityException;
    private static string DiagnosticCode(Exception ex)
    {
        if (ex.Data["ClipboardFailureCode"] is string code && ClipboardFailure.AllowedCodes.Contains(code)) return code;
        return ex.Message switch
        {
            "Буфер изменился. Вставка отменена." => "clipboard-changed-before-paste",
            "Буфер изменило другое приложение. Выделение не захвачено." => "clipboard-changed-by-other-process",
            "Фокус или исходное приложение изменились. Ввод отменён." => "target-window-changed",
            "Поле ввода изменилось. Выберите его заново." => "target-field-changed",
            "Отпустите клавиши-модификаторы и повторите команду." => "keyboard-modifiers-held",
            "Windows не передала ввод. Проверьте, не запущено ли целевое приложение от администратора." => "input-delivery-rejected",
            _ => "desktop-operation-rejected"
        };
    }

    private async Task<T> WithClipboardAsync<T>(Func<T> operation, Action guard, CancellationToken token, Action? afterClose = null)
    {
        var started = Stopwatch.GetTimestamp();
        var budget = TimeSpan.FromMilliseconds(240);
        while (true)
        {
            var opened = false;
            try
            {
                return await _dispatcher.InvokeAsync(() =>
                {
                    token.ThrowIfCancellationRequested();
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    guard();
                    T result;
                    using (var open = ClipboardAccess.Open(_owner.Handle))
                    {
                        opened = true;
                        guard();
                        // Snapshot/write failures never retry mutations or keyboard input.
                        result = operation();
                    }
                    afterClose?.Invoke();
                    return result;
                }, DispatcherPriority.Normal, token);
            }
            catch (ExternalException ex) when (!opened && ex.Data["ClipboardFailureCode"] is "clipboard-open-failed")
            {
                var remaining = budget - Stopwatch.GetElapsedTime(started);
                if (remaining <= TimeSpan.Zero) throw;
                await Task.Delay(remaining < TimeSpan.FromMilliseconds(30) ? remaining : TimeSpan.FromMilliseconds(30), token);
                if (Stopwatch.GetElapsedTime(started) >= budget) throw;
            }
        }
    }

    private async Task RestoreAsync(ClipboardSnapshot snapshot, uint sequence, PendingCopy? pendingCopy = null)
    {
        try
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    await _dispatcher.InvokeAsync(() =>
                    {
                        using var open = ClipboardAccess.Open(_owner.Handle);
                        // Ctrl+C may have completed before cancellation/focus loss prevented the first read.
                        // Adopt only that unobserved source-process write, within the capture's one-second budget.
                        // The owner and sequence are checked while the clipboard is locked; a third-party write wins.
                        if (sequence != 0 && ClipboardAccess.Sequence != sequence && pendingCopy is { } copy &&
                            Stopwatch.GetElapsedTime(copy.SentAt) <= TimeSpan.FromSeconds(1) &&
                            DesktopInput.ProcessId(ClipboardAccess.Owner) == copy.ProcessId)
                            sequence = ClipboardAccess.Sequence;
                        pendingCopy = null;
                        if (sequence != 0 && ClipboardAccess.Sequence == sequence)
                        {
                            try { snapshot.Restore(); }
                            finally { if (ClipboardAccess.Owner == _owner.Handle) sequence = ClipboardAccess.Sequence; }
                        }
                    });
                    return;
                }
                catch (ExternalException) when (attempt < 4) { await Task.Delay(50); }
            }
        }
        catch (Exception ex) when (IsExpected(ex))
        { throw new InvalidOperationException("Не удалось полностью восстановить исходный буфер обмена. Проверьте его содержимое; операция не считается завершённой.", ex); }
        finally { snapshot.Dispose(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _dispatcher.Invoke(_owner.Dispose);
    }
}

internal static class DesktopInput
{
    internal static readonly SemaphoreSlim Gate = new(1, 1);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    internal static uint ProcessId(nint hwnd) { GetWindowThreadProcessId(hwnd, out var pid); return pid; }
    internal static bool ModifiersReleased() => new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.All(key => (GetAsyncKeyState(key) & 0x8000) == 0);
    internal static nint FocusedWindow(nint hwnd)
    {
        var thread = GetWindowThreadProcessId(hwnd, out _);
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(thread, ref info) ? info.Focus : 0;
    }
    internal static bool ValidUnicode(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i])) { if (++i == text.Length || !char.IsLowSurrogate(text[i])) return false; }
            else if (char.IsLowSurrogate(text[i]) || text[i] == '\0') return false;
        }
        return true;
    }
    internal static void SendUnicode(string text)
    {
        var inputs = text.SelectMany(c => new[] { Key(0, c, 4), Key(0, c, 6) }).ToArray();
        SendChecked(inputs);
    }
    internal static void SendGesture(HotkeyGesture gesture)
    {
        var modifierKeys = new List<ushort>();
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Control)) modifierKeys.Add(0x11);
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Alt)) modifierKeys.Add(0x12);
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Shift)) modifierKeys.Add(0x10);
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Win)) modifierKeys.Add(0x5B);
        var inputs = modifierKeys.Select(vk => Key(vk)).ToList();
        inputs.Add(Key((ushort)gesture.VirtualKey)); inputs.Add(Key((ushort)gesture.VirtualKey, flags: 2));
        inputs.AddRange(modifierKeys.AsEnumerable().Reverse().Select(vk => Key(vk, flags: 2)));
        var sent = SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Input>());
        if (sent != inputs.Count)
        {
            // Release only modifiers that this batch pressed, never manufacture a held user key.
            var released = new List<Input>();
            if (sent == modifierKeys.Count + 1) released.Add(Key((ushort)gesture.VirtualKey, flags: 2));
            released.AddRange(modifierKeys.Take((int)Math.Min(sent, (uint)modifierKeys.Count)).Reverse().Select(vk => Key(vk, flags: 2)));
            if (released.Count > 0) SendInput((uint)released.Count, released.ToArray(), Marshal.SizeOf<Input>());
            throw new InvalidOperationException("Windows не передала ввод. Проверьте, не запущено ли целевое приложение от администратора.");
        }
    }
    private static void SendChecked(Input[] inputs)
    {
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (sent != inputs.Length)
        {
            if (sent % 2 == 1 && sent < inputs.Length) SendInput(1, [inputs[sent]], Marshal.SizeOf<Input>());
            throw new InvalidOperationException("Windows передала не весь текст. Проверьте исходное приложение; автоматический повтор отключён.");
        }
    }
    private static Input Key(ushort vk, char scan = '\0', uint flags = 0) => new() { Type = 1, Union = new() { Keyboard = new() { VirtualKey = vk, Scan = scan, Flags = flags } } };
    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public InputUnion Union; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public KeyboardInput Keyboard; [FieldOffset(0)] public MouseInput Mouse; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput { public ushort VirtualKey; public ushort Scan; public uint Flags; public uint Time; public nuint ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nuint ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct GuiThreadInfo { public uint Size, Flags; public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret; public int Left, Top, Right, Bottom; }
}

internal sealed class ClipboardAccess : IDisposable
{
    internal const int MaximumTextChars = 1_000_000;
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(nint hwnd);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] internal static extern nint SetClipboardData(uint format, nint data);
    [DllImport("user32.dll", SetLastError = true)] internal static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll", SetLastError = true)] internal static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] internal static extern nint GlobalFree(nint handle);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint handle);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern nuint GlobalSize(nint handle);
    internal static uint Sequence => GetClipboardSequenceNumber();
    internal static nint Owner => GetClipboardOwner();
    internal static ClipboardAccess Open(nint hwnd)
    {
        if (!OpenClipboard(hwnd)) throw ClipboardFailure.Tag(new ExternalException("Буфер обмена занят. Повторите команду."),
            "clipboard-open-failed", "open", nativeError: Marshal.GetLastPInvokeError());
        return new();
    }
    internal static string? ReadText()
    {
        var handle = GetClipboardData(13);
        if (handle == 0) return null;
        var bytes = GlobalSize(handle);
        if (bytes > (MaximumTextChars + 1) * 2u) throw ClipboardFailure.Tag(new InvalidOperationException("Текст в буфере превышает лимит 1 млн символов."),
            "clipboard-read-text-too-large", "read-text", 13);
        var ptr = GlobalLock(handle);
        if (ptr == 0) throw ClipboardFailure.Tag(new ExternalException("Не удалось прочитать текст буфера."),
            "clipboard-read-text-lock-failed", "read-text", 13);
        try { return Marshal.PtrToStringUni(ptr, (int)(bytes / 2))?.Split('\0')[0]; }
        finally { GlobalUnlock(handle); }
    }
    internal static uint SetText(string text)
    {
        var bytes = Encoding.Unicode.GetBytes(text + '\0');
        var handle = GlobalAlloc(2, (nuint)bytes.Length);
        if (handle == 0) throw ClipboardFailure.Tag(new ExternalException("Недостаточно памяти для буфера обмена."),
            "clipboard-write-allocation-failed", "write-text", 13, Marshal.GetLastPInvokeError());
        try
        {
            var ptr = GlobalLock(handle);
            if (ptr == 0) throw ClipboardFailure.Tag(new ExternalException("Не удалось подготовить буфер обмена."),
                "clipboard-write-lock-failed", "write-text", 13);
            try { Marshal.Copy(bytes, 0, ptr, bytes.Length); } finally { GlobalUnlock(handle); }
            if (!EmptyClipboard()) throw ClipboardFailure.Tag(new ExternalException("Не удалось записать буфер обмена."),
                "clipboard-write-empty-failed", "write-text", 13, Marshal.GetLastPInvokeError());
            if (SetClipboardData(13, handle) == 0) throw ClipboardFailure.Tag(new ExternalException("Не удалось записать буфер обмена."),
                "clipboard-write-set-failed", "write-text", 13, Marshal.GetLastPInvokeError());
            handle = 0; // OS owns the allocation after SetClipboardData.
            return Sequence;
        }
        finally { if (handle != 0) GlobalFree(handle); }
    }
    public void Dispose() => CloseClipboard();
}

/// <summary>Owns independent native copies, including rich formats. Unknown ownership formats fail before any mutation.</summary>
internal sealed class ClipboardSnapshot : IDisposable
{
    private readonly List<(uint Format, nint Handle)> _items = [];
    [DllImport("ole32.dll")] private static extern nint OleDuplicateData(nint source, ushort format, uint flags);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern nint CopyEnhMetaFile(nint source, string? path);
    [DllImport("gdi32.dll")] private static extern bool DeleteEnhMetaFile(nint handle);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    internal static ClipboardSnapshot Take()
    {
        var snapshot = new ClipboardSnapshot();
        try
        {
            ulong size = 0;
            uint format = 0;
            while (true)
            {
                Marshal.SetLastPInvokeError(0);
                format = ClipboardAccess.EnumClipboardFormats(format);
                if (format == 0)
                {
                    if (Marshal.GetLastPInvokeError() != 0) throw ClipboardFailure.Tag(new ExternalException("Не удалось перечислить форматы буфера."),
                        "clipboard-snapshot-enumeration-failed", "snapshot-take", nativeError: Marshal.GetLastPInvokeError());
                    break;
                }
                if (format == 0x80 || format is >= 0x200 and <= 0x2FF || snapshot._items.Count >= 128)
                    throw ClipboardFailure.Tag(new InvalidOperationException("Буфер содержит формат, который нельзя безопасно сохранить. Используйте явное копирование результата."),
                        snapshot._items.Count >= 128 ? "clipboard-snapshot-format-limit" : "clipboard-snapshot-unsupported-ownership", "snapshot-take", format);
                var source = ClipboardAccess.GetClipboardData(format);
                if (source == 0) throw ClipboardFailure.Tag(new ExternalException("Не удалось сохранить все форматы буфера. Исходный буфер оставлен без изменений."),
                    "clipboard-snapshot-data-unavailable", "snapshot-take", format, Marshal.GetLastPInvokeError());
                var effective = format switch { 0x82u => 2u, 0x83u => 3u, 0x8Eu => 14u, _ => format };
                bool? zeroSizedMemory = null;
                int? sizeError = null;
                if (effective is not (2 or 3 or 9 or 14))
                {
                    var memorySize = ClipboardAccess.GlobalSize(source);
                    zeroSizedMemory = memorySize == 0;
                    if (memorySize == 0) sizeError = Marshal.GetLastPInvokeError();
                    size += (ulong)memorySize;
                    if (size > 64 * 1024 * 1024) throw ClipboardFailure.Tag(new InvalidOperationException("Буфер больше 64 МБ. Используйте явное копирование результата."),
                        "clipboard-snapshot-size-limit", "snapshot-take", format);
                }
                var duplicate = Duplicate(format, source);
                if (duplicate == 0) throw ClipboardFailure.Tag(new ExternalException("Не удалось создать полную резервную копию буфера."),
                    "clipboard-snapshot-duplicate-failed", "snapshot-take", format, sizeError, zeroSizedMemory);
                snapshot._items.Add((format, duplicate));
            }
            return snapshot;
        }
        catch { snapshot.Dispose(); throw; }
    }
    internal void Restore()
    {
        if (!ClipboardAccess.EmptyClipboard()) throw ClipboardFailure.Tag(new ExternalException("Не удалось восстановить буфер."),
            "clipboard-restore-empty-failed", "snapshot-restore", nativeError: Marshal.GetLastPInvokeError());
        for (var i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            var duplicate = Duplicate(item.Format, item.Handle);
            if (duplicate == 0) throw ClipboardFailure.Tag(new ExternalException("Не удалось подготовить восстановление формата буфера."),
                "clipboard-restore-duplicate-failed", "snapshot-restore", item.Format);
            if (ClipboardAccess.SetClipboardData(item.Format, duplicate) == 0)
            {
                var nativeError = Marshal.GetLastPInvokeError();
                Free(item.Format, duplicate);
                throw ClipboardFailure.Tag(new ExternalException("Не все форматы буфера восстановлены."),
                    "clipboard-restore-set-failed", "snapshot-restore", item.Format, nativeError);
            }
        }
    }
    private static nint Duplicate(uint format, nint handle)
    {
        var effective = format switch { 0x82u => 2u, 0x83u => 3u, 0x8Eu => 14u, _ => format };
        return effective == 14 ? CopyEnhMetaFile(handle, null) : OleDuplicateData(handle, (ushort)effective, 2);
    }
    private static void Free(uint format, nint handle)
    {
        if (format is 2 or 9 or 0x82) DeleteObject(handle);
        else if (format is 14 or 0x8E) DeleteEnhMetaFile(handle);
        else if (format is 3 or 0x83)
        {
            var medium = new STGMEDIUM { tymed = TYMED.TYMED_MFPICT, unionmember = handle };
            ReleaseStgMedium(ref medium);
        }
        else ClipboardAccess.GlobalFree(handle);
    }
    public void Dispose()
    {
        foreach (var (format, handle) in _items)
        {
            if (handle == 0) continue;
            Free(format, handle);
        }
        _items.Clear();
    }
}

/// <summary>Fixed diagnostic codes only; never records format names or clipboard contents.</summary>
internal static class ClipboardFailure
{
    internal static readonly IReadOnlySet<string> AllowedCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "clipboard-open-failed", "clipboard-read-text-too-large", "clipboard-read-text-lock-failed",
        "clipboard-write-allocation-failed", "clipboard-write-lock-failed", "clipboard-write-empty-failed", "clipboard-write-set-failed",
        "clipboard-snapshot-enumeration-failed", "clipboard-snapshot-format-limit", "clipboard-snapshot-unsupported-ownership",
        "clipboard-snapshot-data-unavailable", "clipboard-snapshot-size-limit", "clipboard-snapshot-duplicate-failed",
        "clipboard-restore-empty-failed", "clipboard-restore-duplicate-failed", "clipboard-restore-set-failed"
    };
    internal static readonly IReadOnlySet<string> AllowedStages = new HashSet<string>(StringComparer.Ordinal)
    { "open", "read-text", "write-text", "snapshot-take", "snapshot-restore" };

    internal static T Tag<T>(T exception, string code, string stage, uint? format = null, int? nativeError = null,
        bool? zeroSizedMemory = null) where T : Exception
    {
        exception.Data["ClipboardFailureCode"] = code;
        exception.Data["ClipboardFailureStage"] = stage;
        if (format.HasValue) exception.Data["ClipboardFailureFormat"] = format.Value;
        if (nativeError.HasValue) exception.Data["ClipboardFailureNativeError"] = nativeError.Value;
        if (zeroSizedMemory.HasValue) exception.Data["ClipboardFailureZeroSizedMemory"] = zeroSizedMemory.Value;
        return exception;
    }
}
