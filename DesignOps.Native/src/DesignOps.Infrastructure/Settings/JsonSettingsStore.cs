using System.Text.Json;
using System.Text.Json.Serialization;
using DesignOps.Core.Contracts;
using DesignOps.Core.Settings;

namespace DesignOps.Infrastructure.Settings;

/// <summary>Versioned local settings with atomic replacement and recoverable invalid files.</summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonSettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public async Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return (await ReadCurrentAsync(cancellationToken).ConfigureAwait(false)).Result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!SettingsValidator.IsValid(settings))
            throw new ArgumentException("Settings contain an unsupported schema, profile or hotkey.", nameof(settings));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? temporaryPath = null;
        try
        {
            var current = await ReadCurrentAsync(cancellationToken).ConfigureAwait(false);
            if (current.Result.Status == SettingsLoadStatus.UnsupportedSchema)
                throw new InvalidOperationException("Settings were saved by a newer version of DesignOps. They will not be overwritten.");

            var directory = Path.GetDirectoryName(_filePath)!;
            Directory.CreateDirectory(directory);
            temporaryPath = Path.Combine(directory, "." + Path.GetFileName(_filePath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            // Re-read just before replacement: a different instance may have written a future schema.
            current = await ReadCurrentAsync(cancellationToken).ConfigureAwait(false);
            if (current.Result.Status == SettingsLoadStatus.UnsupportedSchema)
                throw new InvalidOperationException("Settings were saved by a newer version of DesignOps. They will not be overwritten.");

            if (current.Result.Status == SettingsLoadStatus.DefaultsInvalidFile)
            {
                var recoveryPath = _filePath + ".invalid." + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ")
                    + "." + Guid.NewGuid().ToString("N") + ".bak";
                // Retain the exact invalid bytes, without moving the only existing copy out of place.
                await File.WriteAllBytesAsync(recoveryPath, current.Bytes!, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (current.Result.Status == SettingsLoadStatus.DefaultsNotFound)
                File.Move(temporaryPath, _filePath);
            else
                File.Replace(temporaryPath, _filePath, destinationBackupFileName: null);
            temporaryPath = null;
        }
        finally
        {
            if (temporaryPath is not null)
            {
                try { File.Delete(temporaryPath); }
                catch (IOException) { /* An orphaned temp file must not hide the actual save failure. */ }
                catch (UnauthorizedAccessException) { }
            }
            _gate.Release();
        }
    }

    private async Task<(SettingsLoadResult Result, byte[]? Bytes)> ReadCurrentAsync(CancellationToken cancellationToken)
    {
        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(_filePath, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return (Defaults(SettingsLoadStatus.DefaultsNotFound), null);
        }
        catch (DirectoryNotFoundException)
        {
            return (Defaults(SettingsLoadStatus.DefaultsNotFound), null);
        }

        try
        {
            // Files edited by Windows tools may start with a UTF-8 BOM.
            var jsonBytes = bytes.AsMemory();
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                jsonBytes = jsonBytes[3..];
            using var document = JsonDocument.Parse(jsonBytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return (Defaults(SettingsLoadStatus.DefaultsInvalidFile), bytes);

            var schemaCount = 0;
            var schemaVersion = 0;
            var invalidSchema = false;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!property.Name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase))
                    continue;
                schemaCount++;
                if (property.Value.ValueKind != JsonValueKind.Number)
                {
                    invalidSchema = true;
                    continue;
                }
                if (!property.Value.TryGetInt32(out var version))
                    return (Defaults(SettingsLoadStatus.UnsupportedSchema), bytes);
                // Fail closed even when a duplicate property tries to hide a newer version.
                if (version > AppSettings.CurrentSchemaVersion)
                    return (Defaults(SettingsLoadStatus.UnsupportedSchema), bytes);
                schemaVersion = version;
            }

            if (invalidSchema || schemaCount != 1 || schemaVersion != AppSettings.CurrentSchemaVersion)
                return (Defaults(SettingsLoadStatus.DefaultsInvalidFile), bytes);

            var settings = document.RootElement.Deserialize<AppSettings>(JsonOptions);
            return settings is not null && SettingsValidator.IsValid(settings)
                ? (new SettingsLoadResult(settings, SettingsLoadStatus.Loaded), bytes)
                : (Defaults(SettingsLoadStatus.DefaultsInvalidFile), bytes);
        }
        catch (JsonException)
        {
            return (Defaults(SettingsLoadStatus.DefaultsInvalidFile), bytes);
        }
    }

    private static SettingsLoadResult Defaults(SettingsLoadStatus status) => new(new AppSettings(), status);
}
