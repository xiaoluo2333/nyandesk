namespace NyanDesk.Protocol;

/// <summary>Wire-level constants shared by client, service host and server (Spec §17.1).</summary>
public static class ProtocolConstants
{
    /// <summary>Protocol version string advertised to peers and servers.</summary>
    public const string VersionLabel = "nd/1";

    /// <summary>Numeric protocol version carried in every frame.</summary>
    public const byte Version = 1;

    /// <summary>Frame magic, ASCII "ND" (0x4E 0x44), big-endian on the wire.</summary>
    public const ushort Magic = 0x4E44;

    /// <summary>Fixed frame header size in bytes.</summary>
    public const int HeaderSize = 42;

    /// <summary>ALPN for client-to-host connections.</summary>
    public const string AlpnHost = "nyandesk/1";

    /// <summary>ALPN for relay connections.</summary>
    public const string AlpnRelay = "nyandesk-relay/1";

    /// <summary>Maximum control payload (1 MiB, Spec §17.1).</summary>
    public const int MaxControlPayload = 1024 * 1024;

    /// <summary>Maximum video frame payload (16 MiB, Spec §17.1).</summary>
    public const int MaxVideoPayload = 16 * 1024 * 1024;

    /// <summary>Largest payload representable by the 24-bit header field.</summary>
    public const int MaxEncodablePayload = 0xFF_FFFF;

    /// <summary>Heartbeat interval (Spec §17.1).</summary>
    public static TimeSpan HeartbeatInterval => TimeSpan.FromSeconds(5);

    /// <summary>Control channel idle timeout (Spec §17.1).</summary>
    public static TimeSpan ControlIdleTimeout => TimeSpan.FromSeconds(30);

    /// <summary>Signaling WebSocket endpoint path.</summary>
    public const string SignalPath = "/signal";

    /// <summary>Maximum accepted JSON control message size.</summary>
    public const int MaxJsonMessageBytes = 256 * 1024;
}
