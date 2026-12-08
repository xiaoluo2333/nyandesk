using System.Runtime.Versioning;
using NyanDesk.Core.Devices;

namespace NyanDesk.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class DpapiDeviceIdentityStoreTests
{
    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "nyandesk-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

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
            var store = new DpapiDeviceIdentityStore(Path.Combine(directory, "device-identity.bin"));
            Assert.Null(await store.LoadAsync());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAndLoad_RoundTripsIdentity()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = CreateTempDirectory();
        try
        {
            string path = Path.Combine(directory, "nested", "device-identity.bin");
            var store = new DpapiDeviceIdentityStore(path);
            DeviceIdentity identity = DeviceIdentity.Create(collisionCounter: 5);

            await store.SaveAsync(identity);
            Assert.True(File.Exists(path));

            DeviceIdentity? loaded = await store.LoadAsync();
            Assert.NotNull(loaded);
            Assert.Equal(Convert.ToHexString(identity.Seed), Convert.ToHexString(loaded.Seed));
            Assert.Equal(Convert.ToHexString(identity.PublicKey), Convert.ToHexString(loaded.PublicKey));
            Assert.Equal(5u, loaded.CollisionCounter);
            Assert.Equal(identity.DeviceCode, loaded.DeviceCode);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAsync_DoesNotWriteSeedInPlaintext()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = CreateTempDirectory();
        try
        {
            string path = Path.Combine(directory, "device-identity.bin");
            var store = new DpapiDeviceIdentityStore(path);
            DeviceIdentity identity = DeviceIdentity.Create();
            await store.SaveAsync(identity);

            byte[] blob = await File.ReadAllBytesAsync(path);
            Assert.True(blob.Length > 0);
            Assert.Equal(-1, ((ReadOnlySpan<byte>)blob).IndexOf(identity.Seed));
            Assert.Equal(-1, ((ReadOnlySpan<byte>)blob).IndexOf(identity.PublicKey));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAsync_ReplacesExistingIdentity()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = CreateTempDirectory();
        try
        {
            string path = Path.Combine(directory, "device-identity.bin");
            var store = new DpapiDeviceIdentityStore(path);
            DeviceIdentity first = DeviceIdentity.Create();
            DeviceIdentity second = DeviceIdentity.Create(collisionCounter: 2);

            await store.SaveAsync(first);
            await store.SaveAsync(second);

            DeviceIdentity? loaded = await store.LoadAsync();
            Assert.NotNull(loaded);
            Assert.Equal(Convert.ToHexString(second.PublicKey), Convert.ToHexString(loaded.PublicKey));
            Assert.False(File.Exists(path + ".tmp"));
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
            string path = Path.Combine(directory, "device-identity.bin");
            byte[] garbage = new byte[128];
            Random.Shared.NextBytes(garbage);
            await File.WriteAllBytesAsync(path, garbage);

            var store = new DpapiDeviceIdentityStore(path);
            await Assert.ThrowsAsync<DeviceIdentityStoreException>(() => store.LoadAsync());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Constructor_RejectsBlankPath()
    {
        Assert.Throws<ArgumentException>(() => new DpapiDeviceIdentityStore(""));
        Assert.Throws<ArgumentException>(() => new DpapiDeviceIdentityStore("   "));
    }
}
