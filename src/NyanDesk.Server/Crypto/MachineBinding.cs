using System.Security.Cryptography;
using System.Text;

namespace NyanDesk.Server.Crypto;

/// <summary>
/// Binds <c>.xlkey</c> to the machine that created it: the file key is derived
/// with this value as associated data, so copying the file to another host makes
/// decryption fail instead of silently exposing the server key.
/// </summary>
public static class MachineBinding
{
    /// <summary>Explicit identifier override, mainly for tests and containers.</summary>
    public const string EnvironmentVariable = "NYANDESK_MACHINE_ID";

    /// <summary>Size of the binding hash in bytes.</summary>
    public const int HashBytes = 32;

    private const string SystemMachineIdPath = "/etc/machine-id";

    /// <summary>Returns the SHA-256 of the machine identifier.</summary>
    public static byte[] CurrentHash()
    {
        string? identifier = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(identifier) && !OperatingSystem.IsWindows() &&
            File.Exists(SystemMachineIdPath))
        {
            try
            {
                identifier = File.ReadAllText(SystemMachineIdPath).Trim();
            }
            catch (IOException)
            {
                identifier = null;
            }
            catch (UnauthorizedAccessException)
            {
                identifier = null;
            }
        }

        if (string.IsNullOrWhiteSpace(identifier))
        {
            identifier = string.Concat(Environment.MachineName, "|", Environment.OSVersion.VersionString);
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(identifier.Trim()));
    }
}
