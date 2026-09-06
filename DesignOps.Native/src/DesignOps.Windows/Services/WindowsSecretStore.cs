using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace DesignOps.Windows.Services;

/// <summary>Per-user DPAPI secrets. Public configuration and library exports never contain this file.</summary>
public sealed class WindowsSecretStore(string path)
{
    [StructLayout(LayoutKind.Sequential)] private struct DataBlob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptProtectData(ref DataBlob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<string?> ReadAsync(string scope, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var entries = await LoadAsync(ct);
            if (!entries.TryGetValue(scope, out var protectedText)) return null;
            var plaintext = Transform(Convert.FromBase64String(protectedText), false);
            try { return Encoding.UTF8.GetString(plaintext); }
            finally { Array.Clear(plaintext); }
        }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(string scope, string secret, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ArgumentNullException.ThrowIfNull(secret);
        if (secret.Length > 16384) throw new ArgumentException("Credential is too long.");
        await _gate.WaitAsync(ct);
        try
        {
            var entries = await LoadAsync(ct);
            if (secret.Length == 0) entries.Remove(scope);
            else
            {
                var bytes = Encoding.UTF8.GetBytes(secret);
                try { entries[scope] = Convert.ToBase64String(Transform(bytes, true)); }
                finally { Array.Clear(bytes); }
            }
            var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(directory);
            var temp = Path.Combine(directory, $".credentials-{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(entries), ct);
                File.Move(temp, path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        finally { _gate.Release(); }
    }

    private async Task<Dictionary<string, string>> LoadAsync(CancellationToken ct)
    {
        try
        {
            if (new FileInfo(path).Length > 2_000_000) throw new InvalidDataException("Secret store exceeds limit.");
            var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(path, ct))
                ?? throw new InvalidDataException("Secret store is invalid.");
            if (entries.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || entry.Value is null))
                throw new InvalidDataException("Secret store contains invalid entries.");
            return entries;
        }
        catch (FileNotFoundException) { return new(StringComparer.Ordinal); }
        catch (DirectoryNotFoundException) { return new(StringComparer.Ordinal); }
    }

    private static byte[] Transform(byte[] bytes, bool encrypt)
    {
        var input = new DataBlob { Size = bytes.Length, Data = Marshal.AllocHGlobal(bytes.Length) };
        var output = new DataBlob();
        try
        {
            Marshal.Copy(bytes, 0, input.Data, bytes.Length);
            var success = encrypt
                ? CryptProtectData(ref input, "DesignOps provider credential", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!success) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Unable to access the credential for this Windows user.");
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            for (var i = 0; i < input.Size; i++) Marshal.WriteByte(input.Data, i, 0);
            Marshal.FreeHGlobal(input.Data);
            if (output.Data != IntPtr.Zero)
            {
                for (var i = 0; i < output.Size; i++) Marshal.WriteByte(output.Data, i, 0);
                LocalFree(output.Data);
            }
        }
    }
}
