using System.Text;
using System.Text.Json;
using DesignOps.Windows.Services;

namespace DesignOps.Core.Tests;

public sealed class WindowsSecretStoreValidationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "DesignOps.SecretStoreTests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_directory, "synthetic-credentials.json");

    [WindowsFact]
    public async Task Windows_dpapi_roundtrip_persists_ciphertext_and_deletes_only_the_selected_key()
    {
        var ephemeralKey = "synthetic-test-" + Guid.NewGuid().ToString("N");
        var secondKey = "synthetic-other-" + Guid.NewGuid().ToString("N");
        var store = new WindowsSecretStore(FilePath);
        await store.SaveAsync("test-profile|https://example.invalid/chat", ephemeralKey);
        await store.SaveAsync("other-profile|https://example.invalid/chat", secondKey);
        var persisted = await File.ReadAllTextAsync(FilePath);
        Assert.DoesNotContain(ephemeralKey, persisted);
        Assert.DoesNotContain(secondKey, persisted);
        using (var json = JsonDocument.Parse(persisted))
        {
            var encrypted = Convert.FromBase64String(json.RootElement.GetProperty("test-profile|https://example.invalid/chat").GetString()!);
            Assert.NotEqual(Encoding.UTF8.GetBytes(ephemeralKey), encrypted);
        }
        var restarted = new WindowsSecretStore(FilePath);
        Assert.Equal(ephemeralKey, await restarted.ReadAsync("test-profile|https://example.invalid/chat"));
        await restarted.SaveAsync("test-profile|https://example.invalid/chat", "");
        Assert.Null(await new WindowsSecretStore(FilePath).ReadAsync("test-profile|https://example.invalid/chat"));
        Assert.Equal(secondKey, await restarted.ReadAsync("other-profile|https://example.invalid/chat"));
        using var remaining = JsonDocument.Parse(await File.ReadAllTextAsync(FilePath));
        Assert.False(remaining.RootElement.TryGetProperty("test-profile|https://example.invalid/chat", out _));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [WindowsFact]
    public async Task Invalid_dpapi_ciphertext_fails_without_replacing_the_file_or_returning_plaintext()
    {
        Directory.CreateDirectory(_directory);
        var original = Encoding.UTF8.GetBytes("{\"synthetic-scope\":\"AQIDBA==\"}");
        await File.WriteAllBytesAsync(FilePath, original);
        var failure = await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => new WindowsSecretStore(FilePath).ReadAsync("synthetic-scope"));
        Assert.DoesNotContain("AQIDBA", failure.Message);
        Assert.Equal(original, await File.ReadAllBytesAsync(FilePath));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"synthetic-scope\":null}")]
    [InlineData("{\"\":\"unused\"}")]
    public async Task Malformed_secret_document_blocks_read_and_delete_without_modifying_original_bytes(string content)
    {
        Directory.CreateDirectory(_directory);
        var bytes = Encoding.UTF8.GetBytes(content);
        await File.WriteAllBytesAsync(FilePath, bytes);
        var store = new WindowsSecretStore(FilePath);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadAsync("synthetic-scope"));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync("synthetic-scope", ""));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(FilePath));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task Oversized_secret_document_is_never_replaced_by_a_delete_operation()
    {
        Directory.CreateDirectory(_directory);
        var bytes = new byte[2_000_001];
        await File.WriteAllBytesAsync(FilePath, bytes);
        var store = new WindowsSecretStore(FilePath);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadAsync("synthetic-scope"));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync("synthetic-scope", ""));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(FilePath));
    }

    [Fact]
    public async Task Locked_secret_file_does_not_look_like_an_empty_store()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(FilePath, "{}");
        var store = new WindowsSecretStore(FilePath);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => store.ReadAsync("synthetic-scope"));
            await Assert.ThrowsAnyAsync<IOException>(() => store.SaveAsync("synthetic-scope", ""));
        }
        Assert.Equal("{}", await File.ReadAllTextAsync(FilePath));
    }

    [Fact]
    public async Task Missing_secret_store_returns_no_key_without_creating_a_file()
    {
        Assert.Null(await new WindowsSecretStore(FilePath).ReadAsync("synthetic-scope"));
        Assert.False(Directory.Exists(_directory));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "DPAPI requires Windows.";
        }
    }
}
