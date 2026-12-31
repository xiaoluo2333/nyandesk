using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using NyanDesk.Core.Certificates;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol;

namespace NyanDesk.Client;

/// <summary>
/// Client for the NyanDesk control plane: health probe, signed device registration,
/// server-key login and the signaling channel. Requests are signed with the local
/// Ed25519 identity; the private key never leaves <see cref="DeviceIdentityService"/>.
/// </summary>
public sealed class NyanDeskServerClient : IAsyncDisposable
{
    /// <summary>Relative path of the health endpoint.</summary>
    public const string HealthPath = "/api/v1/health";

    /// <summary>Relative path of the device registration endpoint.</summary>
    public const string RegisterPath = "/api/v1/devices/register";

    /// <summary>Relative path of the server-key login endpoint.</summary>
    public const string LoginPath = "/api/v1/auth/server-key";

    /// <summary>Relative path of the session collection.</summary>
    public const string SessionsPath = "/api/v1/sessions";

    /// <summary>Relative path of relay token issuance.</summary>
    public const string RelayTokenPath = "/api/v1/relay/token";

    /// <summary>Relative path of public certificate metadata.</summary>
    public const string CertificateInfoPath = "/api/v1/certificate";

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;
    private readonly DeviceIdentityService _identity;
    private readonly TlsTrustContext? _trust;
    private bool _disposed;

