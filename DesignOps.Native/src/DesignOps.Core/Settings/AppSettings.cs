using DesignOps.Core.Contracts;
using DesignOps.Core.Typography;

namespace DesignOps.Core.Settings;

public sealed record HotkeyGesture(HotkeyModifiers Modifiers, uint VirtualKey);

public sealed record AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public HotkeyGesture PrimaryHotkey { get; init; } = new(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x20);
    public TypographyProfile TypographyProfile { get; init; } = TypographyProfile.Russian;
}

public enum SettingsLoadStatus
{
    Loaded,
    DefaultsNotFound,
    DefaultsInvalidFile,
    UnsupportedSchema
}

public sealed record SettingsLoadResult(AppSettings Settings, SettingsLoadStatus Status);
