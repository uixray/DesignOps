using System;
using System.Collections.Generic;

namespace DesignOps.Core.Contracts;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8
}

public interface IHotkeyService
{
    IReadOnlyList<string> RegisteredHotkeysStatus { get; }
    bool RegisterHotkey(int id, HotkeyModifiers modifiers, uint key, Action callback);
    void UnregisterHotkey(int id);
}
