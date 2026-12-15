using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;

namespace NyanDesk.Protocol.Security;

/// <summary>
/// AES-256-GCM data channel established by ND-HS/2. Frames use the nd/1 header as
/// AEAD associated data; nonces combine a 32-bit per-direction salt with the
/// 64-bit sequence number; a 1024-packet replay window protects the receiver.
/// </summary>
public sealed class SecureChannel : IDisposable
{
    /// <summary>AEAD tag length in bytes.</summary>
    public const int TagSize = 16;

    private const int PreviousKeyFrameBudget = 64;
    private static readonly TimeSpan PreviousKeyLifetime = TimeSpan.FromSeconds(2);

    private readonly byte[] _sendKey;
    private readonly byte[] _receiveKey;
    private readonly byte[] _sendSalt;
    private readonly byte[] _receiveSalt;
    private readonly bool _isInitiator;
    private readonly ulong _maxPacketsPerKey;
    private readonly TimeSpan _keyLifetime;

    private readonly ReplayWindow _replayWindow = new();
    private AesGcm _send = null!;
    private AesGcm _receive = null!;
    private ulong _sendSequence;
    private long _keyCreatedAt = Stopwatch.GetTimestamp();

    private AesGcm? _previousReceive;
    private byte[]? _previousReceiveSalt;
    private readonly ReplayWindow _previousWindow = new();
    private long _previousDeadline;
    private int _previousBudget;
    private bool _disposed;

    internal SecureChannel(
        byte[] clientToServerKey,
        byte[] serverToClientKey,
        byte[] clientNonceSalt,
        byte[] serverNonceSalt,
        bool isInitiator,
        NdHs2Options options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _isInitiator = isInitiator;
        _maxPacketsPerKey = options.MaxPacketsPerKey == 0 ? 1UL << 32 : options.MaxPacketsPerKey;
        _keyLifetime = options.KeyLifetime <= TimeSpan.Zero ? TimeSpan.FromMinutes(10) : options.KeyLifetime;

        _sendKey = isInitiator ? clientToServerKey : serverToClientKey;
        _receiveKey = isInitiator ? serverToClientKey : clientToServerKey;
        _sendSalt = isInitiator ? clientNonceSalt : serverNonceSalt;
        _receiveSalt = isInitiator ? serverNonceSalt : clientNonceSalt;

        _send = new AesGcm(_sendKey, TagSize);
        _receive = new AesGcm(_receiveKey, TagSize);
    }

    /// <summary>Whether this side opened the handshake.</summary>
    public bool IsInitiator => _isInitiator;

    /// <summary>Next outgoing sequence number.</summary>
    public ulong SendSequence => _sendSequence;

    /// <summary>Monotonic key epoch; incremented by each successful rekey.</summary>
    public int KeyEpoch { get; private set; }

    /// <summary>Whether the current key should be replaced (packet or time limit).</summary>
    public bool NeedsRekey =>
        _sendSequence >= _maxPacketsPerKey ||
        Stopwatch.GetElapsedTime(_keyCreatedAt) >= _keyLifetime;

    /// <summary>Packets that may be sent under the current key.</summary>
    public ulong MaxPacketsPerKey => _maxPacketsPerKey;

    /// <summary>
    /// Encrypts one nd/1 frame. The header is authenticated as AAD and carries the
    /// sequence number used for the nonce.
    /// </summary>
    public byte[] Encrypt(
        FrameType type,
        ReadOnlySpan<byte> payload,
        ulong sessionId = 0,
        uint streamId = 0,
        ushort flags = 0,
        ulong? timestampMicroseconds = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (payload.Length > ProtocolConstants.MaxEncodablePayload - TagSize)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Payload is too large for a secure frame.");
        }

        ulong sequence = _sendSequence;
        byte[] frame = new byte[ProtocolFrameHeader.Size + payload.Length + TagSize];
        var header = new ProtocolFrameHeader
        {
            Type = type,
            Flags = flags,
            SessionId = sessionId,
            Sequence = sequence,
            TimestampMicroseconds = timestampMicroseconds ?? ProtocolClock.MonotonicMicroseconds(),
            StreamId = streamId,
            PayloadLength = (uint)(payload.Length + TagSize),
        };
        header.WriteTo(frame);

        Span<byte> nonce = stackalloc byte[12];
        BuildNonce(_sendSalt, sequence, nonce);
        Span<byte> tag = stackalloc byte[TagSize];

        _send.Encrypt(
            nonce,
            payload,
            frame.AsSpan(ProtocolFrameHeader.Size, payload.Length),
            tag,
            frame.AsSpan(0, ProtocolFrameHeader.Size));

