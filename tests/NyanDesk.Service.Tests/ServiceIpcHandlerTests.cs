using NyanDesk.Core.Devices;
using NyanDesk.Ipc;

namespace NyanDesk.Service.Tests;

public sealed class ServiceIpcHandlerTests
{
    private sealed class InMemoryStore : IDeviceIdentityStore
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

    [Fact]
    public async Task GetIdentityAsync_MapsPublicFields()
    {
        var store = new InMemoryStore();
        using var identityService = new DeviceIdentityService(store);
        var handler = new ServiceIpcHandler(identityService);

        IdentityResultPayload payload = await handler.GetIdentityAsync(CancellationToken.None);
        DeviceIdentityInfo expected = await identityService.GetOrCreateAsync();

        Assert.Equal(expected.DeviceCodeCompact, payload.DeviceCode);
        Assert.Equal(expected.PublicKeyBase64, payload.PublicKey);
        Assert.Equal(expected.FingerprintHex, payload.Fingerprint);
        Assert.Equal(expected.CollisionCounter, payload.CollisionCounter);
        Assert.Equal(9, payload.DeviceCode.Length);
    }

    [Fact]
    public async Task GetIdentityAsync_IsStableAcrossCalls()
    {
        using var identityService = new DeviceIdentityService(new InMemoryStore());
        var handler = new ServiceIpcHandler(identityService);

        IdentityResultPayload first = await handler.GetIdentityAsync(CancellationToken.None);
        IdentityResultPayload second = await handler.GetIdentityAsync(CancellationToken.None);

        Assert.Equal(first, second);
    }

    [Fact]
    public void Constructor_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new ServiceIpcHandler(null!));
    }
}
