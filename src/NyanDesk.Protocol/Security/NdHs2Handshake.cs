using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using NyanDesk.Core.Devices;

namespace NyanDesk.Protocol.Security;

/// <summary>Handshake role in ND-HS/2.</summary>
public enum NdHs2Role
{
    /// <summary>Controller side; sends ClientHello and opens the data channel.</summary>
    Initiator = 0,

    /// <summary>Host side; answers ServerHello and completes the channel.</summary>
    Responder = 1,
}

/// <summary>Lifecycle of an ND-HS/2 handshake.</summary>
public enum NdHs2State
{
    /// <summary>No message exchanged yet.</summary>
    Created = 0,

    /// <summary>Initiator sent ClientHello and waits for ServerHello.</summary>
    AwaitingServerHello = 1,

    /// <summary>Responder waits for ClientHello.</summary>
    AwaitingClientHello = 2,

    /// <summary>Responder waits for the client signature.</summary>
    AwaitingClientAuth = 3,

    /// <summary>Responder waits for the client Finished MAC.</summary>
    AwaitingClientFinished = 4,

    /// <summary>Initiator waits for the server Finished MAC.</summary>
    AwaitingServerFinished = 5,

    /// <summary>Both sides authenticated; <see cref="NdHs2Handshake.Channel"/> is ready.</summary>
    Complete = 6,

    /// <summary>The handshake failed and must be discarded.</summary>
    Failed = 7,
}

/// <summary>ND-HS/2 parameter overrides; defaults match Spec §13.3.</summary>
public sealed record NdHs2Options
{
    /// <summary>Packets per key before a rekey is requested.</summary>
    public ulong MaxPacketsPerKey { get; init; } = 1UL << 32;

    /// <summary>Wall-clock lifetime of a key before a rekey is requested.</summary>
    public TimeSpan KeyLifetime { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>Result of feeding one handshake message into the state machine.</summary>
/// <param name="Outbound">Messages to send in order; empty when only waiting.</param>
/// <param name="Completed">Whether the handshake finished and the channel is ready.</param>
public sealed record NdHs2StepResult(IReadOnlyList<byte[]> Outbound, bool Completed);

/// <summary>
/// ND-HS/2 data-plane handshake (Spec §13.3, §17.5): ephemeral X25519, Ed25519
/// identity signatures, HKDF-SHA256 key schedule, AES-256-GCM data channel,
/// six-digit SAS and transcript-bound Finished MACs.
/// </summary>
public sealed class NdHs2Handshake : IDisposable
{
    private const byte HandshakeVersion = 2;
    private const int NonceSize = 32;
    private const int MacSize = 32;
    private const int SignatureSize = DeviceIdentity.SignatureSize;

    private static readonly byte[] SignatureDomain = Encoding.ASCII.GetBytes("ND-HS/2\x00");
    private static readonly byte[] FinishedDomain = Encoding.ASCII.GetBytes("nd/hs2/finished");

    private readonly DeviceIdentity _identity;
    private readonly NdHs2Options _options;
    private readonly bool _isInitiator;
    private readonly MemoryStream _transcript = new();
    private readonly X25519EphemeralKey _ephemeral;
    private readonly byte[] _localRandom;

    private byte[]? _sharedSecret;
    private byte[]? _clientRandom;
    private byte[]? _serverRandom;
    private byte[]? _peerPublicKey;
    private byte[] _clientFinishedKey = [];
    private byte[] _serverFinishedKey = [];
    private byte[]? _clientAuthMessage;
    private bool _disposed;

    private NdHs2Handshake(DeviceIdentity identity, NdHs2Role role, NdHs2Options options)
    {
        ArgumentNullException.ThrowIfNull(identity);
        _identity = identity;
        _options = options;
        _isInitiator = role == NdHs2Role.Initiator;
        _ephemeral = new X25519EphemeralKey();
        _localRandom = RandomNumberGenerator.GetBytes(NonceSize);
    }

    /// <summary>Creates the controller side of a handshake.</summary>
    public static NdHs2Handshake CreateInitiator(DeviceIdentity identity, NdHs2Options? options = null) =>
        new(identity, NdHs2Role.Initiator, options ?? new NdHs2Options());

    /// <summary>Creates the host side of a handshake.</summary>
    public static NdHs2Handshake CreateResponder(DeviceIdentity identity, NdHs2Options? options = null) =>
        new(identity, NdHs2Role.Responder, options ?? new NdHs2Options());

    /// <summary>Current state.</summary>
    public NdHs2State State { get; private set; } = NdHs2State.Created;

    /// <summary>Role of this side.</summary>
    public NdHs2Role Role => _isInitiator ? NdHs2Role.Initiator : NdHs2Role.Responder;

    /// <summary>Six-digit short authentication string, available once the peer signed the transcript.</summary>
    public string? SasCode { get; private set; }

    /// <summary>Peer Ed25519 public key, available after ServerHello/ClientHello.</summary>
    public byte[]? PeerPublicKey => _peerPublicKey;

    /// <summary>Established data channel, available when <see cref="State"/> is <see cref="NdHs2State.Complete"/>.</summary>
    public SecureChannel? Channel { get; private set; }

    /// <summary>
    /// Transfers ownership of the established channel to the caller. The handshake
    /// no longer disposes it, which lets a long-lived session outlive the handshake.
    /// </summary>
    public SecureChannel DetachChannel()
    {
        SecureChannel channel = Channel
            ?? throw new InvalidOperationException("The handshake has not completed.");
        Channel = null;
        return channel;
    }

    /// <summary>Starts the initiator handshake by producing ClientHello.</summary>
    public byte[] Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_isInitiator)
        {
            throw new InvalidOperationException("Only the initiator starts the handshake.");
        }

        if (State != NdHs2State.Created)
        {
            throw new InvalidOperationException("The handshake has already started.");
        }

        _clientRandom = _localRandom;
        byte[] message = EncodeClientHello();
        AppendTranscript(message);
        State = NdHs2State.AwaitingServerHello;
        return message;
    }

