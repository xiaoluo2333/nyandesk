namespace NyanDesk.Core.Servers;

/// <summary>Credential submitted by the desktop to log in to a self-hosted server.</summary>
public sealed record ServerLoginRequest(string ServerUrl, string ServerKey);

/// <summary>
/// Public state returned to the UI. The server key itself is never included;
/// only a masked hint and a SHA-256 fingerprint leave the service.
/// </summary>
public sealed record ServerLoginState(
    bool IsLoggedIn,
    string? ServerUrl,
    string? ServerHost,
    string? KeyMasked,
    string? KeyFingerprintHex,
    DateTimeOffset? LoggedInAtUtc,
    string DeviceFingerprintHex);

/// <summary>Persisted server login record. Contains the server key and stays DPAPI-protected.</summary>
public sealed record ServerLoginRecord(
    Uri ServerUrl,
    string ServerKey,
    DateTimeOffset LoggedInAtUtc,
    string DeviceFingerprintHex);
