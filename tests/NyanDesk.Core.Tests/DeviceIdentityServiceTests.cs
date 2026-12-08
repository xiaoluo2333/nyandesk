using NyanDesk.Core.Devices;

namespace NyanDesk.Core.Tests;

public sealed class DeviceIdentityServiceTests
{
    private sealed class InMemoryStore : IDeviceIdentityStore
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private DeviceIdentity? _identity;
        private int _loadCount;

        public int LoadCount => Volatile.Read(ref _loadCount);

        public int SaveCount { get; private set; }

        public TimeSpan LoadDelay { get; init; } = TimeSpan.Zero;

        public async Task<DeviceIdentity?> LoadAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _loadCount);
            if (LoadDelay > TimeSpan.Zero)
            {
                await Task.Delay(LoadDelay, cancellationToken);
            }

            await _gate.WaitAsync(cancellationToken);
            try
            {
                return _identity;
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task SaveAsync(DeviceIdentity identity, CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                _identity = identity;
                SaveCount++;
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    [Fact]
    public async Task GetOrCreateAsync_CreatesAndPersistsOnce()
    {
        var store = new InMemoryStore { LoadDelay = TimeSpan.FromMilliseconds(10) };
        using var service = new DeviceIdentityService(store);

        DeviceIdentityInfo first = await service.GetOrCreateAsync();
        DeviceIdentityInfo second = await service.GetOrCreateAsync();

        Assert.Equal(first, second);
        Assert.Equal(1, store.LoadCount);
        Assert.Equal(1, store.SaveCount);
        Assert.Equal(9, first.DeviceCodeCompact.Length);
    }

    [Fact]
    public async Task GetOrCreateAsync_ConcurrentCallersShareIdentity()
    {
        var store = new InMemoryStore { LoadDelay = TimeSpan.FromMilliseconds(20) };
        using var service = new DeviceIdentityService(store);

        Task<DeviceIdentityInfo>[] tasks = Enumerable.Range(0, 32)
            .Select(_ => Task.Run(() => service.GetOrCreateAsync()))
            .ToArray();
        DeviceIdentityInfo[] results = await Task.WhenAll(tasks);

        Assert.All(results, result => Assert.Equal(results[0], result));
        Assert.Equal(1, store.SaveCount);
    }

    [Fact]
    public async Task GetOrCreateAsync_ReusesStoredIdentity()
    {
        var store = new InMemoryStore();
        DeviceIdentity existing = DeviceIdentity.Create(collisionCounter: 4);
        await store.SaveAsync(existing);
        int savesBefore = store.SaveCount;

        using var service = new DeviceIdentityService(store);
        DeviceIdentityInfo info = await service.GetOrCreateAsync();

        Assert.Equal(existing.DeviceCode.Value, info.DeviceCodeValue);
        Assert.Equal(4u, info.CollisionCounter);
        Assert.Equal(savesBefore, store.SaveCount);
    }

    [Fact]
    public async Task GetOrCreateAsync_PropagatesStoreFailure()
    {
        using var service = new DeviceIdentityService(new ThrowingStore());
        await Assert.ThrowsAsync<DeviceIdentityStoreException>(() => service.GetOrCreateAsync());
    }

    [Fact]
    public async Task GetOrCreateAsync_AfterDisposeThrows()
    {
        var service = new DeviceIdentityService(new InMemoryStore());
        service.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.GetOrCreateAsync());
    }

    private sealed class ThrowingStore : IDeviceIdentityStore
    {
        public Task<DeviceIdentity?> LoadAsync(CancellationToken cancellationToken = default) =>
            throw new DeviceIdentityStoreException("corrupt");

        public Task SaveAsync(DeviceIdentity identity, CancellationToken cancellationToken = default) =>
            throw new DeviceIdentityStoreException("corrupt");
    }
}
