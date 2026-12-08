namespace NyanDesk.Core.Devices;

/// <summary>Public, non-secret view of the device identity used by UI and IPC.</summary>
public sealed record DeviceIdentityInfo(
    uint DeviceCodeValue,
    string DeviceCodeDisplay,
    string DeviceCodeCompact,
    string PublicKeyBase64,
    string FingerprintHex,
    uint CollisionCounter)
{
    /// <summary>Projects an identity into its public representation.</summary>
    public static DeviceIdentityInfo From(DeviceIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        DeviceCode code = identity.DeviceCode;
        return new DeviceIdentityInfo(
            code.Value,
            code.ToDisplayString(),
            code.ToCompactString(),
            Convert.ToBase64String(identity.PublicKey),
            identity.FingerprintHex,
            identity.CollisionCounter);
    }
}
