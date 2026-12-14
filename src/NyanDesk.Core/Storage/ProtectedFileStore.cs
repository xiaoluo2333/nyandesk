using System.Security.Cryptography;
using System.Text;

namespace NyanDesk.Core.Storage;

/// <summary>
/// Encrypted single-file secret store used on platforms without DPAPI.
/// Envelope: magic "NDSB" | version 1 | HKDF salt (16) | nonce (12) | ciphertext | tag (16).
/// The header is authenticated as associated data together with the purpose
/// string, so a blob cannot be moved between device identity and server login
/// storage without failing authentication.
/// </summary>
internal sealed class ProtectedFileStore
{
    private const int MagicSize = 4;
    private const byte CurrentVersion = 1;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = MagicSize + 1 + SaltSize + NonceSize;
    private const int KeySize = 32;

    private static ReadOnlySpan<byte> Magic => "NDSB"u8;

    private readonly string _filePath;
    private readonly byte[] _purpose;
    private readonly IEncryptionKeyProvider _keyProvider;

    public ProtectedFileStore(string filePath, string purpose, IEncryptionKeyProvider keyProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        ArgumentNullException.ThrowIfNull(keyProvider);
        _filePath = Path.GetFullPath(filePath);
        _purpose = Encoding.UTF8.GetBytes(purpose);
        _keyProvider = keyProvider;
    }

    public async Task<byte[]?> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_filePath))
        {
            return null;
        }

        byte[] blob = await File.ReadAllBytesAsync(_filePath, cancellationToken).ConfigureAwait(false);
        try
        {
            return await UnprotectAsync(blob, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
        }
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        string? directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(
                    directory,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        byte[] blob = await ProtectAsync(payload, cancellationToken).ConfigureAwait(false);
        string tempPath = _filePath + ".tmp";
        var options = new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            await using (var stream = new FileStream(tempPath, options))
            {
                await stream.WriteAsync(blob, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, _filePath, overwrite: true);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    public Task DeleteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(_filePath))
        {
            File.Delete(_filePath);
        }

        return Task.CompletedTask;
    }

    private async Task<byte[]> ProtectAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        byte[] masterKey = await _keyProvider.GetKeyAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
            byte[] blob = new byte[HeaderSize + payload.Length + TagSize];
            Magic.CopyTo(blob);
            blob[MagicSize] = CurrentVersion;
            salt.CopyTo(blob.AsSpan(MagicSize + 1));
            nonce.CopyTo(blob.AsSpan(MagicSize + 1 + SaltSize));
            payload.Span.CopyTo(blob.AsSpan(HeaderSize));

            byte[] key = DeriveKey(masterKey, salt);
            try
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Encrypt(
                    nonce,
                    payload.Span,
                    blob.AsSpan(HeaderSize, payload.Length),
                    blob.AsSpan(HeaderSize + payload.Length, TagSize),
                    BuildAssociatedData(blob.AsSpan(0, HeaderSize)));
                return blob;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(masterKey);
        }
    }

    private async Task<byte[]> UnprotectAsync(byte[] blob, CancellationToken cancellationToken)
    {
        if (blob.Length < HeaderSize + TagSize)
        {
            throw new InvalidDataException("Secret blob is truncated.");
        }

        if (!blob.AsSpan(0, MagicSize).SequenceEqual(Magic))
        {
            throw new InvalidDataException("Secret blob magic is invalid.");
        }

        if (blob[MagicSize] != CurrentVersion)
        {
            throw new InvalidDataException("Secret blob version is not supported.");
        }

        // Spans cannot survive the await below, so capture offsets first and
        // materialise the spans only after the key is available.
        int ciphertextLength = blob.Length - HeaderSize - TagSize;

        byte[] masterKey = await _keyProvider.GetKeyAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ReadOnlySpan<byte> salt = blob.AsSpan(MagicSize + 1, SaltSize);
            ReadOnlySpan<byte> nonce = blob.AsSpan(MagicSize + 1 + SaltSize, NonceSize);
            ReadOnlySpan<byte> ciphertext = blob.AsSpan(HeaderSize, ciphertextLength);
            ReadOnlySpan<byte> tag = blob.AsSpan(blob.Length - TagSize, TagSize);

            byte[] key = DeriveKey(masterKey, salt);
            try
            {
                byte[] payload = new byte[ciphertextLength];
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(
                    nonce,
                    ciphertext,
                    tag,
                    payload,
                    BuildAssociatedData(blob.AsSpan(0, HeaderSize)));
                return payload;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(masterKey);
        }
    }

    private byte[] DeriveKey(ReadOnlySpan<byte> masterKey, ReadOnlySpan<byte> salt)
    {
        byte[] key = new byte[KeySize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, key, salt, _purpose);
        return key;
    }

    private byte[] BuildAssociatedData(ReadOnlySpan<byte> header)
    {
        byte[] associatedData = new byte[header.Length + _purpose.Length];
        header.CopyTo(associatedData);
        _purpose.CopyTo(associatedData.AsSpan(header.Length));
        return associatedData;
    }
}
