using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using DesignOps.Core.Contracts;

namespace DesignOps.Windows.Services;

public sealed class WindowsHotkeyService : IHotkeyService, IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private readonly HwndSource _source;
    private readonly bool _preventAutoRepeat;
    private readonly Dictionary<int, Action> _callbacks = new();
    private readonly ObservableCollection<string> _status = new();
    private bool _disposed;
    public IReadOnlyList<string> RegisteredHotkeysStatus => _status;

    public WindowsHotkeyService(bool preventAutoRepeat = false)
    {
        _preventAutoRepeat = preventAutoRepeat;
        _source = new HwndSource(new HwndSourceParameters("DesignOpsHotkeyListener")
        {
            WindowStyle = 0, ExtendedWindowStyle = 0, ParentWindow = new IntPtr(-3)
        });
        _source.AddHook(HwndHook);
    }

    public bool RegisterHotkey(int id, HotkeyModifiers modifiers, uint key, Action callback)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _source.Dispatcher.VerifyAccess();
        ArgumentNullException.ThrowIfNull(callback);
        if (_callbacks.ContainsKey(id)) return false;
        var flags = (uint)modifiers | (_preventAutoRepeat ? ModNoRepeat : 0);
        if (!RegisterHotKey(_source.Handle, id, flags, key)) return false;
        _callbacks[id] = callback;
        _status.Add($"ID={id}, Key={key}, Modifiers={modifiers}");
        return true;
    }

    public void UnregisterHotkey(int id)
    {
        _source.Dispatcher.VerifyAccess();
        if (!_callbacks.ContainsKey(id)) return;
        if (!UnregisterHotKey(_source.Handle, id))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to unregister the hotkey.");
        _callbacks.Remove(id);
        var status = _status.FirstOrDefault(value => value.StartsWith($"ID={id},", StringComparison.Ordinal));
        if (status is not null) _status.Remove(status);
    }

    private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _callbacks.TryGetValue(wParam.ToInt32(), out var callback))
        {
            handled = true;
            callback();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _source.Dispatcher.VerifyAccess();
        foreach (var id in _callbacks.Keys.ToArray()) UnregisterHotKey(_source.Handle, id);
        _callbacks.Clear();
        _status.Clear();
        _source.RemoveHook(HwndHook);
        _source.Dispose();
        _disposed = true;
    }
}
