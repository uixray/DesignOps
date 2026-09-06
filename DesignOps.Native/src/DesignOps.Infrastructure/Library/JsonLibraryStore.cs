using System.Text;
using System.Text.Json;
using DesignOps.Core.Assistant;

namespace DesignOps.Infrastructure.Library;

public sealed class JsonLibraryStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    public JsonLibraryStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
    }
    public async Task<LibraryLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return (await ReadCurrent(cancellationToken).ConfigureAwait(false)).Result; }
        finally { _gate.Release(); }
    }
    public async Task SaveAsync(AssistantLibrary library, CancellationToken cancellationToken = default)
    {
        var json = LibraryTransfer.Export(library);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? temp = null;
        try
        {
            var previous = await ReadCurrent(cancellationToken).ConfigureAwait(false);
            EnsureWritable(previous.Result);
            var directory = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(directory);
            temp = Path.Combine(directory, "." + Path.GetFileName(_path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(Encoding.UTF8.GetBytes(json), cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(true);
            }
            previous = await ReadCurrent(cancellationToken).ConfigureAwait(false);
            EnsureWritable(previous.Result);
            if (previous.Result.Status == LibraryLoadStatus.DefaultsInvalidFile)
                await File.WriteAllBytesAsync(_path + ".invalid." + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + "." + Guid.NewGuid().ToString("N") + ".bak", previous.Bytes!, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (previous.Result.Status == LibraryLoadStatus.DefaultsNotFound) File.Move(temp, _path);
            else File.Replace(temp, _path, null);
            temp = null;
        }
        finally
        {
            if (temp is not null)
            {
                try { File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            _gate.Release();
        }
    }
    private async Task<(LibraryLoadResult Result, byte[]? Bytes)> ReadCurrent(CancellationToken cancellationToken)
    {
        byte[] bytes;
        try { bytes = await File.ReadAllBytesAsync(_path, cancellationToken).ConfigureAwait(false); }
        catch (FileNotFoundException) { return (Defaults(LibraryLoadStatus.DefaultsNotFound), null); }
        catch (DirectoryNotFoundException) { return (Defaults(LibraryLoadStatus.DefaultsNotFound), null); }
        try { return (new(LibraryTransfer.Parse(new UTF8Encoding(false, true).GetString(bytes)), LibraryLoadStatus.Loaded), bytes); }
        catch (NotSupportedException) { return (Defaults(LibraryLoadStatus.UnsupportedSchema), bytes); }
        catch (Exception ex) when (ex is JsonException or ArgumentException) { return (Defaults(LibraryLoadStatus.DefaultsInvalidFile), bytes); }
    }
    private static LibraryLoadResult Defaults(LibraryLoadStatus status) => new(SeedLibrary.CreateDefault(), status);
    private static void EnsureWritable(LibraryLoadResult result)
    {
        if (result.Status == LibraryLoadStatus.UnsupportedSchema) throw new InvalidOperationException("Нельзя перезаписать библиотеку более новой версии.");
    }
}
