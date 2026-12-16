using NyanDesk.Core.Devices;
using NyanDesk.Protocol;
using NyanDesk.Protocol.Transport;
using NyanDesk.Server.Auth;
using NyanDesk.Server.Crypto;
using NyanDesk.Server.Devices;
using NyanDesk.Server.Http;
using NyanDesk.Server.Storage;

namespace NyanDesk.Server.Endpoints;

/// <summary>Body of <c>POST /api/v1/devices/register</c>.</summary>
/// <param name="CollisionCounter">Collision counter the client used to derive its code.</param>
/// <param name="DeviceName">User-visible device name.</param>
/// <param name="Platform">Platform label.</param>
public sealed record DeviceRegistrationRequest(uint CollisionCounter, string? DeviceName, string? Platform);

/// <summary>Response of <c>POST /api/v1/devices/register</c>.</summary>
/// <param name="DeviceCode">Compact nine-digit device code.</param>
/// <param name="DeviceCodeDisplay">Three-three-three display form.</param>
/// <param name="Fingerprint">Lowercase hexadecimal SHA-256 fingerprint of the public key.</param>
/// <param name="RegisteredAtUtc">First registration time.</param>
public sealed record DeviceRegistrationResponse(
    string DeviceCode,
    string DeviceCodeDisplay,
    string Fingerprint,
    DateTime RegisteredAtUtc);

/// <summary>Body of <c>POST /api/v1/auth/server-key</c>.</summary>
/// <param name="ServerKey">114-character server key.</param>
/// <param name="DeviceCode">Device code the caller claims.</param>
public sealed record ServerKeyLoginRequest(string? ServerKey, string? DeviceCode);

/// <summary>Response of <c>POST /api/v1/auth/server-key</c>.</summary>
/// <param name="Token">Opaque signaling token.</param>
/// <param name="ExpiresAtUtc">Token expiry.</param>
/// <param name="ServerTimeUtc">Server clock at issue time.</param>
/// <param name="ServerVersion">Server version string.</param>
public sealed record ServerKeyLoginResponse(
    string Token,
    DateTime ExpiresAtUtc,
    DateTime ServerTimeUtc,
    string ServerVersion);

/// <summary>Response of <c>GET /api/v1/health</c>.</summary>
/// <param name="Product">Product name.</param>
/// <param name="Version">Server version string.</param>
/// <param name="Protocol">Protocol label, always <c>nd/1</c>.</param>
/// <param name="ServerTimeUtc">Server clock at request time.</param>
/// <param name="DataPlane">Advertised data-plane transport and QUIC probe result.</param>
public sealed record HealthResponse(
    string Product,
    string Version,
    string Protocol,
    DateTime ServerTimeUtc,
    DataPlaneHealth? DataPlane = null);

/// <summary>Data-plane capabilities advertised by the health endpoint.</summary>
/// <param name="Transport">Transport clients should use today.</param>
/// <param name="QuicSupported">Whether the platform QUIC stack is usable.</param>
/// <param name="QuicReason">MsQuic label, or why QUIC is unavailable.</param>
public sealed record DataPlaneHealth(string Transport, bool QuicSupported, string QuicReason);

/// <summary>Log category marker for the HTTP control API.</summary>
public sealed class ControlApiLog
{
    private ControlApiLog()
    {
    }
}

/// <summary>Handlers for the HTTP control API.</summary>
public static class DeviceEndpoints
{
    /// <summary>Path of the unauthenticated health probe.</summary>
    public const string HealthPath = "/api/v1/health";

    /// <summary>Path of device registration.</summary>
    public const string RegisterPath = "/api/v1/devices/register";

    /// <summary>Path of server key login.</summary>
    public const string ServerKeyPath = "/api/v1/auth/server-key";

    private const int MaxDeviceNameLength = 64;
    private const int MaxPlatformLength = 32;

    /// <summary>Returns product, version and protocol metadata.</summary>
    public static IResult Health(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        QuicSupportInfo quic = QuicSupport.Current;
        return Results.Json(
            new HealthResponse(
                "NyanDesk",
                options.Version,
                ProtocolConstants.VersionLabel,
                ServerTime.UtcNow.UtcDateTime,
                new DataPlaneHealth("websocket", quic.IsSupported, quic.Reason)),
            ApiJson.Options);
    }

