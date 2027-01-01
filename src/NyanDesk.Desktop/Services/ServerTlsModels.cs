using System.Text.Json;

namespace NyanDesk.Desktop.Services;

/// <summary>Sanitized server certificate metadata returned by the server TLS endpoints.</summary>
public sealed record ServerTlsCertificateDto(
    string ServerSubject,
    string ServerIssuer,
    string ServerFingerprint,
    string SerialNumber,
    DateTimeOffset NotBeforeUtc,
    DateTimeOffset NotAfterUtc,
    IReadOnlyList<string> DnsNames,
    IReadOnlyList<string> IpAddresses,
    IReadOnlyList<string> ChainFingerprints,
    bool ChainComplete,
    bool RootTrustedByOs);

/// <summary>Sanitized server TLS settings and active certificate status.</summary>
public sealed record ServerTlsStatusDto(
    string Mode,
    string Port80Policy,
    bool TlsActive,
    string CurrentHost,
    ServerTlsCertificateDto? Certificate,
    bool SelfSignedAvailable,
    string? PrivateCaFingerprint,
    bool Port80Listening,
    DateTimeOffset? LastReloadAtUtc,
    string? LastError);

/// <summary>Result of a certificate mode or public certificate import operation.</summary>
public sealed record ServerTlsActionResultDto(
    ServerTlsStatusDto Status,
    string Message,
    string? PreviousFingerprint,
    bool Reloaded);

/// <summary>Parsing helpers for server TLS JSON responses.</summary>
public static class ServerTlsJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static ServerTlsStatusDto? ParseStatus(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<ServerTlsStatusDto>(body, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static ServerTlsActionResultDto? ParseActionResult(string body)
    {
        try
        {
            ServerTlsActionResultDto? result = JsonSerializer.Deserialize<ServerTlsActionResultDto>(body, Options);
            return result?.Status is null ? null : result;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