    /// <summary>Creates a client for <paramref name="baseAddress"/>.</summary>
    /// <param name="baseAddress">Server base address, e.g. <c>https://desk.example.com</c>.</param>
    /// <param name="identity">Device identity used to sign requests.</param>
    /// <param name="httpClient">Optional client; when omitted the instance owns it.</param>
    /// <param name="trust">Optional private CA trust context used for TLS validation.</param>
    public NyanDeskServerClient(
        Uri baseAddress,
        DeviceIdentityService identity,
        HttpClient? httpClient = null,
        TlsTrustContext? trust = null)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentNullException.ThrowIfNull(identity);
        BaseAddress = baseAddress;
        _identity = identity;
        _trust = trust;
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? CreateDefaultHttpClient(trust);
        if (_http.BaseAddress is null)
        {
            _http.BaseAddress = baseAddress;
        }
    }

    /// <summary>Server base address.</summary>
    public Uri BaseAddress { get; }

    /// <summary>Fetches server health; no authentication required.</summary>
    public async Task<ServerHealth> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, HealthPath);
        using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        HealthResponse? payload = await ReadJsonAsync<HealthResponse>(response, cancellationToken)
            .ConfigureAwait(false);
        return payload is null
            ? throw new ServerRequestException(ProtocolErrorCode.Internal, "Health response was empty.")
            : new ServerHealth(
                payload.Product,
                payload.Version,
                payload.Protocol,
                payload.ServerTimeUtc,
                payload.DataPlane);
    }

    /// <summary>Fetches public CA and server certificate metadata.</summary>
    public async Task<ServerCertificateInfo> GetCertificateInfoAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, CertificateInfoPath);
        using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        return await ReadJsonAsync<ServerCertificateInfo>(response, cancellationToken).ConfigureAwait(false)
            ?? throw new ServerRequestException(ProtocolErrorCode.Internal, "Certificate response was empty.");
    }

    /// <summary>
    /// Registers the local device. The server derives the same 9-digit device code
    /// from the public key and collision counter, so registration is idempotent.
    /// </summary>
    public async Task<DeviceRegistration> RegisterAsync(
        string? deviceName = null,
        string platform = "unknown",
        int collisionCounter = 0,
        CancellationToken cancellationToken = default)
    {
        var body = new RegisterRequest(collisionCounter, deviceName, platform);
        using HttpResponseMessage response = await SendSignedAsync(
            HttpMethod.Post,
            RegisterPath,
            body,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        RegisterResponse? payload = await ReadJsonAsync<RegisterResponse>(response, cancellationToken)
            .ConfigureAwait(false);
        return payload is null
            ? throw new ServerRequestException(ProtocolErrorCode.Internal, "Registration response was empty.")
            : new DeviceRegistration(
                payload.DeviceCode,
                payload.DeviceCodeDisplay,
                payload.Fingerprint,
                payload.RegisteredAtUtc);
    }

    /// <summary>Exchanges a 114-character server key for a short-lived session token.</summary>
    public async Task<ServerSession> LoginWithServerKeyAsync(
        string serverKey,
        string deviceCode,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceCode);

        var body = new LoginRequest(serverKey, deviceCode);
        using HttpResponseMessage response = await SendSignedAsync(
            HttpMethod.Post,
            LoginPath,
            body,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        LoginResponse? payload = await ReadJsonAsync<LoginResponse>(response, cancellationToken)
            .ConfigureAwait(false);
        return payload is null
            ? throw new ServerRequestException(ProtocolErrorCode.Internal, "Login response was empty.")
            : new ServerSession(
                payload.Token,
                payload.ExpiresAtUtc,
                payload.ServerTimeUtc,
                payload.ServerVersion);
    }

    /// <summary>Creates a session toward <paramref name="hostDeviceCode"/> and returns a controller token.</summary>
    public async Task<SessionTicket> CreateSessionAsync(
        string hostDeviceCode,
        string permission = "view",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostDeviceCode);
        DeviceIdentityInfo identity = await _identity.GetOrCreateAsync(cancellationToken).ConfigureAwait(false);

        var body = new CreateSessionRequest(hostDeviceCode, permission, identity.DeviceCodeCompact);
        using HttpResponseMessage response = await SendSignedAsync(
            HttpMethod.Post,
            SessionsPath,
            body,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        CreateSessionResponse? payload = await ReadJsonAsync<CreateSessionResponse>(response, cancellationToken)
            .ConfigureAwait(false);
        return payload is null
            ? throw new ServerRequestException(ProtocolErrorCode.Internal, "Session response was empty.")
            : new SessionTicket(
                payload.SessionId,
                payload.State,
                payload.Token,
                payload.ExpiresAtUtc,
                payload.HostOnline,
                payload.ServerTimeUtc);
    }

    /// <summary>Reads session state using a controller or host session token.</summary>
    public async Task<RemoteSession> GetSessionAsync(
        string sessionId,
        string token,
        CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await SendBearerAsync(
            HttpMethod.Get,
            $"{SessionsPath}/{Uri.EscapeDataString(sessionId)}",
            token,
            body: null,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        return await ReadJsonAsync<RemoteSession>(response, cancellationToken).ConfigureAwait(false)
            ?? throw new ServerRequestException(ProtocolErrorCode.Internal, "Session response was empty.");
    }

    /// <summary>Approves or rejects a pending session as the host device.</summary>
    public async Task<SessionApproval> ApproveSessionAsync(
        string sessionId,
        bool approved,
        CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await SendSignedAsync(
            HttpMethod.Post,
            $"{SessionsPath}/{Uri.EscapeDataString(sessionId)}/approve",
            new ApproveSessionRequest(approved),
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        return await ReadJsonAsync<SessionApproval>(response, cancellationToken).ConfigureAwait(false)
            ?? throw new ServerRequestException(ProtocolErrorCode.Internal, "Approval response was empty.");
    }

    /// <summary>Publishes this side's connectivity candidates.</summary>
    public async Task AddCandidatesAsync(
        string sessionId,
        string token,
        IReadOnlyList<IceCandidate> candidates,
        CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await SendBearerAsync(
            HttpMethod.Post,
            $"{SessionsPath}/{Uri.EscapeDataString(sessionId)}/candidates",
            token,
            new { candidates },
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Fetches peer candidates and relay information.</summary>
    public async Task<SessionIceInfo> GetIceAsync(
        string sessionId,
        string token,
        CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await SendBearerAsync(
            HttpMethod.Get,
            $"{SessionsPath}/{Uri.EscapeDataString(sessionId)}/ice",
            token,
            body: null,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        return await ReadJsonAsync<SessionIceInfo>(response, cancellationToken).ConfigureAwait(false)
            ?? throw new ServerRequestException(ProtocolErrorCode.Internal, "ICE response was empty.");
    }

    /// <summary>Mints a short-lived relay token for this session.</summary>
    public async Task<RelayTokenInfo> GetRelayTokenAsync(
        string sessionId,
        string token,
        CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await SendBearerAsync(
            HttpMethod.Post,
            $"{RelayTokenPath}?sessionId={Uri.EscapeDataString(sessionId)}",
            token,
            body: null,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);

        return await ReadJsonAsync<RelayTokenInfo>(response, cancellationToken).ConfigureAwait(false)
            ?? throw new ServerRequestException(ProtocolErrorCode.Internal, "Relay token response was empty.");
    }

    /// <summary>Opens the authenticated <c>/data</c> E2EE transport for a session.</summary>
    public Task<Transport.WebSocketMessageTransport> ConnectDataAsync(
        string sessionId,
        string sessionToken,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionToken);

        Uri uri = BuildWebSocketUri("/data", $"access_token={Uri.EscapeDataString(sessionToken)}&sessionId={Uri.EscapeDataString(sessionId)}");
        return Transport.WebSocketMessageTransport.ConnectAsync(uri, "websocket/data", _trust, cancellationToken);
    }

    /// <summary>Opens the zero-knowledge relay transport with a short-lived relay token.</summary>
    public Task<Transport.WebSocketMessageTransport> ConnectRelayAsync(
        string relayToken,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(relayToken);

        Uri uri = BuildWebSocketUri("/relay", $"token={Uri.EscapeDataString(relayToken)}");
        return Transport.WebSocketMessageTransport.ConnectAsync(uri, "websocket/relay", _trust, cancellationToken);
    }

    /// <summary>Opens the signaling channel and completes the HELLO handshake.</summary>
    public async Task<SignalConnection> ConnectSignalAsync(
        ServerSession session,
        string role,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!session.IsValidAt(DateTimeOffset.UtcNow))
        {
            throw new ServerRequestException(ProtocolErrorCode.AuthFailed, "The server session has expired.");
        }

        DeviceIdentityInfo identity = await _identity.GetOrCreateAsync(cancellationToken).ConfigureAwait(false);
        var socket = new ClientWebSocket();
        if (_trust is not null)
        {
            socket.Options.RemoteCertificateValidationCallback = _trust.Validate;
        }

        socket.Options.SetRequestHeader("Authorization", "Bearer " + session.Token);

        Uri signalUri = BuildSignalUri();
        try
        {
            await socket.ConnectAsync(signalUri, cancellationToken).ConfigureAwait(false);
            var connection = new SignalConnection(socket, session.Token);
            try
            {
                await connection.HandshakeAsync(
                    identity.DeviceCodeCompact,
                    role,
                    identity.PublicKeyBase64,
                    cancellationToken).ConfigureAwait(false);
                return connection;
            }
            catch
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private static HttpClient CreateDefaultHttpClient(TlsTrustContext? trust)
    {
        if (trust is null)
        {
            return new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        }

        return new HttpClient(trust.CreateHandler(), disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
    }

    private Uri BuildSignalUri()
    {
        var builder = new UriBuilder(BaseAddress)
        {
            Scheme = BaseAddress.Scheme == Uri.UriSchemeHttps ? "wss" : "ws",
            Path = ProtocolConstants.SignalPath,
            Query = string.Empty,
        };
        return builder.Uri;
    }

    private Uri BuildWebSocketUri(string path, string query)
    {
        Uri baseAddress = _http.BaseAddress
            ?? throw new InvalidOperationException("The client has no base address.");

        var builder = new UriBuilder(baseAddress)
        {
            Scheme = baseAddress.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws",
            Path = path,
            Query = query,
        };

        return builder.Uri;
    }

    private async Task<HttpResponseMessage> SendBearerAsync(
        HttpMethod method,
        string path,
        string token,
        object? body,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            byte[] bodyBytes = JsonSerializer.SerializeToUtf8Bytes(body, ControlMessageCodec.Options);
            request.Content = new ByteArrayContent(bodyBytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        try
        {
            return await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            request.Dispose();
        }
    }

    private async Task<HttpResponseMessage> SendSignedAsync<T>(
        HttpMethod method,
        string path,
        T body,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        byte[] bodyBytes = JsonSerializer.SerializeToUtf8Bytes(body, ControlMessageCodec.Options);
        DeviceIdentityInfo identity = await _identity.GetOrCreateAsync(cancellationToken).ConfigureAwait(false);
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string canonical = DeviceRequestSignature.BuildCanonical(
            method.Method,
            path,
            timestamp,
            bodyBytes);
        byte[] signature = await _identity
            .SignAsync(Encoding.UTF8.GetBytes(canonical), cancellationToken)
            .ConfigureAwait(false);

        var request = new HttpRequestMessage(method, path)
        {
            Content = new ByteArrayContent(bodyBytes),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.TryAddWithoutValidation(
            DeviceRequestSignature.DeviceHeader,
            DeviceRequestSignature.EncodePublicKey(Convert.FromBase64String(identity.PublicKeyBase64)));
        request.Headers.TryAddWithoutValidation(
            DeviceRequestSignature.TimestampHeader,
            timestamp.ToString(CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation(
            DeviceRequestSignature.SignatureHeader,
            Convert.ToBase64String(signature));

        try
        {
            return await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            request.Dispose();
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        ProtocolErrorCode code = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => ProtocolErrorCode.AuthFailed,
            HttpStatusCode.TooManyRequests => ProtocolErrorCode.RateLimited,
            HttpStatusCode.Conflict => ProtocolErrorCode.InvalidCode,
            _ => ProtocolErrorCode.Internal,
        };
        string message = "The server rejected the request.";
        string? diagnosticId = null;

        try
        {
            ErrorEnvelope? envelope = await ReadJsonAsync<ErrorEnvelope>(response, cancellationToken)
                .ConfigureAwait(false);
            if (envelope?.Error is { } error)
            {
                code = Enum.IsDefined(typeof(ProtocolErrorCode), error.Code)
                    ? (ProtocolErrorCode)error.Code
                    : ProtocolErrorCode.Internal;
                message = error.Message;
                diagnosticId = error.DiagnosticId;
            }
        }
        catch (JsonException)
        {
            // Keep the status-derived code when the body is not our error envelope.
        }

        throw new ServerRequestException(code, message, (int)response.StatusCode, diagnosticId);
    }

    private static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonSerializer
            .DeserializeAsync<T>(stream, ControlMessageCodec.Options, cancellationToken)
            .ConfigureAwait(false);
    }

    private sealed record HealthResponse(
        string Product,
        string Version,
        string Protocol,
        DateTimeOffset ServerTimeUtc,
        DataPlaneHealth? DataPlane = null);

    private sealed record RegisterRequest(int CollisionCounter, string? DeviceName, string Platform);

    private sealed record RegisterResponse(
        string DeviceCode,
        string DeviceCodeDisplay,
        string Fingerprint,
        DateTimeOffset RegisteredAtUtc);

    private sealed record LoginRequest(string ServerKey, string DeviceCode);

    private sealed record LoginResponse(
        string Token,
        DateTimeOffset ExpiresAtUtc,
        DateTimeOffset ServerTimeUtc,
        string ServerVersion);

    private sealed record CreateSessionRequest(string HostDeviceCode, string Permission, string ControllerDeviceCode);

    private sealed record CreateSessionResponse(
        string SessionId,
        RemoteSessionState State,
        string Token,
        DateTimeOffset ExpiresAtUtc,
        bool HostOnline,
        DateTimeOffset ServerTimeUtc);

    private sealed record ApproveSessionRequest(bool Approved);

    private sealed record ErrorEnvelope(ErrorBody? Error);

    private sealed record ErrorBody(int Code, string Message, string? DiagnosticId);
}
