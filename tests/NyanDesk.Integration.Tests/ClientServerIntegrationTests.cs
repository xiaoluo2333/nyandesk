using Microsoft.AspNetCore.Builder;
using NyanDesk.Client;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol;
using NyanDesk.Server;
using Xunit.Abstractions;

namespace NyanDesk.Integration.Tests;

/// <summary>
/// Cross-layer tests: the real <see cref="NyanDesk.Client.NyanDeskServerClient"/>
/// against the real control-plane server, over loopback HTTP/WebSocket.
/// </summary>
public sealed class ClientServerIntegrationTests
{
    private readonly ITestOutputHelper _output;

    public ClientServerIntegrationTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task Health_IsServedWithoutAuthentication()
    {
        await using ServerHost host = await ServerHost.StartAsync(_output);
        await using var client = host.CreateClient();

        ServerHealth health = await client.GetHealthAsync();

        Assert.Equal("NyanDesk", health.Product);
        Assert.Equal(ProtocolConstants.VersionLabel, health.Protocol);
        Assert.True(health.ServerTimeUtc > DateTimeOffset.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task RegisterLoginAndSignal_WorksEndToEnd()
    {
        await using ServerHost host = await ServerHost.StartAsync(_output);
        await using var client = host.CreateClient();

        DeviceRegistration registration = await client.RegisterAsync("cloud-desktop", "linux");
        Assert.Equal(host.DeviceCode, registration.DeviceCode);
        Assert.Equal(host.Identity.DeviceCode.ToDisplayString(), registration.DeviceCodeDisplay);
        Assert.Equal(Convert.ToHexStringLower(host.Identity.ComputeFingerprint()), registration.Fingerprint);

        ServerSession session = await client.LoginWithServerKeyAsync(ServerHost.ServerKey, registration.DeviceCode);
        Assert.False(string.IsNullOrWhiteSpace(session.Token));
        Assert.True(session.IsValidAt(DateTimeOffset.UtcNow));
        Assert.Equal("0.0.0-test", session.ServerVersion);

        await using SignalConnection signal = await client.ConnectSignalAsync(session, "controller");
        Assert.Equal(16, signal.SessionId.Length);
        Assert.Equal(ProtocolConstants.VersionLabel, signal.Protocol);
        Assert.Equal("0.0.0-test", signal.ServerVersion);

        SignalPongPayload pong = await signal.PingAsync();
        Assert.True(pong.ServerTimeUtc > DateTimeOffset.UtcNow.AddMinutes(-5));
        Assert.True(signal.OutgoingSequence >= 2);

        await signal.CloseAsync();
        ServerHealth afterClose = await client.GetHealthAsync();
        Assert.Equal("NyanDesk", afterClose.Product);
    }

    [Fact]
    public async Task RepeatedRegistration_IsIdempotent()
    {
        await using ServerHost host = await ServerHost.StartAsync(_output);
        await using var client = host.CreateClient();

        DeviceRegistration first = await client.RegisterAsync("cloud", "linux");
        DeviceRegistration second = await client.RegisterAsync("cloud", "linux");

        Assert.Equal(first.DeviceCode, second.DeviceCode);
        Assert.Equal(first.RegisteredAtUtc, second.RegisteredAtUtc);
    }

    [Fact]
    public async Task Login_WithWrongServerKey_ReturnsUniformAuthFailure()
    {
        await using ServerHost host = await ServerHost.StartAsync(_output);
        await using var client = host.CreateClient();
        DeviceRegistration registration = await client.RegisterAsync("cloud", "linux");

        ServerRequestException ex = await Assert.ThrowsAsync<ServerRequestException>(() =>
            client.LoginWithServerKeyAsync(new string('z', 114), registration.DeviceCode));

        Assert.Equal(ProtocolErrorCode.AuthFailed, ex.Code);
        Assert.Equal(401, ex.HttpStatusCode);
        Assert.Equal("authentication failed", ex.Message);
    }

    [Fact]
    public async Task Signal_WithExpiredSession_FailsBeforeConnecting()
    {
        await using ServerHost host = await ServerHost.StartAsync(_output);
        await using var client = host.CreateClient();
        var expired = new ServerSession("token", DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow, "test");

        ServerRequestException ex = await Assert.ThrowsAsync<ServerRequestException>(() =>
            client.ConnectSignalAsync(expired, "controller"));

        Assert.Equal(ProtocolErrorCode.AuthFailed, ex.Code);
    }

    [Fact]
    public async Task Signal_UnknownFrameType_ReportsProtocolError()
    {
        await using ServerHost host = await ServerHost.StartAsync(_output);
        await using var client = host.CreateClient();
        DeviceRegistration registration = await client.RegisterAsync("cloud", "linux");
        ServerSession session = await client.LoginWithServerKeyAsync(ServerHost.ServerKey, registration.DeviceCode);
        await using SignalConnection signal = await client.ConnectSignalAsync(session, "controller");

        await signal.SendAsync(
            (FrameType)0x55,
            ControlMessageCodec.Create(ControlMessageTypes.SignalPing, new SignalPingPayload(1)));

        ServerRequestException ex = await Assert.ThrowsAsync<ServerRequestException>(() => signal.ReceiveAsync());
        Assert.Equal(ProtocolErrorCode.Internal, ex.Code);
        Assert.Contains("unsupported", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ServerHost : IAsyncDisposable
    {
        internal const string ServerKeyPrefix = "NyanDesk@Integration-2026-";

        internal static readonly string ServerKey =
            ServerKeyPrefix + new string('a', 114 - ServerKeyPrefix.Length);

        private readonly WebApplication _app;
        private readonly DeviceIdentityService _identityService;
        private readonly string _dataDirectory;

        private ServerHost(
            WebApplication app,
            DeviceIdentityService identityService,
            DeviceIdentity identity,
            string dataDirectory,
            string baseAddress)
        {
            _app = app;
            _identityService = identityService;
            Identity = identity;
            _dataDirectory = dataDirectory;
            BaseAddress = baseAddress;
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
            };

            WebApplication app = NyanDeskServer.Build(options);
            await app.StartAsync();
            string baseAddress = app.Urls.First();
            output.WriteLine($"server listening on {baseAddress}");

            DeviceIdentity identity = DeviceIdentity.Create();
            var identityService = new DeviceIdentityService(new InMemoryIdentityStore(identity));
            return new ServerHost(app, identityService, identity, dataDirectory, baseAddress);
        }

        internal NyanDesk.Client.NyanDeskServerClient CreateClient() =>
            new(new Uri(BaseAddress), _identityService);

        public async ValueTask DisposeAsync()
        {
            _identityService.Dispose();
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
