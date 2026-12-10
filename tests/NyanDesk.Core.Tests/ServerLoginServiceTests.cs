using NyanDesk.Core.Devices;
using NyanDesk.Core.Servers;

namespace NyanDesk.Core.Tests;

public sealed class ServerLoginServiceTests
{
    private const string ValidKey = "0123456789abcdef0123456789ABCDEF";

    private sealed class InMemoryIdentityStore : IDeviceIdentityStore
    {
        private DeviceIdentity? _identity;

        public Task<DeviceIdentity?> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_identity);

        public Task SaveAsync(DeviceIdentity identity, CancellationToken cancellationToken = default)
        {
            _identity = identity;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryLoginStore : IServerLoginStateStore
    {
        public ServerLoginRecord? Record { get; set; }

        public bool FailLoad { get; set; }

        public bool FailSave { get; set; }

        public Task<ServerLoginRecord?> LoadAsync(CancellationToken cancellationToken = default) =>
            FailLoad
                ? throw new ServerLoginException(ServerLoginError.StoreFailure, "load failed")
                : Task.FromResult(Record);

        public Task SaveAsync(ServerLoginRecord record, CancellationToken cancellationToken = default)
        {
            if (FailSave)
            {
                throw new IOException("save failed");
            }

            Record = record;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            Record = null;
            return Task.CompletedTask;
        }
    }

    private static (ServerLoginService Service, DeviceIdentityService IdentityService, InMemoryLoginStore Store)
        CreateService()
    {
        var identityService = new DeviceIdentityService(new InMemoryIdentityStore());
        var store = new InMemoryLoginStore();
        return (new ServerLoginService(identityService, store), identityService, store);
    }

    [Fact]
    public async Task GetStateAsync_WithoutLogin_IsLoggedOut()
    {
        (ServerLoginService service, DeviceIdentityService identityService, _) = CreateService();

        ServerLoginState state = await service.GetStateAsync();

        Assert.False(state.IsLoggedIn);
        Assert.Null(state.ServerUrl);
        Assert.Null(state.KeyMasked);
        Assert.Equal(64, state.DeviceFingerprintHex.Length);

        service.Dispose();
        identityService.Dispose();
    }

    [Fact]
    public async Task LoginAsync_PersistsAndReturnsSanitizedState()
    {
        (ServerLoginService service, DeviceIdentityService identityService, InMemoryLoginStore store) =
            CreateService();

        ServerLoginState state = await service.LoginAsync(
            new ServerLoginRequest("https://nyandesk.example.com", ValidKey));

        Assert.True(state.IsLoggedIn);
        Assert.Equal("nyandesk.example.com", state.ServerHost);
        Assert.Equal("0123****CDEF", state.KeyMasked);
        Assert.Equal(ServerKeyPolicy.ComputeFingerprint(ValidKey), state.KeyFingerprintHex);
        Assert.NotNull(store.Record);
        Assert.Equal(ValidKey, store.Record!.ServerKey);

        ServerLoginState reloaded = await service.GetStateAsync();
        Assert.Equal(state, reloaded);

        service.Dispose();
        identityService.Dispose();
    }

    [Fact]
    public async Task LoginAsync_ReplacesExistingLogin()
    {
        (ServerLoginService service, DeviceIdentityService identityService, _) = CreateService();

        await service.LoginAsync(new ServerLoginRequest("https://first.example.com", ValidKey));
        ServerLoginState second = await service.LoginAsync(
            new ServerLoginRequest("https://second.example.com", ValidKey));

        Assert.Equal("second.example.com", second.ServerHost);

        service.Dispose();
        identityService.Dispose();
    }

    [Fact]
    public async Task LogoutAsync_ClearsStoredRecord()
    {
        (ServerLoginService service, DeviceIdentityService identityService, InMemoryLoginStore store) =
            CreateService();
        await service.LoginAsync(new ServerLoginRequest("https://example.com", ValidKey));

        ServerLoginState state = await service.LogoutAsync();

        Assert.False(state.IsLoggedIn);
        Assert.Null(store.Record);

        service.Dispose();
        identityService.Dispose();
    }

    [Theory]
    [InlineData("http://example.com", ValidKey, ServerLoginError.InvalidServerUrl)]
    [InlineData("not a url", ValidKey, ServerLoginError.InvalidServerUrl)]
    [InlineData("https://example.com", "short", ServerLoginError.InvalidServerKey)]
    public async Task LoginAsync_RejectsInvalidInput(
        string url,
        string key,
        ServerLoginError expected)
    {
        (ServerLoginService service, DeviceIdentityService identityService, _) = CreateService();

        ServerLoginException ex = await Assert.ThrowsAsync<ServerLoginException>(() =>
            service.LoginAsync(new ServerLoginRequest(url, key)));

        Assert.Equal(expected, ex.Error);

        service.Dispose();
        identityService.Dispose();
    }

    [Fact]
    public async Task LoginAsync_MapsStoreFailure()
    {
        (ServerLoginService service, DeviceIdentityService identityService, InMemoryLoginStore store) =
            CreateService();
        store.FailSave = true;

        ServerLoginException ex = await Assert.ThrowsAsync<ServerLoginException>(() =>
            service.LoginAsync(new ServerLoginRequest("https://example.com", ValidKey)));

        Assert.Equal(ServerLoginError.StoreFailure, ex.Error);

        service.Dispose();
        identityService.Dispose();
    }

    [Fact]
    public async Task Constructor_RejectsNull()
    {
        using var identityService = new DeviceIdentityService(new InMemoryIdentityStore());
        Assert.Throws<ArgumentNullException>(() => new ServerLoginService(null!, new InMemoryLoginStore()));
        Assert.Throws<ArgumentNullException>(() => new ServerLoginService(identityService, null!));
    }
}
