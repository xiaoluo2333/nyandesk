using System.Security.Cryptography;
using NyanDesk.Core.Devices;
using NyanDesk.Core.Servers;
using NyanDesk.Core.Storage;

namespace NyanDesk.Core.Tests;

/// <summary>
/// Cross-platform secret storage: the encrypted-file path used on Linux must
/// round-trip the same payloads as DPAPI and detect tampering.
/// </summary>
public sealed class EncryptedStoreTests
{
    [Fact]
    public async Task DeviceIdentity_RoundTripsThroughEncryptedStore()
    {
        using var fixture = new StoreFixture();
        using var keyProvider = new FileMasterKeyProvider(fixture.KeyPath);
        IDeviceIdentityStore store = SecretStoreFactory.CreateDeviceIdentityStore(
            fixture.Directory,
            keyProvider);

        var service = new DeviceIdentityService(store);
        DeviceIdentityInfo first = await service.GetOrCreateAsync();

        using var keyProvider2 = new FileMasterKeyProvider(fixture.KeyPath);
        var reloadedService = new DeviceIdentityService(
            SecretStoreFactory.CreateDeviceIdentityStore(fixture.Directory, keyProvider2));
        DeviceIdentityInfo second = await reloadedService.GetOrCreateAsync();

        Assert.Equal(first.DeviceCodeCompact, second.DeviceCodeCompact);
        Assert.Equal(first.PublicKeyBase64, second.PublicKeyBase64);
        Assert.Equal(first.FingerprintHex, second.FingerprintHex);
    }

    [Fact]
    public async Task ServerLogin_RoundTripsThroughEncryptedStore()
    {
        using var fixture = new StoreFixture();
        using var keyProvider = new FileMasterKeyProvider(fixture.KeyPath);
        var identityService = new DeviceIdentityService(
            SecretStoreFactory.CreateDeviceIdentityStore(fixture.Directory, keyProvider));
        var loginService = new ServerLoginService(
            identityService,
            SecretStoreFactory.CreateServerLoginStateStore(fixture.Directory, keyProvider));

        const string key = "0123456789abcdef0123456789ABCDEF";
        await loginService.LoginAsync(new ServerLoginRequest("https://example.com", key));

        using var keyProvider2 = new FileMasterKeyProvider(fixture.KeyPath);
        var reloadedIdentity = new DeviceIdentityService(
            SecretStoreFactory.CreateDeviceIdentityStore(fixture.Directory, keyProvider2));
        var reloadedLogin = new ServerLoginService(
            reloadedIdentity,
            SecretStoreFactory.CreateServerLoginStateStore(fixture.Directory, keyProvider2));
        ServerLoginState state = await reloadedLogin.GetStateAsync();

        Assert.True(state.IsLoggedIn);
        Assert.Equal("https://example.com/", state.ServerUrl);
        Assert.Equal("0123****CDEF", state.KeyMasked);
        Assert.DoesNotContain(key, state.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TamperedBlob_IsRejected()
    {
        using var fixture = new StoreFixture();
        using var keyProvider = new FileMasterKeyProvider(fixture.KeyPath);
        IDeviceIdentityStore store = SecretStoreFactory.CreateDeviceIdentityStore(
            fixture.Directory,
            keyProvider);
        await new DeviceIdentityService(store).GetOrCreateAsync();

        string path = Path.Combine(fixture.Directory, SecretStoreFactory.DeviceIdentityFileName);
        byte[] blob = await File.ReadAllBytesAsync(path);
        blob[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(path, blob);

        await Assert.ThrowsAsync<DeviceIdentityStoreException>(() => store.LoadAsync());
    }

    [Fact]
    public async Task BlobFromDifferentPurpose_IsRejected()
    {
        using var fixture = new StoreFixture();
        using var keyProvider = new FileMasterKeyProvider(fixture.KeyPath);
        IDeviceIdentityStore identityStore = SecretStoreFactory.CreateDeviceIdentityStore(
            fixture.Directory,
            keyProvider);
        await new DeviceIdentityService(identityStore).GetOrCreateAsync();

        string identityPath = Path.Combine(fixture.Directory, SecretStoreFactory.DeviceIdentityFileName);
        string loginPath = Path.Combine(fixture.Directory, SecretStoreFactory.ServerLoginFileName);
        File.Copy(identityPath, loginPath);

        IServerLoginStateStore loginStore = SecretStoreFactory.CreateServerLoginStateStore(
            fixture.Directory,
            keyProvider);
        await Assert.ThrowsAsync<ServerLoginException>(() => loginStore.LoadAsync());
    }

    [Fact]
    public async Task MasterKeyFile_IsOwnerOnlyOnUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new StoreFixture();
        using var keyProvider = new FileMasterKeyProvider(fixture.KeyPath);
        byte[] key = await keyProvider.GetKeyAsync();

        Assert.Equal(FileMasterKeyProvider.KeySize, key.Length);
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(fixture.KeyPath));
        CryptographicOperations.ZeroMemory(key);
    }

    private sealed class StoreFixture : IDisposable
    {
        public StoreFixture()
        {
            Directory = Path.Combine(Path.GetTempPath(), "nyandesk-store-tests", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(Directory);
            KeyPath = Path.Combine(Directory, "master.key");
        }

        public string Directory { get; }

        public string KeyPath { get; }

        public void Dispose()
        {
            if (System.IO.Directory.Exists(Directory))
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
        }
    }
}