        tag.CopyTo(frame.AsSpan(ProtocolFrameHeader.Size + payload.Length));
        _sendSequence++;
        return frame;
    }

    /// <summary>
    /// Decrypts a received frame. Returns <c>false</c> with a protocol error for
    /// malformed frames, replays and authentication failures.
    /// </summary>
    public bool TryDecrypt(
        ReadOnlySpan<byte> frameBytes,
        out ProtocolFrame? frame,
        out ProtocolErrorCode error)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        frame = null;
        error = ProtocolErrorCode.Internal;

        if (!ProtocolFrameHeader.TryRead(frameBytes, out ProtocolFrameHeader header, out error))
        {
            return false;
        }

        if (header.PayloadLength < TagSize)
        {
            return false;
        }

        int expected = ProtocolFrameHeader.Size + (int)header.PayloadLength;
        if (frameBytes.Length != expected)
        {
            return false;
        }

        bool currentWindowAccepts = _replayWindow.WouldAccept(header.Sequence);
        int cipherLength = (int)header.PayloadLength - TagSize;

        if (currentWindowAccepts &&
            TryDecryptWith(_receive, _receiveSalt, frameBytes, header, cipherLength, out byte[]? plaintext))
        {
            _replayWindow.TryAccept(header.Sequence);
            frame = new ProtocolFrame(header with { PayloadLength = (uint)cipherLength }, plaintext!);
            error = ProtocolErrorCode.None;
            return true;
        }

        if (TryDecryptPrevious(frameBytes, header, cipherLength, out plaintext))
        {
            frame = new ProtocolFrame(header with { PayloadLength = (uint)cipherLength }, plaintext!);
            error = ProtocolErrorCode.None;
            return true;
        }

        error = currentWindowAccepts ? ProtocolErrorCode.AuthFailed : ProtocolErrorCode.ReplayDetected;
        return false;
    }

    /// <summary>
    /// Replaces both directions with rekey output. Receivers keep the previous key
    /// for a short grace window so frames already in flight still decrypt.
    /// </summary>
    internal void ApplyRekey(RekeyMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _previousReceive?.Dispose();
        _previousReceive = _receive;
        _previousReceiveSalt = _receiveSalt.ToArray();
        _previousDeadline = Environment.TickCount64 + (long)PreviousKeyLifetime.TotalMilliseconds;
        _previousBudget = PreviousKeyFrameBudget;

        byte[] sendKey = _isInitiator ? material.ClientToServerKey : material.ServerToClientKey;
        byte[] receiveKey = _isInitiator ? material.ServerToClientKey : material.ClientToServerKey;
        byte[] sendSalt = _isInitiator ? material.ClientNonceSalt : material.ServerNonceSalt;
        byte[] receiveSalt = _isInitiator ? material.ServerNonceSalt : material.ClientNonceSalt;

        sendKey.CopyTo(_sendKey, 0);
        receiveKey.CopyTo(_receiveKey, 0);
        sendSalt.CopyTo(_sendSalt, 0);
        receiveSalt.CopyTo(_receiveSalt, 0);

        _send.Dispose();
        _send = new AesGcm(_sendKey, TagSize);
        _receive = new AesGcm(_receiveKey, TagSize);
        _sendSequence = 0;
        _replayWindow.Reset();
        _keyCreatedAt = Stopwatch.GetTimestamp();
        KeyEpoch++;
    }

    /// <summary>Current key material in canonical client-to-server orientation.</summary>
    internal (byte[] ClientToServerKey, byte[] ServerToClientKey, byte[] ClientNonceSalt, byte[] ServerNonceSalt) ExportKeys() =>
        _isInitiator
            ? ((byte[])_sendKey.Clone(), (byte[])_receiveKey.Clone(), (byte[])_sendSalt.Clone(), (byte[])_receiveSalt.Clone())
            : ((byte[])_receiveKey.Clone(), (byte[])_sendKey.Clone(), (byte[])_receiveSalt.Clone(), (byte[])_sendSalt.Clone());

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _send.Dispose();
        _receive.Dispose();
        _previousReceive?.Dispose();
        CryptographicOperations.ZeroMemory(_sendKey);
        CryptographicOperations.ZeroMemory(_receiveKey);
    }

    private bool TryDecryptPrevious(
        ReadOnlySpan<byte> frameBytes,
        ProtocolFrameHeader header,
        int cipherLength,
        out byte[]? plaintext)
    {
        plaintext = null;
        if (_previousReceive is null || _previousReceiveSalt is null || _previousBudget <= 0 ||
            Environment.TickCount64 > _previousDeadline ||
            !_previousWindow.WouldAccept(header.Sequence))
        {
            return false;
        }

        if (!TryDecryptWith(_previousReceive, _previousReceiveSalt, frameBytes, header, cipherLength, out plaintext))
        {
            return false;
        }

        _previousWindow.TryAccept(header.Sequence);
        _previousBudget--;
        if (_previousBudget == 0)
        {
            _previousReceive.Dispose();
            _previousReceive = null;
            _previousReceiveSalt = null;
        }

        return true;
    }

    private static bool TryDecryptWith(
        AesGcm cipher,
        byte[] salt,
        ReadOnlySpan<byte> frameBytes,
        ProtocolFrameHeader header,
        int cipherLength,
        out byte[]? plaintext)
    {
        plaintext = new byte[cipherLength];
        Span<byte> nonce = stackalloc byte[12];
        BuildNonce(salt, header.Sequence, nonce);

        try
        {
            cipher.Decrypt(
                nonce,
                frameBytes.Slice(ProtocolFrameHeader.Size, cipherLength),
                frameBytes.Slice(ProtocolFrameHeader.Size + cipherLength, TagSize),
                plaintext,
                frameBytes[..ProtocolFrameHeader.Size]);
            return true;
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            plaintext = null;
            return false;
        }
    }

    private static void BuildNonce(byte[] salt, ulong sequence, Span<byte> nonce)
    {
        if (salt.Length != 4 || nonce.Length != 12)
        {
            throw new ArgumentException("Nonce layout must be 4-byte salt plus 8-byte sequence.");
        }

        salt.CopyTo(nonce);
        BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], sequence);
    }
}

/// <summary>Rekey output for both directions, in canonical client-to-server order.</summary>
internal sealed record RekeyMaterial(
    byte[] ClientToServerKey,
    byte[] ServerToClientKey,
    byte[] ClientNonceSalt,
    byte[] ServerNonceSalt);