    /// <summary>Registers a device public key; idempotent for the same key.</summary>
    public static async Task<IResult> RegisterAsync(
        HttpContext context,
        ServerOptions options,
        IDeviceStore devices,
        ILogger<ControlApiLog> logger,
        CancellationToken cancellationToken)
    {
        DeviceRequestVerification verification = await DeviceSignatureVerifier
            .VerifyAsync(context.Request, options.ClockSkew, cancellationToken)
            .ConfigureAwait(false);

        if (!verification.IsValid)
        {
            logger.LogInformation("Rejected device registration: {Reason}.", verification.FailureReason);
            return ApiErrors.AuthenticationFailed();
        }

        DeviceRegistrationRequest? request = ApiJson.TryDeserialize<DeviceRegistrationRequest>(verification.Body);
        if (request is null)
        {
            return ApiErrors.InvalidRequest("invalid request body");
        }

        string deviceName = request.DeviceName ?? string.Empty;
        string platform = request.Platform ?? string.Empty;
        if (deviceName.Length > MaxDeviceNameLength || platform.Length > MaxPlatformLength)
        {
            return ApiErrors.InvalidRequest("device name or platform is too long");
        }

        DeviceRegistrationResult result = await devices
            .RegisterAsync(verification.PublicKey, request.CollisionCounter, deviceName, platform, cancellationToken)
            .ConfigureAwait(false);

        if (result.Status == DeviceRegistrationStatus.Collision)
        {
            return ApiErrors.DeviceCodeCollision();
        }

        DeviceRecord record = result.Record!;
        DeviceCode code = DeviceCode.Parse(record.DeviceCode);
        logger.LogInformation("Device {DeviceCode} registration {Status}.", record.DeviceCode, result.Status);

        return Results.Json(
            new DeviceRegistrationResponse(
                record.DeviceCode,
                code.ToDisplayString(),
                record.Fingerprint,
                record.RegisteredAtUtc.UtcDateTime),
            ApiJson.Options);
    }

    /// <summary>Exchanges the server key for a signaling token.</summary>
    public static async Task<IResult> AuthenticateAsync(
        HttpContext context,
        ServerOptions options,
        AdminKeyStore adminKeys,
        IDeviceStore devices,
        TokenStore tokens,
        FailureRateLimiter limiter,
        ILogger<ControlApiLog> logger,
        CancellationToken cancellationToken)
    {
        DeviceRequestVerification verification = await DeviceSignatureVerifier
            .VerifyAsync(context.Request, options.ClockSkew, cancellationToken)
            .ConfigureAwait(false);

        if (!verification.IsValid)
        {
            logger.LogInformation("Rejected server key login: {Reason}.", verification.FailureReason);
            return ApiErrors.AuthenticationFailed();
        }

        ServerKeyLoginRequest? request = ApiJson.TryDeserialize<ServerKeyLoginRequest>(verification.Body);
        if (request is null || string.IsNullOrWhiteSpace(request.ServerKey) || string.IsNullOrWhiteSpace(request.DeviceCode))
        {
            return ApiErrors.InvalidRequest("invalid request body");
        }

        string limiterKey = CreateLimiterKey(context, request.DeviceCode);
        DateTimeOffset now = ServerTime.UtcNow;
        if (limiter.IsBlocked(limiterKey, now))
        {
            logger.LogWarning("Login rate limit hit for device {DeviceCode}.", request.DeviceCode);
            return ApiErrors.RateLimited();
        }

        string publicKey = Base64Url.Encode(verification.PublicKey);
        DeviceRecord? record = await devices.FindAsync(request.DeviceCode, cancellationToken).ConfigureAwait(false);
        bool deviceMatches = record is not null &&
            string.Equals(record.PublicKey, publicKey, StringComparison.Ordinal);

        // Always run the Argon2id comparison so a wrong device code costs the same
        // as a wrong key.
        bool keyMatches = await adminKeys.VerifyAsync(request.ServerKey, cancellationToken).ConfigureAwait(false);

        if (!deviceMatches || !keyMatches)
        {
            limiter.RecordFailure(limiterKey, now);
            logger.LogInformation("Server key login rejected for device {DeviceCode}.", request.DeviceCode);
            return ApiErrors.AuthenticationFailed();
        }

        limiter.Reset(limiterKey);
        ServerToken token = tokens.Issue(record!.DeviceCode, publicKey, now);

        return Results.Json(
            new ServerKeyLoginResponse(
                token.Value,
                token.ExpiresAtUtc.UtcDateTime,
                now.UtcDateTime,
                options.Version),
            ApiJson.Options);
    }

    private static string CreateLimiterKey(HttpContext context, string deviceCode)
    {
        string normalized = DeviceCode.TryParse(deviceCode, out DeviceCode code)
            ? code.ToCompactString()
            : deviceCode;

        if (normalized.Length > 32)
        {
            normalized = normalized[..32];
        }

        string address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return string.Concat(address, "|", normalized);
    }
}
