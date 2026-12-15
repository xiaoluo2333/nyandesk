using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Parameters;

namespace NyanDesk.Protocol.Security;

/// <summary>
/// Ephemeral X25519 key pair (RFC 7748) used by ND-HS/2 and session rekeying.
/// The private scalar lives only in memory and is cleared on dispose.
/// </summary>
public sealed class X25519EphemeralKey : IDisposable
{
    /// <summary>Public key and shared secret length in bytes.</summary>
    public const int KeySize = 32;

    private readonly X25519PrivateKeyParameters _privateKey;
    private readonly byte[] _scalar;
    private bool _disposed;

    /// <summary>Creates a key pair from a fresh CSPRNG seed.</summary>
    public X25519EphemeralKey()
        : this(RandomNumberGenerator.GetBytes(KeySize))
    {
    }

    private X25519EphemeralKey(byte[] scalar)
    {
        _scalar = scalar;
        _privateKey = new X25519PrivateKeyParameters(scalar, 0);
        PublicKey = _privateKey.GeneratePublicKey().GetEncoded();
    }

    /// <summary>Raw 32-byte public key.</summary>
    public byte[] PublicKey { get; }

    /// <summary>Computes the shared secret with <paramref name="peerPublicKey"/>.</summary>
    /// <exception cref="ProtocolException">The peer key is invalid or produces an all-zero secret.</exception>
    public byte[] Agree(ReadOnlySpan<byte> peerPublicKey)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (peerPublicKey.Length != KeySize)
        {
            throw new ProtocolException(ProtocolErrorCode.AuthFailed, "X25519 peer key must be 32 bytes.");
        }

        var agreement = new X25519Agreement();
        agreement.Init(_privateKey);
        byte[] shared = new byte[agreement.AgreementSize];

        try
        {
            agreement.CalculateAgreement(new X25519PublicKeyParameters(peerPublicKey.ToArray(), 0), shared, 0);
        }
        catch (InvalidOperationException ex)
        {
            throw new ProtocolException(ProtocolErrorCode.AuthFailed, "X25519 agreement failed.", ex);
        }

        if (CryptographicOperations.FixedTimeEquals(shared, new byte[KeySize]))
        {
            CryptographicOperations.ZeroMemory(shared);
            throw new ProtocolException(ProtocolErrorCode.AuthFailed, "X25519 produced a low-order shared secret.");
        }

        return shared;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CryptographicOperations.ZeroMemory(_scalar);
    }
}
