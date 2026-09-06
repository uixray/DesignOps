using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DesignOps.App.Services;
using DesignOps.Core.AI;

namespace DesignOps.Core.Tests;

public sealed class RuntimePreferencesValidationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "DesignOps.PreferencesTests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_directory, "assistant.json");

    [Theory]
    [InlineData("Providers")]
    [InlineData("Launchers")]
    [InlineData("ContextRules")]
    [InlineData("Bindings")]
    [InlineData("Plugins")]
    [InlineData("Providers.0")]
    [InlineData("Launchers.0")]
    [InlineData("ContextRules.0")]
    [InlineData("Bindings.0")]
    [InlineData("Plugins.0")]
    [InlineData("Providers.0.Id")]
    [InlineData("Providers.0.Name")]
    [InlineData("Providers.0.Endpoint")]
    [InlineData("Providers.0.Model")]
    [InlineData("Launchers.0.Id")]
    [InlineData("Launchers.0.Title")]
    [InlineData("Launchers.0.Target")]
    [InlineData("Launchers.0.Arguments")]
    [InlineData("Launchers.0.Hotkey")]
    [InlineData("ContextRules.0.ProcessName")]
    [InlineData("ContextRules.0.Instruction")]
    [InlineData("Bindings.0.Id")]
    [InlineData("Bindings.0.Title")]
    [InlineData("Bindings.0.Gesture")]
    [InlineData("Plugins.0.Id")]
    [InlineData("Plugins.0.Title")]
    [InlineData("Plugins.0.Command")]
    [InlineData("Plugins.0.Subcommand")]
    [InlineData("DeniedProcesses")]
    [InlineData("VoiceBackendUrl")]
    [InlineData("VoicePythonPath")]
    [InlineData("VoiceBackendPath")]
    public async Task Explicit_json_null_recovers_read_only_and_direct_save_rejects_before_writing(string field)
    {
        var document = JsonSerializer.SerializeToNode(new RuntimePreferences())!;
        var segments = field.Split('.');
        var parent = document;
        foreach (var segment in segments[..^1]) parent = parent is JsonArray array ? array[int.Parse(segment)]! : parent[segment]!;
        if (parent is JsonArray lastArray) lastArray[int.Parse(segments[^1])] = null;
        else parent[segments[^1]] = null;
        await AssertInvalidFileIsPreservedAsync(document.ToJsonString());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{invalid json")]
    [InlineData("{\"SchemaVersion\":2,\"Providers\":null}")]
    public async Task Invalid_or_future_document_never_overwrites_user_bytes(string content)
    {
        Directory.CreateDirectory(_directory);
        var original = Encoding.UTF8.GetBytes(content);
        await File.WriteAllBytesAsync(FilePath, original);
        var store = new RuntimePreferencesStore(FilePath);
        var loaded = await store.LoadAsync();
        Assert.True(store.ReadOnly);
        Assert.NotNull(store.Notice);
        Assert.NotEmpty(loaded.Providers);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(loaded));
        Assert.Equal(original, await File.ReadAllBytesAsync(FilePath));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task Oversized_file_is_left_intact_and_cannot_be_replaced_by_defaults()
    {
        Directory.CreateDirectory(_directory);
        var original = new byte[4_000_001];
        await File.WriteAllBytesAsync(FilePath, original);
        var store = new RuntimePreferencesStore(FilePath);
        var recovered = await store.LoadAsync();
        Assert.True(store.ReadOnly);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(recovered));
        Assert.Equal(original, await File.ReadAllBytesAsync(FilePath));
    }

    [Fact]
    public async Task Null_settings_and_query_credentials_cannot_be_saved_even_without_initial_load()
    {
        var store = new RuntimePreferencesStore(FilePath);
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(null!));
        var invalid = new RuntimePreferences
        {
            Providers = [new("test", "Test", AiProtocol.OpenAiCompatible, "https://example.invalid/chat?api_key=synthetic-test-value", "model")]
        };
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(invalid));
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public async Task Inaccessible_file_uses_read_only_defaults_and_preserves_original_file()
    {
        Directory.CreateDirectory(_directory);
        var original = JsonSerializer.SerializeToUtf8Bytes(new RuntimePreferences());
        await File.WriteAllBytesAsync(FilePath, original);
        var store = new RuntimePreferencesStore(FilePath);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var loaded = await store.LoadAsync();
            Assert.True(store.ReadOnly);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(loaded));
        }
        Assert.Equal(original, await File.ReadAllBytesAsync(FilePath));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task Missing_file_stays_writable_and_optional_empty_values_survive_restart()
    {
        var store = new RuntimePreferencesStore(FilePath);
        var defaults = await store.LoadAsync();
        Assert.False(store.ReadOnly);
        Assert.False(Directory.Exists(_directory));
        var configured = defaults with { DeniedProcesses = "", VoicePythonPath = "", VoiceBackendPath = "" };
        await store.SaveAsync(configured);
        var reloadedStore = new RuntimePreferencesStore(FilePath);
        var restored = await reloadedStore.LoadAsync();
        Assert.False(reloadedStore.ReadOnly);
        Assert.Equal(JsonSerializer.Serialize(configured), JsonSerializer.Serialize(restored));
    }

    private async Task AssertInvalidFileIsPreservedAsync(string content)
    {
        Directory.CreateDirectory(_directory);
        var original = Encoding.UTF8.GetBytes(content);
        await File.WriteAllBytesAsync(FilePath, original);
        var store = new RuntimePreferencesStore(FilePath);
        var recovered = await store.LoadAsync();
        Assert.True(store.ReadOnly);
        Assert.NotNull(store.Notice);
        Assert.NotEmpty(recovered.Providers);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(recovered));
        var invalid = JsonSerializer.Deserialize<RuntimePreferences>(content)!;
        await Assert.ThrowsAsync<ArgumentException>(() => new RuntimePreferencesStore(FilePath).SaveAsync(invalid));
        Assert.Equal(original, await File.ReadAllBytesAsync(FilePath));
        Assert.Single(Directory.GetFiles(_directory));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
