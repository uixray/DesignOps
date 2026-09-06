using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace DesignOps.Windows.Services;

/// <summary>Opt-in hold-to-talk. Only CapsLock is suppressed; Windows/Control and all other input pass through.</summary>
public sealed class PushToTalkService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Action<bool> _requested;
    private readonly HookProc _callback;
    private readonly PushToTalkKeyState _state = new();
    private nint _hook;
    private GCHandle _callbackRoot;
    private bool _disposed;
    public string Notice { get; private set; } = "";
    public bool IsStarted => _hook != 0;
    public bool Enabled
    {
        get => _state.Enabled;
        set
        {
            _dispatcher.VerifyAccess();
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_state.SetEnabled(value) is { } requested) Publish(requested);
        }
    }

    public PushToTalkService(Action<bool> requested) : this(Dispatcher.CurrentDispatcher, requested) { }
    public PushToTalkService(Dispatcher dispatcher, Action<bool> requested)
    {
        _dispatcher = dispatcher;
        _requested = requested ?? throw new ArgumentNullException(nameof(requested));
        _callback = KeyboardHook;
    }

    public bool TryStart()
    {
        _dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_hook != 0) return true;
        foreach (var key in new uint[] { 0x14, 0x5B, 0x5C, 0xA2, 0xA3, 0xA4, 0xA5 })
            if ((GetAsyncKeyState((int)key) & 0x8000) != 0) _state.SeedHeld(key);
        _hook = SetWindowsHookEx(13, _callback, GetModuleHandle(null), 0);
        if (_hook != 0) _callbackRoot = GCHandle.Alloc(_callback);
        Notice = _hook == 0 ? "Не удалось включить удержание клавиш. Диктовка доступна кнопками и переключаемым хоткеем." : "";
        return _hook != 0;
    }

    private nint KeyboardHook(int code, nint message, nint data)
    {
        if (code >= 0 && !_disposed && message is 0x100 or 0x101 or 0x104 or 0x105)
        {
            var input = Marshal.PtrToStructure<KeyboardData>(data);
            if (PushToTalkKeyState.IsRelevant(input.VirtualKey))
            {
                var decision = _state.Process(input.VirtualKey, message is 0x100 or 0x104, (input.Flags & 0x12) != 0);
                if (decision.Requested is { } requested) Publish(requested);
                if (decision.Suppress) return 1;
            }
        }
        return CallNextHookEx(_hook, code, message, data);
    }

    private void Publish(bool requested)
    {
        // Never run network/audio/UI work inside the low-level hook callback.
        if (!_dispatcher.HasShutdownStarted)
            _dispatcher.BeginInvoke(DispatcherPriority.Input, () => _requested(requested && !_disposed && _state.Enabled));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _dispatcher.VerifyAccess();
        if (_state.SetEnabled(false) is { } requested) Publish(requested);
        _disposed = true;
        if (_hook != 0)
        {
            if (!UnhookWindowsHookEx(_hook)) Notice = "Windows не подтвердил снятие перехвата. Завершите DesignOps для освобождения ресурса.";
            else { _hook = 0; if (_callbackRoot.IsAllocated) _callbackRoot.Free(); }
        }
        GC.KeepAlive(_callback);
    }

    private delegate nint HookProc(int code, nint message, nint data);
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardData { public uint VirtualKey, ScanCode, Flags, Time; public nuint ExtraInfo; }
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookEx(int idHook, HookProc callback, nint module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
}
