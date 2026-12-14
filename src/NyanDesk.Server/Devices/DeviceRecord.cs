namespace NyanDesk.Server.Devices;

/// <summary>Persisted registration of a device public key.</summary>
public sealed record DeviceRecord
{
    /// <summary>Nine-digit compact device code derived from the public key.</summary>
    public string DeviceCode { get; init; } = string.Empty;

    /// <summary>Unpadded base64url Ed25519 public key.</summary>
    public string PublicKey { get; init; } = string.Empty;

    /// <summary>Lowercase hexadecimal SHA-256 fingerprint of the public key.</summary>
    public string Fingerprint { get; init; } = string.Empty;

    /// <summary>Collision counter that produced <see cref="DeviceCode"/>.</summary>
    public uint CollisionCounter { get; init; }

    /// <summary>User-visible device name supplied at registration.</summary>
    public string DeviceName { get; init; } = string.Empty;

    /// <summary>Platform label supplied at registration.</summary>
    public string Platform { get; init; } = string.Empty;

    /// <summary>First successful registration time.</summary>
    public DateTimeOffset RegisteredAtUtc { get; init; }
}

/// <summary>Root document of <c>devices.json</c>.</summary>
public sealed record DeviceRegistryDocument
{
    /// <summary>Document schema version.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>Registered devices.</summary>
    public IReadOnlyList<DeviceRecord> Devices { get; init; } = [];
}

/// <summary>Result classification of a registration attempt.</summary>
public enum DeviceRegistrationStatus
{
    /// <summary>The device was added.</summary>
    Created,

    /// <summary>The same public key was already registered for this code.</summary>
    Existing,

    /// <summary>The code belongs to a different public key.</summary>
    Collision,
}

/// <summary>Outcome of <see cref="DeviceRegistry.RegisterAsync"/>.</summary>
/// <param name="Status">Classification of the attempt.</param>
/// <param name="Record">Stored record, or <c>null</c> for a collision.</param>
public sealed record DeviceRegistrationResult(DeviceRegistrationStatus Status, DeviceRecord? Record);
