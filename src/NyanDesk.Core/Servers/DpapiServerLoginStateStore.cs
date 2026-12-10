using System.Buffers.Binary;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace NyanDesk.Core.Servers;

/// <summary>
/// Stores the server login record as a DPAPI-protected blob in a single file.
/// The caller is responsible for directory ACLs (SYSTEM + Administrators in production).
/// </summary>
public sealed class DpapiServerLoginStateStore : IServerLoginStateStore
{
    private const int MagicSize = 4;
    private const byte CurrentVersion = 1;
    private const int FingerprintSize = 32;
    private const int HeaderSize = MagicSize + 1 + 8 + 2 + 2 + FingerprintSize;

    private static readonly byte[] Entropy = SHA256.HashData("NyanDesk/server-login/v1"u8);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static ReadOnlySpan<byte> Magic => "NDSL"u8;

    /// <summary>Creates a store for the given file path.</summary>
    public DpapiServerLoginStateStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    /// <summary>Absolute path of the DPAPI blob.</summary>
    public string FilePath { get; }

    /// <inheritdoc />
    [SupportedOSPlatform("windows")]
    public async Task<ServerLoginRecord?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        byte[] blob = await File.ReadAllBytesAsync(FilePath, cancellationToken).ConfigureAwait(false);
        byte[] payload;
        try
        {
            payload = ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException ex)
        {
            throw new ServerLoginException(
                ServerLoginError.StoreFailure,
                "The server login record could not be decrypted or was tampered with.",
                ex);
        }

        try
        {
            return Deserialize(payload);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or DecoderFallbackException)
        {
            throw new ServerLoginException(
                ServerLoginError.StoreFailure,
                "The server login record is invalid.",
                ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    /// <inheritdoc />
    [SupportedOSPlatform("windows")]
    public async Task SaveAsync(ServerLoginRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        byte[] payload = Serialize(record);
        byte[] blob;
        try
        {
            blob = ProtectedData.Protect(payload, Entropy, DataProtectionScope.CurrentUser);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }

        string tempPath = FilePath + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tempPath, blob, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, FilePath, overwrite: true);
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

    /// <inheritdoc />
    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(FilePath))
        {
            File.Delete(FilePath);
        }

        return Task.CompletedTask;
    }

    private static byte[] Serialize(ServerLoginRecord record)
    {
        ServerEndpointError endpointError = ServerEndpoint.Validate(record.ServerUrl.AbsoluteUri, out Uri? endpoint);
        if (endpointError != ServerEndpointError.None || endpoint is null)
        {
            throw new ArgumentException("Server URL is invalid.", nameof(record));
        }

        ServerKeyValidationError keyError = ServerKeyPolicy.Validate(record.ServerKey);
        if (keyError != ServerKeyValidationError.None)
        {
            throw new ArgumentException("Server key is invalid.", nameof(record));
        }

        byte[] fingerprint = Convert.FromHexString(record.DeviceFingerprintHex);
        if (fingerprint.Length != FingerprintSize)
        {
            throw new ArgumentException("Device fingerprint must be a SHA-256 hex string.", nameof(record));
        }

        byte[] url = Encoding.UTF8.GetBytes(endpoint.AbsoluteUri);
        byte[] key = Encoding.UTF8.GetBytes(record.ServerKey);
        try
        {
            byte[] payload = new byte[HeaderSize + url.Length + key.Length];
            Magic.CopyTo(payload);
            payload[MagicSize] = CurrentVersion;
            BinaryPrimitives.WriteInt64BigEndian(
                payload.AsSpan(MagicSize + 1, 8),
                record.LoggedInAtUtc.ToUnixTimeMilliseconds());
            BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(MagicSize + 9, 2), checked((ushort)url.Length));
            BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(MagicSize + 11, 2), checked((ushort)key.Length));
            fingerprint.CopyTo(payload.AsSpan(MagicSize + 13, FingerprintSize));
            url.CopyTo(payload.AsSpan(HeaderSize));
            key.CopyTo(payload.AsSpan(HeaderSize + url.Length));
            return payload;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static ServerLoginRecord Deserialize(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < HeaderSize)
        {
            throw new InvalidDataException("Server login payload is truncated.");
        }

        if (!payload[..MagicSize].SequenceEqual(Magic))
        {
            throw new InvalidDataException("Server login payload magic is invalid.");
        }

        if (payload[MagicSize] != CurrentVersion)
        {
            throw new InvalidDataException("Server login payload version is not supported.");
        }

        long timestamp = BinaryPrimitives.ReadInt64BigEndian(payload.Slice(MagicSize + 1, 8));
        int urlLength = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(MagicSize + 9, 2));
        int keyLength = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(MagicSize + 11, 2));
        ReadOnlySpan<byte> fingerprintBytes = payload.Slice(MagicSize + 13, FingerprintSize);
        if (urlLength == 0 || keyLength == 0 || payload.Length != HeaderSize + urlLength + keyLength)
        {
            throw new InvalidDataException("Server login payload lengths are invalid.");
        }

        string urlText = StrictUtf8.GetString(payload.Slice(HeaderSize, urlLength));
        string key = StrictUtf8.GetString(payload.Slice(HeaderSize + urlLength, keyLength));

        if (ServerEndpoint.Validate(urlText, out Uri? endpoint) != ServerEndpointError.None || endpoint is null)
        {
            throw new InvalidDataException("Server login payload contains an invalid server URL.");
        }

        if (ServerKeyPolicy.Validate(key) != ServerKeyValidationError.None)
        {
            throw new InvalidDataException("Server login payload contains an invalid server key.");
        }

        return new ServerLoginRecord(
            endpoint,
            key,
            DateTimeOffset.FromUnixTimeMilliseconds(timestamp),
            Convert.ToHexStringLower(fingerprintBytes));
    }
}
