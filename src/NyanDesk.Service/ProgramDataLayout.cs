using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace NyanDesk.Service;

/// <summary>Well-known filesystem layout for service-owned data.</summary>
[SupportedOSPlatform("windows")]
public static class ProgramDataLayout
{
    /// <summary>Directory name under <c>%ProgramData%</c>.</summary>
    public const string DirectoryName = "NyanDesk";

    /// <summary>File name of the DPAPI device identity blob.</summary>
    public const string IdentityFileName = "device-identity.bin";

    /// <summary>File name of the DPAPI server login blob.</summary>
    public const string ServerLoginFileName = "server-login.bin";

    /// <summary>Default data root: <c>%ProgramData%\NyanDesk</c>.</summary>
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), DirectoryName);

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

    /// <summary>
    /// Creates the data directory with a protected DACL: SYSTEM, Administrators and
    /// the current service account only. Inheritance is removed so unrelated users
    /// cannot read the DPAPI blob or add files.
    /// </summary>
    public static void EnsureIdentityDirectory(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Directory.CreateDirectory(root);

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
