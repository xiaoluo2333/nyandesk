using System.Net.Quic;

namespace NyanDesk.Protocol.Transport;

/// <summary>
/// Runtime detection of the platform QUIC stack. MsQuic ships with Windows and
/// Android but is an optional native library on Linux, so every caller must probe
/// before offering QUIC and fall back to the WebSocket data plane when it is absent.
/// </summary>
public static class QuicSupport
{
    private const string MissingReason = "libmsquic 不可用";

    private static readonly Lazy<QuicSupportInfo> Cached = new(Probe, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Cached probe result for the current process.</summary>
    public static QuicSupportInfo Current => Cached.Value;

    private static QuicSupportInfo Probe()
    {
        try
        {
            return QuicListener.IsSupported
                ? new QuicSupportInfo(true, "msquic")
                : new QuicSupportInfo(false, MissingReason);
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or NotSupportedException or DllNotFoundException)
        {
            return new QuicSupportInfo(false, MissingReason + "（" + ex.GetType().Name + "）");
        }
    }
}

/// <summary>Outcome of a QUIC capability probe.</summary>
/// <param name="IsSupported">Whether the platform can open QUIC listeners and connections.</param>
/// <param name="Reason">Implementation label, or the reason QUIC is unavailable.</param>
public sealed record QuicSupportInfo(bool IsSupported, string Reason);
