using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace NyanDesk.Core.Servers;

/// <summary>
/// Plaintext serialization shared by the DPAPI and encrypted-file login stores.
/// Layout: magic "NDSL" | version 1 | loggedInAt (i64 BE) | urlLen (u16) | keyLen (u16) |
/// device fingerprint (32) | URL (UTF-8) | server key (UTF-8).
/// </summary>
internal static class ServerLoginStateSerializer
{
    private const int MagicSize = 4;
    private const byte CurrentVersion = 1;
    private const int FingerprintSize = 32;
    private const int HeaderSize = MagicSize + 1 + 8 + 2 + 2 + FingerprintSize;

    private static ReadOnlySpan<byte> Magic => "NDSL"u8;
    private static readonly UTF8Encoding StrictUtf8 =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static byte[] Serialize(ServerLoginRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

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

    public static ServerLoginRecord Deserialize(ReadOnlySpan<byte> payload)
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
