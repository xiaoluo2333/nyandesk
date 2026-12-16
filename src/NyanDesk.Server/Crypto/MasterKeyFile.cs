using System.Security.Cryptography;
using System.Text;

namespace NyanDesk.Server.Crypto;

/// <summary>
/// Resolves the 32-byte master material that seals <c>.xlkey</c>. The value comes
/// from <c>NYANDESK_MASTER_KEY</c> when set (deployments that inject a secret),
/// otherwise from a randomly generated <c>master.key</c> next to the data files.
/// </summary>
public static class MasterKeyFile
{
    /// <summary>Environment variable holding an operator-supplied master secret.</summary>
    public const string EnvironmentVariable = "NYANDESK_MASTER_KEY";

    /// <summary>File name of the generated master key.</summary>
    public const string FileName = "master.key";

    /// <summary>Master key length in bytes.</summary>
    public const int KeyBytes = 32;

    /// <summary>Full path of <c>master.key</c>.</summary>
    public static string GetPath(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        return Path.Combine(dataDirectory, FileName);
    }

    /// <summary>
    /// Returns the master material, creating <c>master.key</c> with mode 0600 on
    /// first use. An operator-supplied secret is hashed to 32 bytes so callers
    /// always receive fixed-length material.
    /// </summary>
    public static async Task<byte[]> GetOrCreateAsync(
        string dataDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);

        string? configured = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return SHA256.HashData(Encoding.UTF8.GetBytes(configured.Trim()));
        }

        string path = GetPath(dataDirectory);
        if (File.Exists(path))
        {
            string encoded = (await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)).Trim();
            byte[] decoded;
            try
            {
                decoded = Convert.FromBase64String(encoded);
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException("master.key is not valid base64.", ex);
            }

            if (decoded.Length != KeyBytes)
            {
                throw new InvalidDataException($"master.key must hold {KeyBytes} bytes.");
            }

            return decoded;
        }

        byte[] generated = RandomNumberGenerator.GetBytes(KeyBytes);
        await ServerDataLayout
            .WriteFileAtomicAsync(path, Encoding.ASCII.GetBytes(Convert.ToBase64String(generated)), cancellationToken)
            .ConfigureAwait(false);
        return generated;
    }

    /// <summary>Deletes <c>master.key</c> if present.</summary>
    public static void Delete(string dataDirectory)
    {
        string path = GetPath(dataDirectory);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
