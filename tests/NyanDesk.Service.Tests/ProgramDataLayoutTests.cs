using System.Runtime.Versioning;

namespace NyanDesk.Service.Tests;

[SupportedOSPlatform("windows")]
public sealed class ProgramDataLayoutTests
{
    [Fact]
    public void DefaultRoot_EndsWithDirectoryName()
    {
        Assert.EndsWith(ProgramDataLayout.DirectoryName, ProgramDataLayout.DefaultRoot, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GetIdentityFilePath_CombinesRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "nyandesk-service-tests");
        Assert.Equal(
            Path.Combine(root, ProgramDataLayout.IdentityFileName),
            ProgramDataLayout.GetIdentityFilePath(root));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void GetIdentityFilePath_RejectsBlankRoot(string root)
    {
        Assert.Throws<ArgumentException>(() => ProgramDataLayout.GetIdentityFilePath(root));
    }

    [Fact]
    public void EnsureIdentityDirectory_CreatesWritableDirectory()
    {
        string root = Path.Combine(Path.GetTempPath(), "nyandesk-service-tests", Guid.NewGuid().ToString("N"));
        try
        {
            ProgramDataLayout.EnsureIdentityDirectory(root);
            Assert.True(Directory.Exists(root));

            string probe = Path.Combine(root, "probe.txt");
            File.WriteAllText(probe, "ok");
            Assert.Equal("ok", File.ReadAllText(probe));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
