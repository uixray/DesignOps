using System.Text;
using DesignOps.Core.Assistant;
using DesignOps.Infrastructure.Library;

namespace DesignOps.Core.Tests;

public sealed class JsonLibraryStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "DesignOps.LibraryTests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_directory, "library.json");
    [Fact]
    public async Task Missing_library_uses_safe_defaults_without_creating_files_and_edits_survive_restart()
    {
        var store = new JsonLibraryStore(FilePath);
        var loaded = await store.LoadAsync();
        Assert.Equal(LibraryLoadStatus.DefaultsNotFound, loaded.Status);
        Assert.False(Directory.Exists(_directory));
        var modified = LibraryService.AddBuffer(loaded.Library, "Материал пользователя");
        await store.SaveAsync(modified);
        var restored = await new JsonLibraryStore(FilePath).LoadAsync();
        Assert.Equal(LibraryLoadStatus.Loaded, restored.Status);
        Assert.Equal(LibraryTransfer.Export(modified), LibraryTransfer.Export(restored.Library));
        Assert.Single(Directory.GetFiles(_directory));
    }
    [Theory]
    [InlineData("{bad json")]
    [InlineData("{\"schemaVersion\":1,\"entries\":null}")]
    [InlineData("{\"schemaVersion\":1,\"recipes\":[{\"id\":\"broken\",\"title\":\"Broken\",\"blockIds\":[\"missing\"]}]}")]
    public async Task Corrupt_library_is_preserved_exactly_before_replacement(string invalid)
    {
        Directory.CreateDirectory(_directory);
        var bytes = Encoding.UTF8.GetBytes(invalid);
        await File.WriteAllBytesAsync(FilePath, bytes);
        var store = new JsonLibraryStore(FilePath);
        var loaded = await store.LoadAsync();
        Assert.Equal(LibraryLoadStatus.DefaultsInvalidFile, loaded.Status);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(FilePath));
        await store.SaveAsync(loaded.Library);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(_directory, "*.invalid.*.bak"))));
        Assert.Equal(LibraryLoadStatus.Loaded, (await store.LoadAsync()).Status);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }
    [Theory]
    [InlineData("{\"schemaVersion\":2}")]
    [InlineData("\uFEFF{\"schemaVersion\":2}")]
    [InlineData("{\"schemaVersion\":null,\"schemaVersion\":2}")]
    [InlineData("{\"schemaVersion\":2147483648}")]
    public async Task Future_library_cannot_be_replaced_even_without_loading_it_first(string future)
    {
        Directory.CreateDirectory(_directory);
        var bytes = Encoding.UTF8.GetBytes(future);
        await File.WriteAllBytesAsync(FilePath, bytes);
        var store = new JsonLibraryStore(FilePath);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(SeedLibrary.CreateDefault()));
        Assert.Equal(LibraryLoadStatus.UnsupportedSchema, (await store.LoadAsync()).Status);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(FilePath));
        Assert.Single(Directory.GetFiles(_directory));
    }
    [Fact]
    public async Task A_failed_atomic_replace_does_not_damage_the_previous_library()
    {
        var store = new JsonLibraryStore(FilePath);
        var library = SeedLibrary.CreateDefault();
        await store.SaveAsync(library);
        var bytes = await File.ReadAllBytesAsync(FilePath);
        using (var blocker = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => store.SaveAsync(LibraryService.AddBuffer(library, "Новое")));
        }
        Assert.Equal(bytes, await File.ReadAllBytesAsync(FilePath));
        Assert.Single(Directory.GetFiles(_directory));
    }
    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
