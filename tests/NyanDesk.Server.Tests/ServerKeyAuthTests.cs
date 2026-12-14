using System.Net;
using System.Net.Http.Json;
using NyanDesk.Core.Devices;
using NyanDesk.Server.Endpoints;
using NyanDesk.Server.Http;

namespace NyanDesk.Server.Tests;

public sealed class ServerKeyAuthTests
{
    [Fact]
    public async Task Login_WithCorrectKey_ReturnsTokenBoundToDevice()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        DeviceIdentity identity = DeviceIdentity.Create();

        using HttpResponseMessage registration = await TestProtocol.RegisterAsync(host.Client, identity);
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        string deviceCode = identity.DeviceCode.ToCompactString();
        using HttpResponseMessage response = await TestProtocol.LoginAsync(
            host.Client,
            identity,
            deviceCode,
            ServerTestHost.TestServerKey);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        ServerKeyLoginResponse? body = await response.Content.ReadFromJsonAsync<ServerKeyLoginResponse>(TestProtocol.Json);
        Assert.NotNull(body);
        Assert.False(string.IsNullOrWhiteSpace(body.Token));
        Assert.True(body.Token.Length >= 43, "a 32-byte token is at least 43 base64url characters");
        Assert.Equal("0.0.0-test", body.ServerVersion);

        TimeSpan ttl = body.ExpiresAtUtc - body.ServerTimeUtc;
        Assert.InRange(ttl, TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(11));
    }

    [Fact]
    public async Task Login_WithWrongKey_ReturnsUniformUnauthorized()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        DeviceIdentity identity = DeviceIdentity.Create();
        using HttpResponseMessage registration = await TestProtocol.RegisterAsync(host.Client, identity);
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        using HttpResponseMessage response = await TestProtocol.LoginAsync(
            host.Client,
            identity,
            identity.DeviceCode.ToCompactString(),
            "wrong-key-wrong-key-wrong-key-wrong-key-wrong");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        ErrorEnvelope error = await TestProtocol.ReadErrorAsync(response);
        Assert.Equal(1012, error.Error.Code);
        Assert.Equal("authentication failed", error.Error.Message);
        Assert.Null(error.Error.DiagnosticId);
    }

    [Fact]
    public async Task Login_ForUnregisteredDevice_ReturnsUniformUnauthorized()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        DeviceIdentity identity = DeviceIdentity.Create();

        using HttpResponseMessage response = await TestProtocol.LoginAsync(
            host.Client,
            identity,
            identity.DeviceCode.ToCompactString(),
            ServerTestHost.TestServerKey);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        ErrorEnvelope error = await TestProtocol.ReadErrorAsync(response);
        Assert.Equal(1012, error.Error.Code);
    }

    [Fact]
    public async Task Login_AfterFiveFailures_IsRateLimited()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        DeviceIdentity identity = DeviceIdentity.Create();
        using HttpResponseMessage registration = await TestProtocol.RegisterAsync(host.Client, identity);
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        string deviceCode = identity.DeviceCode.ToCompactString();
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            using HttpResponseMessage failure = await TestProtocol.LoginAsync(
                host.Client,
                identity,
                deviceCode,
                "wrong-key-wrong-key-wrong-key-wrong-key-wrong");
            Assert.Equal(HttpStatusCode.Unauthorized, failure.StatusCode);
        }

        using HttpResponseMessage blocked = await TestProtocol.LoginAsync(
            host.Client,
            identity,
            deviceCode,
            "wrong-key-wrong-key-wrong-key-wrong-key-wrong");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        ErrorEnvelope error = await TestProtocol.ReadErrorAsync(blocked);
        Assert.Equal(1003, error.Error.Code);

        using HttpResponseMessage correctButBlocked = await TestProtocol.LoginAsync(
            host.Client,
            identity,
            deviceCode,
            ServerTestHost.TestServerKey);
        Assert.Equal(HttpStatusCode.TooManyRequests, correctButBlocked.StatusCode);
    }
}
