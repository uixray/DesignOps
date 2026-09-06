using DesignOps.App.Services;
using DesignOps.Core.AI;
using DesignOps.Windows.Services;

namespace DesignOps.Core.Tests;

public sealed class LegacyHotkeyImportTests
{
    [Fact]
    public void User_ini_import_replaces_all_config_key_bindings_without_changing_unrelated_commands_or_flags()
    {
        var sections = LegacyIni.Parse("""
            [Hotkeys]
            KeyDeepLink=^#f
            keyaimenu=F20
            KeySnippetMenu=F21
            KeyPluginMenu=!SC019
            KeyCaseSwitch=+!c
            KeyAgentMenu=F22
            KeySkillMenu=F23
            KeyPromptBufferSave=F24
            KeyPromptBufferMenu=+F24
            UnknownCommand=Ctrl+R
            """);
        var current = RuntimePreferences.DefaultBindings.Select(b => b.Id == "plugins" ? b with { Enabled = false } : b).ToArray();
        var before = current.ToArray();
        var imported = LegacyHotkeyBindings.Import(current, sections["hotkeys"]);
        var expected = new Dictionary<string, string>
        {
            ["figma"] = "Ctrl+Win+F", ["ai"] = "F20", ["snippets"] = "F21", ["plugins"] = "Alt+P",
            ["case"] = "Shift+Alt+C", ["agents"] = "F22", ["skills"] = "F23",
            ["buffer-save"] = "F24", ["buffer"] = "Shift+F24"
        };
        foreach (var binding in imported)
        {
            if (expected.TryGetValue(binding.Id, out var gesture))
            {
                Assert.True(GestureParser.TryParse(gesture, out var parsedExpected));
                Assert.True(GestureParser.TryParse(binding.Gesture, out var parsedImported));
                Assert.Equal(parsedExpected, parsedImported);
            }
            else Assert.Equal(current.Single(b => b.Id == binding.Id), binding);
        }
        Assert.False(imported.Single(b => b.Id == "plugins").Enabled);
        Assert.Equal(before, current);
    }

    [Fact]
    public void Missing_blank_invalid_or_old_semantic_alias_does_not_replace_current_gesture()
    {
        var sections = LegacyIni.Parse("""
            [Hotkeys]
            KeyAIMenu=not a key
            KeyPluginMenu=
            Snippet=F24
            """);
        var original = RuntimePreferences.DefaultBindings;
        Assert.Equal(original, LegacyHotkeyBindings.Import(original, sections["Hotkeys"]));
    }
}
