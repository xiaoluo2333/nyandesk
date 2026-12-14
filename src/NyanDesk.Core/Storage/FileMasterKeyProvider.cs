using System.Security.Cryptography;

namespace NyanDesk.Core.Storage;

/// <summary>
/// Loads a 32-byte master key from a file, generating it atomically on first use.
/// On Unix the directory is restricted to 0700 and the key file to 0600; the key
/// never leaves this process and is never logged.
/// </summary>
public sealed class FileMasterKeyProvider : IEncryptionKeyProvider, IDisposable
{
    /// <summary>Master key length in bytes.</summary>
    public const int KeySize = 32;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _keyFilePath;
    private bool _disposed;

    /// <summary>Creates a provider for <paramref name="keyFilePath"/>.</summary>
    public FileMasterKeyProvider(string keyFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFilePath);
        _keyFilePath = Path.GetFullPath(keyFilePath);
    }

    /// <summary>Absolute path of the master key file.</summary>
    public string KeyFilePath => _keyFilePath;

    /// <inheritdoc />
    public async ValueTask<byte[]> GetKeyAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(_keyFilePath))
            {
                return await ReadKeyAsync(cancellationToken).ConfigureAwait(false);
            }

            EnsureDirectory();
            byte[] key = RandomNumberGenerator.GetBytes(KeySize);
            try
            {
                if (TryCreateKeyFile(key))
                {
                    return key.ToArray();
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }

            // Another process won the create race; use the file it produced.
            return await ReadKeyAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<byte[]> ReadKeyAsync(CancellationToken cancellationToken)
    {
        byte[] key;
        try
        {
            key = await File.ReadAllBytesAsync(_keyFilePath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException("The master key file could not be read.", ex);
        }

        if (key.Length != KeySize)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new InvalidDataException($"The master key file must contain exactly {KeySize} bytes.");
        }

        if (!OperatingSystem.IsWindows())
        {
            RestrictFilePermissions(_keyFilePath);
        }

        return key;
    }

    private bool TryCreateKeyFile(byte[] key)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            using var stream = new FileStream(_keyFilePath, options);
            stream.Write(key);
            stream.Flush(flushToDisk: true);
            if (!OperatingSystem.IsWindows())
            {
                RestrictFilePermissions(_keyFilePath);
            }

            return true;
        }
        catch (IOException) when (File.Exists(_keyFilePath))
        {
            return false;
        }
    }

    private void EnsureDirectory()
    {
        string? directory = Path.GetDirectoryName(_keyFilePath);
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                directory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static void RestrictFilePermissions(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (UnauthorizedAccessException)
        {
            // The caller may only have read access (for example a systemd-managed key).
        }
        catch (IOException)
        {
        }
    }
}
