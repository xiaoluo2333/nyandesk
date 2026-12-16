using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace NyanDesk.Service;

/// <summary>
/// Filesystem layout for service-owned data. Windows uses
/// <c>%ProgramData%\NyanDesk</c> with a restrictive DACL; Linux uses
/// <c>/var/lib/nyandesk</c> for the system service and an XDG data directory for
/// unprivileged development runs, with 0750 directories.
/// </summary>
public static class ServiceDataLayout
{
    /// <summary>Environment variable that overrides the data root on any platform.</summary>
    public const string DataRootEnvironmentVariable = "NYANDESK_DATA_DIR";

    /// <summary>Directory name under the platform data location.</summary>
    public const string DirectoryName = "NyanDesk";

    /// <summary>File name of the device identity blob.</summary>
    public const string IdentityFileName = "device-identity.bin";

    /// <summary>File name of the server login blob.</summary>
    public const string ServerLoginFileName = "server-login.bin";

    /// <summary>Subdirectory that holds locally generated keys.</summary>
    public const string SecretsDirectoryName = "secrets";

    /// <summary>File name of the AES master key used outside Windows.</summary>
    public const string MasterKeyFileName = "master.key";

    /// <summary>Default data root for the current platform and account.</summary>
    public static string DefaultRoot
    {
        get
        {
            string? configured = Environment.GetEnvironmentVariable(DataRootEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return Path.GetFullPath(configured);
            }

            if (OperatingSystem.IsWindows())
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    DirectoryName);
            }

            // The systemd unit runs as root and passes NYANDESK_DATA_DIR explicitly;
            // the fallback keeps `--console` usable without privileges.
            if (Environment.IsPrivilegedProcess)
            {
                return "/var/lib/nyandesk";
            }

            string? xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (!string.IsNullOrWhiteSpace(xdgData))
            {
                return Path.Combine(xdgData, "nyandesk");
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local",
                "share",
                "nyandesk");
        }
    }

    /// <summary>Full path of the device identity blob inside <paramref name="root"/>.</summary>
    public static string GetIdentityFilePath(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        return Path.Combine(root, IdentityFileName);
    }

    /// <summary>Full path of the server login blob inside <paramref name="root"/>.</summary>
    public static string GetServerLoginFilePath(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        return Path.Combine(root, ServerLoginFileName);
    }

    /// <summary>Full path of the directory that holds the master key.</summary>
    public static string GetSecretsDirectory(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        return Path.Combine(root, SecretsDirectoryName);
    }

    /// <summary>Full path of the AES master key file inside <paramref name="root"/>.</summary>
    public static string GetMasterKeyFilePath(string root)
    {
        return Path.Combine(GetSecretsDirectory(root), MasterKeyFileName);
    }

    /// <summary>
    /// Creates the data directory and restricts it to the service account.
    /// Windows applies a DACL (SYSTEM, Administrators, current account); Linux
    /// uses 0750 so a shared <c>nyandesk</c> group can reach the IPC socket.
    /// </summary>
    public static void EnsureDataDirectory(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Directory.CreateDirectory(root);

        if (OperatingSystem.IsWindows())
        {
            EnsureWindowsAcl(root);
        }
        else
        {
            File.SetUnixFileMode(
                root,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        }

        string secrets = GetSecretsDirectory(root);
        Directory.CreateDirectory(secrets);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                secrets,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void EnsureWindowsAcl(string root)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        AddFullControl(security, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));
        AddFullControl(security, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));

        using var currentIdentity = WindowsIdentity.GetCurrent();
        if (currentIdentity.User is not null)
        {
            AddFullControl(security, currentIdentity.User);
        }

        new DirectoryInfo(root).SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void AddFullControl(DirectorySecurity security, IdentityReference identity)
    {
        security.AddAccessRule(new FileSystemAccessRule(
            identity,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
    }
}
