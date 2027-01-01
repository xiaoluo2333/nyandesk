using NyanDesk.Core.Devices;
using NyanDesk.Core.Servers;
using NyanDesk.Ipc;

namespace NyanDesk.Service.Tests;

public sealed class ServiceIpcHandlerTests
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
        private ServerLoginRecord? _record;

        public Task<ServerLoginRecord?> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_record);

        public Task SaveAsync(ServerLoginRecord record, CancellationToken cancellationToken = default)
        {
            _record = record;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            _record = null;
            return Task.CompletedTask;
        }
    }

    private static (ServiceIpcHandler Handler, DeviceIdentityService IdentityService) CreateHandler()
    {
        var identityService = new DeviceIdentityService(new InMemoryIdentityStore());
        var loginService = new ServerLoginService(identityService, new InMemoryLoginStore());
        string dataRoot = Path.Combine(Path.GetTempPath(), "nyandesk-service-tests-" + Guid.NewGuid().ToString("N"));
        var tlsClient = new ServiceServerTlsClient(dataRoot, loginService);
        return (new ServiceIpcHandler(identityService, loginService, tlsClient), identityService);
    }

    [Fact]
    public async Task GetIdentityAsync_MapsPublicFields()
    {
        (ServiceIpcHandler handler, DeviceIdentityService identityService) = CreateHandler();

        IdentityResultPayload payload = await handler.GetIdentityAsync(CancellationToken.None);
        DeviceIdentityInfo expected = await identityService.GetOrCreateAsync();

        Assert.Equal(expected.DeviceCodeCompact, payload.DeviceCode);
        Assert.Equal(expected.PublicKeyBase64, payload.PublicKey);
        Assert.Equal(expected.FingerprintHex, payload.Fingerprint);
        Assert.Equal(expected.CollisionCounter, payload.CollisionCounter);
        Assert.Equal(9, payload.DeviceCode.Length);

        identityService.Dispose();
    }

    [Fact]
    public async Task GetIdentityAsync_IsStableAcrossCalls()
    {
        (ServiceIpcHandler handler, DeviceIdentityService identityService) = CreateHandler();

        IdentityResultPayload first = await handler.GetIdentityAsync(CancellationToken.None);
        IdentityResultPayload second = await handler.GetIdentityAsync(CancellationToken.None);

        Assert.Equal(first, second);
        identityService.Dispose();
    }

    [Fact]
    public async Task ServerKeyLoginAsync_MapsSanitizedState()
    {
        (ServiceIpcHandler handler, DeviceIdentityService identityService) = CreateHandler();

        ServerLoginStatePayload state = await handler.ServerKeyLoginAsync(
            new ServerLoginRequestPayload("https://nyandesk.example.com", ValidKey),
            CancellationToken.None);

        Assert.True(state.IsLoggedIn);
        Assert.Equal("https://nyandesk.example.com/", state.ServerUrl);
        Assert.Equal("nyandesk.example.com", state.ServerHost);
        Assert.Equal("0123****CDEF", state.KeyMasked);
        Assert.Equal(ServerKeyPolicy.ComputeFingerprint(ValidKey), state.KeyFingerprint);
        Assert.NotNull(state.LoggedInAtUtc);
        Assert.Equal(64, state.DeviceFingerprint.Length);

        identityService.Dispose();
    }

    [Fact]
    public async Task ServerKeyLoginAsync_RejectsInvalidKey()
    {
        (ServiceIpcHandler handler, DeviceIdentityService identityService) = CreateHandler();

        IpcRemoteException ex = await Assert.ThrowsAsync<IpcRemoteException>(async () =>
            await handler.ServerKeyLoginAsync(
                new ServerLoginRequestPayload("https://example.com", "short"),
                CancellationToken.None));

        Assert.Equal(IpcErrorCodes.ServerKeyInvalid, ex.Code);
        identityService.Dispose();
    }

    [Fact]
    public async Task ServerKeyLoginAsync_RejectsInvalidUrl()
    {
        (ServiceIpcHandler handler, DeviceIdentityService identityService) = CreateHandler();

        IpcRemoteException ex = await Assert.ThrowsAsync<IpcRemoteException>(async () =>
            await handler.ServerKeyLoginAsync(
                new ServerLoginRequestPayload("http://example.com", ValidKey),
                CancellationToken.None));

        Assert.Equal(IpcErrorCodes.ServerUrlInvalid, ex.Code);
        identityService.Dispose();
    }

    [Fact]
    public async Task LogoutAsync_ClearsState()
    {
        (ServiceIpcHandler handler, DeviceIdentityService identityService) = CreateHandler();

        await handler.ServerKeyLoginAsync(
            new ServerLoginRequestPayload("https://example.com", ValidKey),
            CancellationToken.None);
        ServerLoginStatePayload state = await handler.ServerLogoutAsync(CancellationToken.None);

        Assert.False(state.IsLoggedIn);
        Assert.Null(state.ServerUrl);
        Assert.Null(state.KeyMasked);
        identityService.Dispose();
    }

    [Fact]
    public async Task ServerTlsAsync_WithoutLoginReturnsStructuredError()
    {
        (ServiceIpcHandler handler, DeviceIdentityService identityService) = CreateHandler();

        ServerTlsResultPayload result = await handler.ServerTlsAsync(
            new ServerTlsRequestPayload("status"),
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("not_logged_in", result.ErrorCode);
        Assert.NotEmpty(result.ErrorMessage ?? string.Empty);
        identityService.Dispose();
    }

    [Fact]
    public void Constructor_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new ServiceIpcHandler(null!, null!, null!));
    }
}
