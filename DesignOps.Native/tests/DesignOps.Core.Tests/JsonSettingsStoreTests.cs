using DesignOps.Core.Contracts;
using DesignOps.Core.Settings;
using DesignOps.Core.Typography;
using DesignOps.Infrastructure.Settings;

namespace DesignOps.Core.Tests;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "DesignOps.SettingsTests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_directory, "settings.json");

    [Fact]
    public async Task Missing_file_has_no_side_effect_and_custom_settings_survive_a_new_instance()
    {
        var store = new JsonSettingsStore(SettingsPath);
        Assert.Equal(SettingsLoadStatus.DefaultsNotFound, (await store.LoadAsync()).Status);
        Assert.False(Directory.Exists(_directory));
        var expected = new AppSettings
        {
            TypographyProfile = TypographyProfile.English,
            PrimaryHotkey = new HotkeyGesture(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x54)
        };

        await store.SaveAsync(expected);

        var result = await new JsonSettingsStore(SettingsPath).LoadAsync();
        Assert.Equal(SettingsLoadStatus.Loaded, result.Status);
        Assert.Equal(expected, result.Settings);
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Theory]
    [InlineData("{broken json")]
    [InlineData("null")]
    [InlineData("{\"schemaVersion\":1,\"primaryHotkey\":null}")]
    [InlineData("{\"schemaVersion\":1,\"typographyProfile\":\"Unknown\"}")]
    [InlineData("{\"schemaVersion\":1,\"primaryHotkey\":{\"modifiers\":\"Control\",\"virtualKey\":0}}")]
    [InlineData("{\"schemaVersion\":1,\"primaryHotkey\":{\"modifiers\":\"Shift\",\"virtualKey\":65}}")]
    [InlineData("{\"schemaVersion\":1,\"schemaVersion\":1}")]
    public async Task Invalid_file_remains_untouched_until_save_then_is_preserved_for_recovery(string invalid)
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(SettingsPath, invalid);
        var original = await File.ReadAllBytesAsync(SettingsPath);
        var store = new JsonSettingsStore(SettingsPath);

        var result = await store.LoadAsync();

        Assert.Equal(SettingsLoadStatus.DefaultsInvalidFile, result.Status);
        Assert.Equal(new AppSettings(), result.Settings);
        Assert.Equal(original, await File.ReadAllBytesAsync(SettingsPath));
        await store.SaveAsync(result.Settings);
        var backup = Assert.Single(Directory.GetFiles(_directory, "*.invalid.*.bak"));
        Assert.Equal(original, await File.ReadAllBytesAsync(backup));
        Assert.Equal(SettingsLoadStatus.Loaded, (await new JsonSettingsStore(SettingsPath).LoadAsync()).Status);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Theory]
    [InlineData("{\"schemaVersion\":2,\"newFeature\":true}")]
    [InlineData("{\"SchemaVersion\":999,\"typographyProfile\":\"Unknown\"}")]
    [InlineData("{\"schemaVersion\":2,\"schemaVersion\":1}")]
    [InlineData("{\"schemaVersion\":null,\"schemaVersion\":2}")]
    [InlineData("{\"schemaVersion\":2147483648}")]
    [InlineData("\uFEFF{\"schemaVersion\":2}")]
    public async Task Newer_schema_is_never_overwritten_even_when_save_was_called_before_load(string future)
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(SettingsPath, future);
        var original = await File.ReadAllBytesAsync(SettingsPath);
        var store = new JsonSettingsStore(SettingsPath);

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(new AppSettings()));

        Assert.Equal(SettingsLoadStatus.UnsupportedSchema, (await store.LoadAsync()).Status);
        Assert.Equal(original, await File.ReadAllBytesAsync(SettingsPath));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Theory]
    [InlineData(HotkeyModifiers.None, 0x54)]
    [InlineData((HotkeyModifiers)16, 0x54)]
    [InlineData(HotkeyModifiers.Shift, 0x54)]
    [InlineData(HotkeyModifiers.Control, 0x11)]
    [InlineData(HotkeyModifiers.Control, 0xFF)]
    [InlineData(HotkeyModifiers.Control, 0x7B)]
    [InlineData(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x2E)]
    [InlineData(HotkeyModifiers.Alt, 0x20)]
    public async Task Unsafe_hotkey_cannot_replace_valid_settings(HotkeyModifiers modifiers, uint virtualKey)
    {
        var store = new JsonSettingsStore(SettingsPath);
        await store.SaveAsync(new AppSettings());
        var previous = await File.ReadAllBytesAsync(SettingsPath);

        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(new AppSettings
        {
            PrimaryHotkey = new HotkeyGesture(modifiers, virtualKey)
        }));

        Assert.Equal(previous, await File.ReadAllBytesAsync(SettingsPath));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task Cancelled_save_preserves_the_last_good_file_and_does_not_leave_temporary_files()
    {
        var store = new JsonSettingsStore(SettingsPath);
        await store.SaveAsync(new AppSettings());
        var previous = await File.ReadAllBytesAsync(SettingsPath);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(new AppSettings
        {
            TypographyProfile = TypographyProfile.English
        }, cancellation.Token));

        Assert.Equal(previous, await File.ReadAllBytesAsync(SettingsPath));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task Concurrent_operations_on_one_store_publish_complete_json_documents()
    {
        var store = new JsonSettingsStore(SettingsPath);
        await store.SaveAsync(new AppSettings());
        var operations = Enumerable.Range(0, 20).Select(async index =>
        {
            await store.SaveAsync(new AppSettings
            {
                TypographyProfile = index % 2 == 0 ? TypographyProfile.English : TypographyProfile.Russian
            });
            Assert.Equal(SettingsLoadStatus.Loaded, (await store.LoadAsync()).Status);
        });

        await Task.WhenAll(operations);

        Assert.Single(Directory.GetFiles(_directory));
        Assert.Equal(SettingsLoadStatus.Loaded, (await new JsonSettingsStore(SettingsPath).LoadAsync()).Status);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}
