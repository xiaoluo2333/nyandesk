namespace NyanDesk.Core.Storage;

/// <summary>
/// Supplies the long-term key used to protect local secrets on platforms without
/// DPAPI. Implementations must keep the key out of logs and return a fresh copy
/// that the caller can zero after use.
/// </summary>
public interface IEncryptionKeyProvider
{
    /// <summary>Returns the 32-byte master key, creating it on first use if needed.</summary>
    ValueTask<byte[]> GetKeyAsync(CancellationToken cancellationToken = default);
}
