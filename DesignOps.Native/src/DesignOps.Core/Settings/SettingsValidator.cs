using DesignOps.Core.Contracts;

namespace DesignOps.Core.Settings;

public static class SettingsValidator
{
    private const HotkeyModifiers AllowedModifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt
        | HotkeyModifiers.Shift | HotkeyModifiers.Win;

    public static bool IsValid(AppSettings settings) =>
        settings.SchemaVersion == AppSettings.CurrentSchemaVersion
        && Enum.IsDefined(settings.TypographyProfile)
        && IsValid(settings.PrimaryHotkey);

    public static bool IsValid(HotkeyGesture? gesture) => gesture is not null
        && gesture.Modifiers != HotkeyModifiers.None
        && (gesture.Modifiers & ~AllowedModifiers) == 0
        // Shift alone would intercept ordinary typing in other applications.
        && (gesture.Modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0
        && IsSupportedKey(gesture.VirtualKey)
        && !IsReservedGesture(gesture);

    private static bool IsReservedGesture(HotkeyGesture gesture) =>
        (gesture.VirtualKey == 0x2E
            && (gesture.Modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt))
                == (HotkeyModifiers.Control | HotkeyModifiers.Alt))
        || (gesture.VirtualKey == 0x20 && gesture.Modifiers == HotkeyModifiers.Alt);

    private static bool IsSupportedKey(uint key) => key is
        0x08 or 0x09 or 0x0D or 0x1B or 0x20 // Backspace, Tab, Enter, Escape, Space.
        or >= 0x21 and <= 0x28              // Navigation keys.
        or 0x2D or 0x2E                     // Insert and Delete.
        or >= 0x30 and <= 0x39              // Digits.
        or >= 0x41 and <= 0x5A              // Letters, independent of keyboard layout.
        or >= 0x60 and <= 0x6F              // Numpad.
        or >= 0x70 and <= 0x7A              // F1-F11 (F12 is reserved by Windows for a debugger).
        or >= 0x7C and <= 0x87              // F13-F24.
        or >= 0xBA and <= 0xC0              // OEM punctuation.
        or >= 0xDB and <= 0xDF
        or 0xE2;
}
