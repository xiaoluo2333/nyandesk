using Microsoft.AspNetCore.Builder;
using NyanDesk.Client;
using NyanDesk.Core.Devices;
using NyanDesk.Server;
using Xunit.Abstractions;

namespace NyanDesk.Integration.Tests;

/// <summary>Starts the real server in-process and creates clients with isolated identities.</summary>
internal sealed class ServerHost : IAsyncDisposable
{
    internal const string ServerKeyPrefix = "NyanDesk@Integration-2026-";

    internal static readonly string ServerKey =
        ServerKeyPrefix + new string('a', 114 - ServerKeyPrefix.Length);

    private readonly WebApplication _app;
    private readonly List<DeviceIdentityService> _identities = [];
    private readonly DeviceIdentityService _defaultIdentity;
    private readonly string _dataDirectory;

    private ServerHost(WebApplication app, DeviceIdentity identity, string dataDirectory, string baseAddress)
    {
        _app = app;
        Identity = identity;
        _dataDirectory = dataDirectory;
        BaseAddress = baseAddress;
        _defaultIdentity = new DeviceIdentityService(new InMemoryIdentityStore(identity));
        _identities.Add(_defaultIdentity);
    }

    internal DeviceIdentity Identity { get; }

    internal string BaseAddress { get; }

    internal string DeviceCode => Identity.DeviceCode.ToCompactString();

    internal static async Task<ServerHost> StartAsync(ITestOutputHelper output)
    {
        string dataDirectory = Path.Combine(
            Path.GetTempPath(),
            "nyandesk-integration-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dataDirectory);

        var options = new ServerOptions
        {
            DataDirectory = dataDirectory,
            Version = "0.0.0-test",
            Urls = ["http://127.0.0.1:0"],
            ServerKey = ServerHost.ServerKey,
            RelayUrl = "https://relay.invalid/relay",
        };

        WebApplication app = NyanDeskServer.Build(options);
        await app.StartAsync();
        string baseAddress = app.Urls.First();
        output.WriteLine($"server listening on {baseAddress}");

        return new ServerHost(app, DeviceIdentity.Create(), dataDirectory, baseAddress);
    }

    /// <summary>Creates a client bound to a fresh device identity.</summary>
    internal (NyanDeskServerClient Client, DeviceIdentity Identity) CreateClientWithNewIdentity()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        var service = new DeviceIdentityService(new InMemoryIdentityStore(identity));
        _identities.Add(service);
        return (new NyanDeskServerClient(new Uri(BaseAddress), service), identity);
    }

    internal NyanDeskServerClient CreateClient() =>
        new(new Uri(BaseAddress), _defaultIdentity);

    public async ValueTask DisposeAsync()
    {
        foreach (DeviceIdentityService service in _identities)
        {
            service.Dispose();
        }

        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
        try
        {
            if (Directory.Exists(_dataDirectory))
            {
                Directory.Delete(_dataDirectory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class InMemoryIdentityStore(DeviceIdentity identity) : IDeviceIdentityStore
    {
        private DeviceIdentity? _identity = identity;

        public Task<DeviceIdentity?> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_identity);

        public Task SaveAsync(DeviceIdentity identity, CancellationToken cancellationToken = default)
        {
            _identity = identity;
            return Task.CompletedTask;
        }
    }
}
