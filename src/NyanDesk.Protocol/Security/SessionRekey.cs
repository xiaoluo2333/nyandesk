using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace NyanDesk.Protocol.Security;

/// <summary>
/// Two-message session rekey (Spec §13.3): X25519 ephemeral exchange bound to the
/// current keys through HKDF-SHA256. Messages are carried inside
/// <see cref="FrameType.Rekey"/> frames on the reliable control stream.
/// </summary>
public static class SessionRekey
{
    /// <summary>Request and response body size: one byte type plus the 32-byte public key.</summary>
    public const int MessageSize = 1 + X25519EphemeralKey.KeySize;

    private const byte RequestType = 1;
    private const byte ResponseType = 2;
    private const byte ConfirmType = 3;

    /// <summary>Builds a rekey request and keeps the ephemeral private key until the response arrives.</summary>
    public static byte[] CreateRequest(out X25519EphemeralKey key)
    {
        key = new X25519EphemeralKey();
        byte[] message = new byte[MessageSize];
        message[0] = RequestType;
        key.PublicKey.CopyTo(message.AsSpan(1));
        return message;
    }

    /// <summary>
    /// Answers a rekey request, applies the new keys immediately and returns the
    /// response message. The caller must dispose <paramref name="key"/>.
    /// </summary>
    public static byte[] AcceptRequest(SecureChannel channel, ReadOnlySpan<byte> request, out X25519EphemeralKey key)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (request.Length != MessageSize || request[0] != RequestType)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Malformed rekey request.");
        }

        key = new X25519EphemeralKey();
        byte[] shared = key.Agree(request[1..]);
        channel.ApplyRekey(Derive(channel, shared));

        byte[] response = new byte[MessageSize];
        response[0] = ResponseType;
        key.PublicKey.CopyTo(response.AsSpan(1));
        return response;
    }

    /// <summary>
    /// Completes the initiator side: validates the response, applies the new keys
    /// and returns a confirmation to send under the new key.
    /// </summary>
    public static byte[] CompleteInitiator(SecureChannel channel, X25519EphemeralKey key, ReadOnlySpan<byte> response)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(key);

        if (response.Length != MessageSize || response[0] != ResponseType)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Malformed rekey response.");
        }

        byte[] shared = key.Agree(response[1..]);
        channel.ApplyRekey(Derive(channel, shared));
        return [ConfirmType];
    }

    /// <summary>Validates a rekey confirmation on the responder side.</summary>
    public static bool IsConfirmation(ReadOnlySpan<byte> message) =>
        message.Length == 1 && message[0] == ConfirmType;

    private static RekeyMaterial Derive(SecureChannel channel, byte[] shared)
    {
        (byte[] clientToServerKey, byte[] serverToClientKey, byte[] clientSalt, byte[] serverSalt) = channel.ExportKeys();

        byte[] salt = SHA256.HashData([.. clientToServerKey, .. serverToClientKey, .. clientSalt, .. serverSalt]);
        byte[] prk = HKDF.Extract(HashAlgorithmName.SHA256, shared, salt);

        byte[] info = new byte[Encoding.ASCII.GetByteCount("nd/hs2/rekey\x00") + 4];
        Encoding.ASCII.GetBytes("nd/hs2/rekey\x00").CopyTo(info, 0);
        BinaryPrimitives.WriteUInt32BigEndian(info.AsSpan(info.Length - 4), (uint)channel.KeyEpoch);

        byte[] output = HKDF.Expand(HashAlgorithmName.SHA256, prk, 72, info);
        var material = new RekeyMaterial(
            output[..32],
            output[32..64],
            output[64..68],
            output[68..72]);

        CryptographicOperations.ZeroMemory(prk);
        CryptographicOperations.ZeroMemory(shared);
        CryptographicOperations.ZeroMemory(salt);
        return material;
    }
}
