using System.Globalization;
using DesignOps.Core.Contracts;
using DesignOps.Core.Settings;

namespace DesignOps.Windows.Services;

/// <summary>Parses a single RegisterHotKey gesture; modifier-only/hold bindings are not gestures.</summary>
public static class GestureParser
{
    private static readonly Dictionary<string, uint> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20, ["Spacebar"] = 0x20, ["Tab"] = 0x09,
        ["Enter"] = 0x0D, ["Return"] = 0x0D, ["Escape"] = 0x1B, ["Esc"] = 0x1B,
        ["Backspace"] = 0x08, ["Delete"] = 0x2E, ["Del"] = 0x2E, ["Insert"] = 0x2D,
        ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PgUp"] = 0x21,
        ["PageDown"] = 0x22, ["PgDn"] = 0x22, ["Left"] = 0x25, ["Up"] = 0x26,
        ["Right"] = 0x27, ["Down"] = 0x28, ["CapsLock"] = 0x14,
        ["."] = 0xBE, ["Period"] = 0xBE, [","] = 0xBC, ["Comma"] = 0xBC,
        ["/"] = 0xBF, ["Slash"] = 0xBF, ["-"] = 0xBD, ["Minus"] = 0xBD,
        ["["] = 0xDB, ["LeftBracket"] = 0xDB, ["]"] = 0xDD, ["RightBracket"] = 0xDD,
        ["'"] = 0xDE, ["Quote"] = 0xDE, [";"] = 0xBA, ["Semicolon"] = 0xBA,
        ["\\"] = 0xDC, ["Backslash"] = 0xDC, ["="] = 0xBB, ["Equals"] = 0xBB,
        // The legacy physical keys, expressed as fixed Windows OEM virtual keys (RU/EN).
        ["SC00C"] = 0xBD, ["SC034"] = 0xBE, ["SC033"] = 0xBC, ["SC035"] = 0xBF,
        ["SC02D"] = 0x58, ["SC013"] = 0x52, ["SC019"] = 0x50,
        ["SC01A"] = 0xDB, ["SC01B"] = 0xDD, ["SC028"] = 0xDE, ["SC039"] = 0x20
    };

    public static bool TryParse(string? gesture, out HotkeyGesture result)
    {
        result = new(HotkeyModifiers.None, 0);
        if (string.IsNullOrWhiteSpace(gesture) || gesture.Length > 80) return false;
        var input = gesture.Trim();
        var modifiers = HotkeyModifiers.None;
        var prefix = 0;
        while (prefix < input.Length && input[prefix] is '^' or '!' or '+' or '#')
        {
            var modifier = input[prefix++] switch
            {
                '^' => HotkeyModifiers.Control, '!' => HotkeyModifiers.Alt,
                '+' => HotkeyModifiers.Shift, '#' => HotkeyModifiers.Win,
                _ => HotkeyModifiers.None
            };
            if ((modifiers & modifier) != 0) return false;
            modifiers |= modifier;
        }

        string key;
        if (prefix > 0) key = input[prefix..];
        else
        {
            var parts = input.Split('+', StringSplitOptions.TrimEntries);
            if (parts.Any(string.IsNullOrEmpty)) return false;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                var modifier = parts[i].ToUpperInvariant() switch
                {
                    "CTRL" or "CONTROL" => HotkeyModifiers.Control,
                    "ALT" => HotkeyModifiers.Alt, "SHIFT" => HotkeyModifiers.Shift,
                    "WIN" or "WINDOWS" or "SUPER" or "META" => HotkeyModifiers.Win,
                    _ => HotkeyModifiers.None
                };
                if (modifier == HotkeyModifiers.None || (modifiers & modifier) != 0) return false;
                modifiers |= modifier;
            }
            key = parts[^1];
        }

        uint virtualKey;
        if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0])) virtualKey = char.ToUpperInvariant(key[0]);
        else if (Keys.TryGetValue(key, out var known)) virtualKey = known;
        else if (key.StartsWith('F') || key.StartsWith('f'))
        {
            if (!int.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number is < 1 or > 24) return false;
            virtualKey = (uint)(0x6F + number);
        }
        else return false;
        result = new(modifiers, virtualKey);
        return true;
    }
}
