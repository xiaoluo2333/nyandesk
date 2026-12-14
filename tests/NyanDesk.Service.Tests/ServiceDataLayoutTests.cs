namespace NyanDesk.Service.Tests;

public sealed class ServiceDataLayoutTests
{
    private const UnixFileMode OtherAccess =
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    [Fact]
    public void DefaultRoot_UsesPlatformDirectoryName()
    {
        string expected = OperatingSystem.IsWindows() ? "NyanDesk" : "nyandesk";
        Assert.EndsWith(expected, ServiceDataLayout.DefaultRoot, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GetIdentityFilePath_CombinesRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "nyandesk-service-tests");
        Assert.Equal(
            Path.Combine(root, ServiceDataLayout.IdentityFileName),
            ServiceDataLayout.GetIdentityFilePath(root));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void GetIdentityFilePath_RejectsBlankRoot(string root)
    {
        Assert.Throws<ArgumentException>(() => ServiceDataLayout.GetIdentityFilePath(root));
    }

    [Fact]
    public void GetMasterKeyFilePath_IsInsideSecretsDirectory()
    {
        string root = Path.Combine(Path.GetTempPath(), "nyandesk-service-tests");
        Assert.Equal(
            Path.Combine(root, "secrets", "master.key"),
            ServiceDataLayout.GetMasterKeyFilePath(root));
    }

    [Fact]
    public void EnsureDataDirectory_CreatesWritableDirectoryAndSecrets()
    {
        string root = NewTempRoot();
        try
        {
            ServiceDataLayout.EnsureDataDirectory(root);
            Assert.True(Directory.Exists(root));
            Assert.True(Directory.Exists(ServiceDataLayout.GetSecretsDirectory(root)));

            string probe = Path.Combine(root, "probe.txt");
            File.WriteAllText(probe, "ok");
            Assert.Equal("ok", File.ReadAllText(probe));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public void EnsureDataDirectory_RestrictsPermissionsOnUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = NewTempRoot();
        try
        {
            ServiceDataLayout.EnsureDataDirectory(root);
            UnixFileMode rootMode = File.GetUnixFileMode(root);
            Assert.Equal(UnixFileMode.None, rootMode & OtherAccess);
            Assert.NotEqual(UnixFileMode.None, rootMode & UnixFileMode.GroupRead);

            UnixFileMode secretsMode = File.GetUnixFileMode(ServiceDataLayout.GetSecretsDirectory(root));
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                secretsMode);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "nyandesk-service-tests", Guid.NewGuid().ToString("N"));

    private static void DeleteRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
