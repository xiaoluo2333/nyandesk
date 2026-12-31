using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace NyanDesk.Core.Certificates;

/// <summary>
/// Atomic file writes with restrictive permissions for certificate and key files.
/// Unix uses 0600 for secrets and 0700 for private directories; Windows applies a
/// protected DACL limited to the current account, SYSTEM and Administrators.
/// </summary>
public static class CertificateFile
{
    private const UnixFileMode PrivateDirectoryMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode SecretFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private const UnixFileMode PublicFileMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    /// <summary>Creates a private directory (0700 / restricted DACL).</summary>
    public static void EnsurePrivateDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory.CreateDirectory(directory);

        if (OperatingSystem.IsWindows())
        {
            ProtectDirectoryWindows(directory);
            return;
        }

        File.SetUnixFileMode(directory, PrivateDirectoryMode);
    }

    /// <summary>Creates a directory without restricting the mode on Unix.</summary>
    public static void EnsureDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory.CreateDirectory(directory);
    }

    /// <summary>Writes bytes atomically and restricts the file to the current account.</summary>
    public static Task WriteSecretAsync(
        string path,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken = default) =>
        WriteAtomicAsync(path, content, secret: true, cancellationToken);

    /// <summary>Writes bytes atomically with public-read permissions.</summary>
    public static Task WritePublicAsync(
        string path,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken = default) =>
        WriteAtomicAsync(path, content, secret: false, cancellationToken);

    private static async Task WriteAtomicAsync(
        string path,
        ReadOnlyMemory<byte> content,
        bool secret,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(fullPath)
            ?? throw new CertificateException(CertificateError.StoreFailure, "证书路径缺少目录。");

        if (secret)
        {
            EnsurePrivateDirectory(directory);
        }
        else
        {
            EnsureDirectory(directory);
        }

        string temporaryPath = Path.Combine(
            directory,
            Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");

        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous,
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = secret ? SecretFileMode : PublicFileMode;
            }

            await using (var stream = new FileStream(temporaryPath, options))
            {
                await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (OperatingSystem.IsWindows())
            {
                ProtectFileWindows(temporaryPath);
            }
            else
            {
                File.SetUnixFileMode(temporaryPath, secret ? SecretFileMode : PublicFileMode);
            }

            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static void ProtectDirectoryWindows(string directory)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        AddDirectoryFullControl(security, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));
        AddDirectoryFullControl(security, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));

        using var current = WindowsIdentity.GetCurrent();
        if (current.User is not null)
        {
            AddDirectoryFullControl(security, current.User);
        }

        new DirectoryInfo(directory).SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void ProtectFileWindows(string path)
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        AddFileFullControl(security, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));
        AddFileFullControl(security, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));

        using var current = WindowsIdentity.GetCurrent();
        if (current.User is not null)
        {
            AddFileFullControl(security, current.User);
        }

        new FileInfo(path).SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void AddDirectoryFullControl(DirectorySecurity security, IdentityReference identity)
    {
        security.AddAccessRule(new FileSystemAccessRule(
            identity,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
    }

    [SupportedOSPlatform("windows")]
    private static void AddFileFullControl(FileSecurity security, IdentityReference identity)
    {
        security.AddAccessRule(new FileSystemAccessRule(
            identity,
            FileSystemRights.FullControl,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Allow));
    }
}
