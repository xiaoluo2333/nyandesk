using System.Runtime.Versioning;
using System.Text;
using NyanDesk.Core.Servers;

namespace NyanDesk.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class DpapiServerLoginStateStoreTests
{
    private const string ValidKey = "0123456789abcdef0123456789ABCDEF";

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "nyandesk-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static ServerLoginRecord CreateRecord() =>
        new(
            new Uri("https://nyandesk.example.com/"),
            ValidKey,
            DateTimeOffset.UnixEpoch.AddHours(1),
            new string('a', 64));

    [Fact]
    public async Task LoadAsync_ReturnsNullWhenFileMissing()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = CreateTempDirectory();
        try
        {
            var store = new DpapiServerLoginStateStore(Path.Combine(directory, "server-login.bin"));
            Assert.Null(await store.LoadAsync());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAndLoad_RoundTripsRecord()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = CreateTempDirectory();
        try
        {
            string path = Path.Combine(directory, "nested", "server-login.bin");
            var store = new DpapiServerLoginStateStore(path);
            ServerLoginRecord record = CreateRecord();

            await store.SaveAsync(record);
            Assert.True(File.Exists(path));

            ServerLoginRecord? loaded = await store.LoadAsync();
            Assert.NotNull(loaded);
            Assert.Equal(record.ServerUrl, loaded.ServerUrl);
            Assert.Equal(record.ServerKey, loaded.ServerKey);
            Assert.Equal(record.DeviceFingerprintHex, loaded.DeviceFingerprintHex);
            Assert.Equal(record.LoggedInAtUtc, loaded.LoggedInAtUtc);
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAsync_DoesNotWriteKeyInPlaintext()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = CreateTempDirectory();
        try
        {
            string path = Path.Combine(directory, "server-login.bin");
            var store = new DpapiServerLoginStateStore(path);
            await store.SaveAsync(CreateRecord());

            byte[] blob = await File.ReadAllBytesAsync(path);
            Assert.True(blob.Length > 0);
            Assert.Equal(-1, ((ReadOnlySpan<byte>)blob).IndexOf(Encoding.UTF8.GetBytes(ValidKey)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ClearAsync_RemovesRecord()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = CreateTempDirectory();
        try
        {
            string path = Path.Combine(directory, "server-login.bin");
            var store = new DpapiServerLoginStateStore(path);
            await store.SaveAsync(CreateRecord());

            await store.ClearAsync();
            Assert.False(File.Exists(path));
            Assert.Null(await store.LoadAsync());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task LoadAsync_RejectsCorruptedBlob()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = CreateTempDirectory();
        try
        {
            string path = Path.Combine(directory, "server-login.bin");
            byte[] garbage = new byte[128];
            Random.Shared.NextBytes(garbage);
            await File.WriteAllBytesAsync(path, garbage);

            var store = new DpapiServerLoginStateStore(path);
            ServerLoginException ex = await Assert.ThrowsAsync<ServerLoginException>(() => store.LoadAsync());
            Assert.Equal(ServerLoginError.StoreFailure, ex.Error);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Constructor_RejectsBlankPath()
    {
        Assert.Throws<ArgumentException>(() => new DpapiServerLoginStateStore(""));
        Assert.Throws<ArgumentException>(() => new DpapiServerLoginStateStore("   "));
    }
}
