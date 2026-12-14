using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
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

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;
    private readonly DeviceIdentityService _identity;
    private bool _disposed;

    /// <summary>Creates a client for <paramref name="baseAddress"/>.</summary>
    /// <param name="baseAddress">Server base address, e.g. <c>https://desk.example.com</c>.</param>
    /// <param name="identity">Device identity used to sign requests.</param>
    /// <param name="httpClient">Optional client; when omitted the instance owns it.</param>
    public NyanDeskServerClient(Uri baseAddress, DeviceIdentityService identity, HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentNullException.ThrowIfNull(identity);
        BaseAddress = baseAddress;
        _identity = identity;
        _ownsHttpClient = httpClient is null;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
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
            : new ServerHealth(payload.Product, payload.Version, payload.Protocol, payload.ServerTimeUtc);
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

    private sealed record HealthResponse(string Product, string Version, string Protocol, DateTimeOffset ServerTimeUtc);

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

    private sealed record ErrorEnvelope(ErrorBody? Error);

    private sealed record ErrorBody(int Code, string Message, string? DiagnosticId);
}
