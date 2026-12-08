namespace NyanDesk.Ipc;

/// <summary>Shared constants for the NyanDesk local IPC channel.</summary>
public static class IpcConstants
{
    /// <summary>Production pipe name used by <c>NyanDesk.Service</c>.</summary>
    public const string ServicePipeName = "NyanDesk.Service.v1";

    /// <summary>Protocol magic: ASCII "ND".</summary>
    public const ushort Magic = 0x4E44;

    /// <summary>Current IPC frame version.</summary>
    public const byte Version = 1;

    /// <summary>Magic (2) + version (1) + type (1) + payload length (4).</summary>
    public const int HeaderSize = 8;

    /// <summary>HMAC-SHA256 tag length.</summary>
    public const int TagSize = 32;

    /// <summary>Nonce length used during the handshake.</summary>
    public const int NonceSize = 16;

    /// <summary>Session key length (HKDF-SHA256 output).</summary>
    public const int SessionKeySize = 32;

    /// <summary>Maximum payload accepted on the local channel (1 MiB).</summary>
    public const int MaxPayloadSize = 1024 * 1024;

    /// <summary>Handshake deadline.</summary>
    public static TimeSpan HandshakeTimeout => TimeSpan.FromSeconds(10);

    /// <summary>Idle read deadline after the handshake.</summary>
    public static TimeSpan IdleTimeout => TimeSpan.FromSeconds(30);

    /// <summary>Maximum simultaneous pipe instances.</summary>
    public const int MaxInstances = 4;
}