    /// <summary>Feeds exactly one handshake message and returns the messages to send next.</summary>
    /// <exception cref="ProtocolException">The message is malformed or fails authentication.</exception>
    public NdHs2StepResult Accept(ReadOnlySpan<byte> message)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            HandshakeMessageType type = ReadMessage(message, out ReadOnlySpan<byte> body);
            return State switch
            {
                NdHs2State.Created when !_isInitiator && type == HandshakeMessageType.ClientHello =>
                    AcceptClientHello(body),
                NdHs2State.AwaitingClientHello when type == HandshakeMessageType.ClientHello => AcceptClientHello(body),
                NdHs2State.AwaitingServerHello when type == HandshakeMessageType.ServerHello => AcceptServerHello(body),
                NdHs2State.AwaitingClientAuth when type == HandshakeMessageType.ClientAuth => AcceptClientAuth(body),
                NdHs2State.AwaitingClientFinished when type == HandshakeMessageType.ClientFinished => AcceptClientFinished(body),
                NdHs2State.AwaitingServerFinished when type == HandshakeMessageType.ServerFinished => AcceptServerFinished(body),
                _ => throw new ProtocolException(
                    ProtocolErrorCode.AuthFailed,
                    $"Unexpected handshake message {type} in state {State}."),
            };
        }
        catch (ProtocolException)
        {
            State = NdHs2State.Failed;
            throw;
        }
    }

    private NdHs2StepResult AcceptClientHello(ReadOnlySpan<byte> body)
    {
        const int expected = 1 + 4 + NonceSize + X25519EphemeralKey.KeySize + DeviceIdentity.PublicKeySize;
        if (body.Length != expected || body[0] != HandshakeVersion)
        {
            throw new ProtocolException(ProtocolErrorCode.VersionMismatch, "Unsupported ClientHello.");
        }

        _clientRandom = body.Slice(5, NonceSize).ToArray();
        byte[] clientEphemeral = body.Slice(5 + NonceSize, X25519EphemeralKey.KeySize).ToArray();
        _peerPublicKey = body.Slice(5 + NonceSize + X25519EphemeralKey.KeySize, DeviceIdentity.PublicKeySize).ToArray();

        byte[] clientHello = EncodeMessage(HandshakeMessageType.ClientHello, body);
        AppendTranscript(clientHello);

        _sharedSecret = _ephemeral.Agree(clientEphemeral);
        _serverRandom = _localRandom;

        byte[] serverHelloBody = new byte[1 + 4 + NonceSize + X25519EphemeralKey.KeySize + DeviceIdentity.PublicKeySize + SignatureSize];
        serverHelloBody[0] = HandshakeVersion;
        BinaryPrimitives.WriteUInt32BigEndian(serverHelloBody.AsSpan(1), 0);
        _serverRandom.CopyTo(serverHelloBody.AsSpan(5));
        _ephemeral.PublicKey.CopyTo(serverHelloBody.AsSpan(5 + NonceSize));
        _identity.PublicKey.CopyTo(serverHelloBody.AsSpan(5 + NonceSize + X25519EphemeralKey.KeySize));

        byte[] signature = SignTranscript(SignatureDomain, "server", [.. _transcript.ToArray(), .. serverHelloBody.AsSpan(0, serverHelloBody.Length - SignatureSize)]);
        signature.CopyTo(serverHelloBody.AsSpan(serverHelloBody.Length - SignatureSize));

        byte[] serverHello = EncodeMessage(HandshakeMessageType.ServerHello, serverHelloBody);
        AppendTranscript(serverHello);
        State = NdHs2State.AwaitingClientAuth;
        return new NdHs2StepResult([serverHello], false);
    }

    private NdHs2StepResult AcceptServerHello(ReadOnlySpan<byte> body)
    {
        const int unsignedLength = 1 + 4 + NonceSize + X25519EphemeralKey.KeySize + DeviceIdentity.PublicKeySize;
        if (body.Length != unsignedLength + SignatureSize || body[0] != HandshakeVersion)
        {
            throw new ProtocolException(ProtocolErrorCode.VersionMismatch, "Unsupported ServerHello.");
        }

        _serverRandom = body.Slice(5, NonceSize).ToArray();
        byte[] serverEphemeral = body.Slice(5 + NonceSize, X25519EphemeralKey.KeySize).ToArray();
        _peerPublicKey = body.Slice(unsignedLength - DeviceIdentity.PublicKeySize, DeviceIdentity.PublicKeySize).ToArray();
        byte[] signature = body.Slice(unsignedLength, SignatureSize).ToArray();

        byte[] signedData = [.. _transcript.ToArray(), .. body[..unsignedLength]];
        if (!DeviceIdentity.Verify(_peerPublicKey, BuildSignatureInput(SignatureDomain, "server", signedData), signature))
        {
            throw new ProtocolException(ProtocolErrorCode.AuthFailed, "ServerHello signature is invalid.");
        }

        byte[] serverHello = EncodeMessage(HandshakeMessageType.ServerHello, body);
        AppendTranscript(serverHello);

        _sharedSecret = _ephemeral.Agree(serverEphemeral);

        byte[] transcript = _transcript.ToArray();
        byte[] clientSignature = SignTranscript(SignatureDomain, "client", transcript);
        byte[] clientAuth = EncodeMessage(HandshakeMessageType.ClientAuth, clientSignature);
        AppendTranscript(clientAuth);
        _clientAuthMessage = clientAuth;

        DeriveKeys(_transcript.ToArray());
        byte[] finished = Mac(_clientFinishedKey, _transcript.ToArray());
        byte[] clientFinished = EncodeMessage(HandshakeMessageType.ClientFinished, finished);
        AppendTranscript(clientFinished);

        State = NdHs2State.AwaitingServerFinished;
        return new NdHs2StepResult([clientAuth, clientFinished], false);
    }

    private NdHs2StepResult AcceptClientAuth(ReadOnlySpan<byte> body)
    {
        if (body.Length != SignatureSize)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Malformed ClientAuth.");
        }

        byte[] transcript = _transcript.ToArray();
        if (!DeviceIdentity.Verify(_peerPublicKey, BuildSignatureInput(SignatureDomain, "client", transcript), body))
        {
            throw new ProtocolException(ProtocolErrorCode.AuthFailed, "ClientAuth signature is invalid.");
        }

        byte[] clientAuth = EncodeMessage(HandshakeMessageType.ClientAuth, body);
        AppendTranscript(clientAuth);
        _clientAuthMessage = clientAuth;

        DeriveKeys(_transcript.ToArray());
        State = NdHs2State.AwaitingClientFinished;
        return new NdHs2StepResult([], false);
    }

    private NdHs2StepResult AcceptClientFinished(ReadOnlySpan<byte> body)
    {
        if (body.Length != MacSize)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Malformed client Finished.");
        }

        byte[] expected = Mac(_clientFinishedKey, _transcript.ToArray());
        if (!CryptographicOperations.FixedTimeEquals(expected, body))
        {
            throw new ProtocolException(ProtocolErrorCode.AuthFailed, "Client Finished MAC is invalid.");
        }

        AppendTranscript(EncodeMessage(HandshakeMessageType.ClientFinished, body));

        byte[] serverFinished = Mac(_serverFinishedKey, _transcript.ToArray());
        byte[] message = EncodeMessage(HandshakeMessageType.ServerFinished, serverFinished);
        AppendTranscript(message);
        Complete();
        return new NdHs2StepResult([message], true);
    }

    private NdHs2StepResult AcceptServerFinished(ReadOnlySpan<byte> body)
    {
        if (body.Length != MacSize)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Malformed server Finished.");
        }

        byte[] expected = Mac(_serverFinishedKey, _transcript.ToArray());
        if (!CryptographicOperations.FixedTimeEquals(expected, body))
        {
            throw new ProtocolException(ProtocolErrorCode.AuthFailed, "Server Finished MAC is invalid.");
        }

        AppendTranscript(EncodeMessage(HandshakeMessageType.ServerFinished, body));
        Complete();
        return new NdHs2StepResult([], true);
    }

    private void DeriveKeys(byte[] transcript)
    {
        if (_sharedSecret is null || _clientRandom is null || _serverRandom is null)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Handshake state is incomplete.");
        }

        byte[] salt = SHA256.HashData([.. Encoding.ASCII.GetBytes("NyanDesk-ND-HS-2\x00"), .. _clientRandom, .. _serverRandom]);
        byte[] prk = HKDF.Extract(HashAlgorithmName.SHA256, _sharedSecret, salt);
        byte[] transcriptHash = SHA256.HashData(transcript);

        byte[] clientToServerKey = HKDF.Expand(HashAlgorithmName.SHA256, prk, 32, [.. Encoding.ASCII.GetBytes("nd/hs2/c2s\x00"), .. transcriptHash]);
        byte[] serverToClientKey = HKDF.Expand(HashAlgorithmName.SHA256, prk, 32, [.. Encoding.ASCII.GetBytes("nd/hs2/s2c\x00"), .. transcriptHash]);
        byte[] clientNonceSalt = HKDF.Expand(HashAlgorithmName.SHA256, prk, 4, [.. Encoding.ASCII.GetBytes("nd/hs2/nc\x00"), .. transcriptHash]);
        byte[] serverNonceSalt = HKDF.Expand(HashAlgorithmName.SHA256, prk, 4, [.. Encoding.ASCII.GetBytes("nd/hs2/ns\x00"), .. transcriptHash]);

        _clientFinishedKey = HKDF.Expand(HashAlgorithmName.SHA256, prk, 32, [.. Encoding.ASCII.GetBytes("nd/hs2/fc\x00"), .. transcriptHash]);
        _serverFinishedKey = HKDF.Expand(HashAlgorithmName.SHA256, prk, 32, [.. Encoding.ASCII.GetBytes("nd/hs2/fs\x00"), .. transcriptHash]);

        byte[] sasBytes = HKDF.Expand(HashAlgorithmName.SHA256, prk, 8, [.. Encoding.ASCII.GetBytes("nd/hs2/sas\x00"), .. transcriptHash]);
        SasCode = (BinaryPrimitives.ReadUInt64BigEndian(sasBytes) % 1_000_000UL).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

        Channel = new SecureChannel(
            clientToServerKey,
            serverToClientKey,
            clientNonceSalt,
            serverNonceSalt,
            _isInitiator,
            _options);

        CryptographicOperations.ZeroMemory(prk);
        CryptographicOperations.ZeroMemory(_sharedSecret);
        _sharedSecret = null;
    }

    private void Complete()
    {
        State = NdHs2State.Complete;
    }

    private byte[] EncodeClientHello()
    {
        byte[] body = new byte[1 + 4 + NonceSize + X25519EphemeralKey.KeySize + DeviceIdentity.PublicKeySize];
        body[0] = HandshakeVersion;
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(1), 0);
        _localRandom.CopyTo(body.AsSpan(5));
        _ephemeral.PublicKey.CopyTo(body.AsSpan(5 + NonceSize));
        _identity.PublicKey.CopyTo(body.AsSpan(5 + NonceSize + X25519EphemeralKey.KeySize));
        return EncodeMessage(HandshakeMessageType.ClientHello, body);
    }

    private byte[] SignTranscript(byte[] domain, string role, byte[] transcript) =>
        _identity.Sign(BuildSignatureInput(domain, role, transcript));

    private static byte[] BuildSignatureInput(byte[] domain, string role, byte[] transcript) =>
        [.. domain, .. Encoding.ASCII.GetBytes(role), 0, .. transcript];

    private static byte[] Mac(byte[] key, byte[] transcript)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash([.. FinishedDomain, .. transcript]);
    }

    private void AppendTranscript(byte[] message) => _transcript.Write(message, 0, message.Length);

    private static byte[] EncodeMessage(HandshakeMessageType type, ReadOnlySpan<byte> body)
    {
        byte[] message = new byte[3 + body.Length];
        message[0] = (byte)type;
        BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(1), (ushort)body.Length);
        body.CopyTo(message.AsSpan(3));
        return message;
    }

    private static HandshakeMessageType ReadMessage(ReadOnlySpan<byte> message, out ReadOnlySpan<byte> body)
    {
        if (message.Length < 3)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Handshake message is truncated.");
        }

        int length = BinaryPrimitives.ReadUInt16BigEndian(message[1..]);
        if (message.Length != 3 + length)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Handshake message length mismatch.");
        }

        var type = (HandshakeMessageType)message[0];
        if (type is < HandshakeMessageType.ClientHello or > HandshakeMessageType.ServerFinished)
        {
            throw new ProtocolException(ProtocolErrorCode.Internal, "Unknown handshake message type.");
        }

        body = message[3..];
        return type;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ephemeral.Dispose();
        _transcript.Dispose();
        Channel?.Dispose();
        CryptographicOperations.ZeroMemory(_clientFinishedKey);
        CryptographicOperations.ZeroMemory(_serverFinishedKey);
        if (_sharedSecret is not null)
        {
            CryptographicOperations.ZeroMemory(_sharedSecret);
        }
    }

    private enum HandshakeMessageType : byte
    {
        ClientHello = 1,
        ServerHello = 2,
        ClientAuth = 3,
        ClientFinished = 4,
        ServerFinished = 5,
    }
}
