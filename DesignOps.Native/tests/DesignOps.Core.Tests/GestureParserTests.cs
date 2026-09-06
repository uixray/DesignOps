using DesignOps.Core.Contracts;
using DesignOps.Windows.Services;

namespace DesignOps.Core.Tests;

public sealed class GestureParserTests
{
    [Theory]
    [InlineData("Ctrl+Alt+N", HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x4E)]
    [InlineData("^!n", HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x4E)]
    [InlineData("#f", HotkeyModifiers.Win, 0x46)]
    [InlineData("F15", HotkeyModifiers.None, 0x7E)]
    [InlineData("F19", HotkeyModifiers.None, 0x82)]
    [InlineData("Ctrl+F19", HotkeyModifiers.Control, 0x82)]
    [InlineData("!SC019", HotkeyModifiers.Alt, 0x50)]
    [InlineData("!SC01A", HotkeyModifiers.Alt, 0xDB)]
    [InlineData("Alt+Period", HotkeyModifiers.Alt, 0xBE)]
    [InlineData("!+-", HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0xBD)]
    [InlineData("Ctrl+/", HotkeyModifiers.Control, 0xBF)]
    [InlineData("control + shift + space", HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x20)]
    public void ParsesLegacyAndHumanForms(string input, HotkeyModifiers expectedModifiers, uint expectedKey)
    {
        Assert.True(GestureParser.TryParse(input, out var gesture));
        Assert.Equal(expectedModifiers, gesture.Modifiers);
        Assert.Equal(expectedKey, gesture.VirtualKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Win+Ctrl")]
    [InlineData("LWin & LCtrl")]
    [InlineData("Ctrl+Alt+")]
    [InlineData("Ctrl+Ctrl+A")]
    [InlineData("^^a")]
    [InlineData("F25")]
    [InlineData("Alt+Ж")]
    [InlineData("!SCFFF")]
    [InlineData("Ctrl+C, Ctrl+V")]
    [InlineData("Ctrl+Shift+Space up")]
    public void RejectsUnsupportedBindingsWithoutGuessing(string input)
    {
        Assert.False(GestureParser.TryParse(input, out _));
    }
}
