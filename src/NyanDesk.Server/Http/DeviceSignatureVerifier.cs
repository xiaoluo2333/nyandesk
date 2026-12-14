using System.Globalization;
using NyanDesk.Protocol;

namespace NyanDesk.Server.Http;

/// <summary>Result of verifying the device signature of a control request.</summary>
/// <param name="IsValid">Whether the signature and timestamp were accepted.</param>
/// <param name="PublicKey">Ed25519 public key taken from the request headers.</param>
/// <param name="Body">Raw request body bytes the signature covers.</param>
/// <param name="FailureReason">Diagnostic hint for logs; never sent to the client.</param>
public sealed record DeviceRequestVerification(
    bool IsValid,
    byte[] PublicKey,
    byte[] Body,
    string? FailureReason);

/// <summary>
/// Verifies the <c>X-NyanDesk-*</c> signature headers against the raw request body.
/// The body is buffered once so the handler can reuse the exact signed bytes.
/// </summary>
public static class DeviceSignatureVerifier
{
    /// <summary>Largest accepted control request body.</summary>
    public const int MaxBodyBytes = 64 * 1024;

    /// <summary>Reads and verifies the signature of <paramref name="request"/>.</summary>
    public static async Task<DeviceRequestVerification> VerifyAsync(
        HttpRequest request,
        TimeSpan clockSkew,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        byte[] body = await ReadBodyAsync(request, cancellationToken).ConfigureAwait(false);
        if (body.Length > MaxBodyBytes)
        {
            return Failed(body, "body too large");
        }

        string device = request.Headers[DeviceRequestSignature.DeviceHeader].ToString();
        if (!DeviceRequestSignature.TryDecodePublicKey(device, out byte[] publicKey))
        {
            return Failed(body, "missing or invalid device key");
        }

        string timestampText = request.Headers[DeviceRequestSignature.TimestampHeader].ToString();
        if (!long.TryParse(timestampText, NumberStyles.None, CultureInfo.InvariantCulture, out long timestamp))
        {
            return Failed(body, "missing or invalid timestamp");
        }

        if (!DeviceRequestSignature.IsTimestampFresh(timestamp, DateTimeOffset.UtcNow, clockSkew))
        {
            return Failed(body, "stale timestamp");
        }

        string signatureText = request.Headers[DeviceRequestSignature.SignatureHeader].ToString();
        if (!DeviceRequestSignature.TryDecodeSignature(signatureText, out byte[] signature))
        {
            return Failed(body, "missing or invalid signature");
        }

        string method = request.Method;
        string path = request.Path.HasValue ? request.Path.Value! : "/";
        bool valid = DeviceRequestSignature.Verify(publicKey, method, path, timestamp, body, signature);
        return valid
            ? new DeviceRequestVerification(true, publicKey, body, null)
            : new DeviceRequestVerification(false, publicKey, body, "signature mismatch");
    }

    private static DeviceRequestVerification Failed(byte[] body, string reason) =>
        new(false, [], body, reason);

    private static async Task<byte[]> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        request.EnableBuffering();

        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);

        if (request.Body.CanSeek)
        {
            request.Body.Position = 0;
        }

        return buffer.ToArray();
    }
}
