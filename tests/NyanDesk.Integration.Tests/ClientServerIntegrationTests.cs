using NyanDesk.Client;
using NyanDesk.Protocol;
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
}
