using System.Security.Cryptography;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol.Input;
using NyanDesk.Protocol.Media;
using NyanDesk.Protocol.Transport;

namespace NyanDesk.Protocol.Security;

/// <summary>
/// End-to-end encrypted session running over any <see cref="IMessageTransport"/>.
/// All frames are AEAD-protected by <see cref="SecureChannel"/>; transports only see
/// ciphertext, so relays and servers remain zero-knowledge.
/// </summary>
public sealed class SecureSession : IAsyncDisposable
{
    private readonly SecureChannel _channel;
    private readonly IMessageTransport _transport;
    private bool _disposed;

    private SecureSession(
        SecureChannel channel,
        IMessageTransport transport,
        byte[] peerPublicKey,
        string sasCode,
        bool isInitiator)
    {
        _channel = channel;
        _transport = transport;
        PeerPublicKey = peerPublicKey;
        SasCode = sasCode;
        IsInitiator = isInitiator;
    }

    /// <summary>Whether this side opened the ND-HS/2 handshake.</summary>
    public bool IsInitiator { get; }

    /// <summary>Peer Ed25519 identity key.</summary>
    public byte[] PeerPublicKey { get; }

    /// <summary>Six-digit SAS; the UI must display it for first-time pairing.</summary>
    public string SasCode { get; }

    /// <summary>Underlying transport label.</summary>
    public string TransportKind => _transport.Kind;

    /// <summary>Key epoch of the data channel.</summary>
    public int KeyEpoch => _channel.KeyEpoch;

    /// <summary>Whether the data channel should be rekeyed.</summary>
    public bool NeedsRekey => _channel.NeedsRekey;

    /// <summary>Encrypts and sends one control or media frame.</summary>
    public async ValueTask SendAsync(
        FrameType type,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        byte[] frame = _channel.Encrypt(type, payload.Span);
        await _transport.SendAsync(frame, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Receives and authenticates one frame; throws on replay or tampering.</summary>
    public async ValueTask<ProtocolFrame> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        byte[]? frameBytes = await _transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
        if (frameBytes is null)
        {
            throw new ProtocolException(ProtocolErrorCode.DeviceOffline, "The peer closed the data channel.");
        }

        if (!_channel.TryDecrypt(frameBytes, out ProtocolFrame? frame, out ProtocolErrorCode error) || frame is null)
        {
            throw new ProtocolException(error, "The data channel rejected an unauthentic frame.");
        }

        return frame;
    }

    /// <summary>Encrypts and sends one input datagram.</summary>
    public ValueTask SendInputAsync(
        IReadOnlyList<InputEvent> events,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        InputEvent[] items = [.. events];
        byte[] payload = InputEventCodec.Encode(items);
        return SendAsync(FrameType.Input, payload, cancellationToken);
    }

    /// <summary>Encrypts and sends a cursor update.</summary>
    public ValueTask SendCursorAsync(CursorUpdate update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        return SendAsync(FrameType.Cursor, update.Encode(), cancellationToken);
    }

    /// <summary>Fragments and sends one encoded video frame.</summary>
    public async ValueTask SendVideoAsync(
        ulong frameId,
        ReadOnlyMemory<byte> frame,
        VideoFrameFlags flags = VideoFrameFlags.None,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<byte[]> fragments = VideoFrameCodec.Fragment(frameId, frame.Span, (ushort)flags);
        foreach (byte[] fragment in fragments)
        {
            await SendAsync(FrameType.Video, fragment, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Sends a graceful disconnect frame.</summary>
    public ValueTask SendDisconnectAsync(CancellationToken cancellationToken = default) =>
        SendAsync(FrameType.Disconnect, ReadOnlyMemory<byte>.Empty, cancellationToken);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _channel.Dispose();
        await _transport.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Creates a session over an already-handshaken channel (used by tests).</summary>
    internal static SecureSession FromChannel(
        SecureChannel channel,
        IMessageTransport transport,
        byte[] peerPublicKey,
        string sasCode,
        bool isInitiator) =>
        new(channel, transport, peerPublicKey, sasCode, isInitiator);
}

/// <summary>Runs the ND-HS/2 handshake over a message transport.</summary>
public static class SecureSessionHandshake
{
    /// <summary>Default handshake timeout.</summary>
    public static TimeSpan DefaultTimeout => TimeSpan.FromSeconds(10);

    /// <summary>
    /// Exchanges ND-HS/2 messages and returns a ready session. When
    /// <paramref name="expectedPeerPublicKey"/> is set the peer identity must match
    /// (TOFU pinning); a mismatch fails with <see cref="ProtocolErrorCode.AuthFailed"/>.
    /// </summary>
    public static async Task<SecureSession> EstablishAsync(
        IMessageTransport transport,
        DeviceIdentity identity,
        bool isInitiator,
        byte[]? expectedPeerPublicKey = null,
        NdHs2Options? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(identity);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DefaultTimeout);

        using NdHs2Handshake handshake = isInitiator
            ? NdHs2Handshake.CreateInitiator(identity, options)
            : NdHs2Handshake.CreateResponder(identity, options);

        if (isInitiator)
        {
            await transport.SendAsync(handshake.Start(), timeout.Token).ConfigureAwait(false);
        }

        while (handshake.State != NdHs2State.Complete)
        {
            byte[]? message = await transport.ReceiveAsync(timeout.Token).ConfigureAwait(false);
            if (message is null)
            {
                throw new ProtocolException(ProtocolErrorCode.AuthFailed, "The peer closed during the handshake.");
            }

            NdHs2StepResult step = handshake.Accept(message);
            foreach (byte[] outbound in step.Outbound)
            {
                await transport.SendAsync(outbound, timeout.Token).ConfigureAwait(false);
            }

            if (step.Completed)
            {
                break;
            }
        }

        byte[] peerKey = handshake.PeerPublicKey
            ?? throw new ProtocolException(ProtocolErrorCode.AuthFailed, "The handshake produced no peer key.");

        if (expectedPeerPublicKey is not null &&
            (expectedPeerPublicKey.Length != peerKey.Length ||
             !CryptographicOperations.FixedTimeEquals(expectedPeerPublicKey, peerKey)))
        {
            throw new ProtocolException(ProtocolErrorCode.AuthFailed, "The peer identity does not match the pinned key.");
        }

        SecureChannel channel = handshake.DetachChannel();
        return SecureSession.FromChannel(
            channel,
            transport,
            peerKey,
            handshake.SasCode ?? string.Empty,
            isInitiator);
    }
}
