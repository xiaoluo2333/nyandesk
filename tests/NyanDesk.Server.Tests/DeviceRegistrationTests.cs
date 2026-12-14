using System.Net;
using System.Text;
using System.Text.Json;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol;
using NyanDesk.Server.Endpoints;
using NyanDesk.Server.Http;

namespace NyanDesk.Server.Tests;

public sealed class DeviceRegistrationTests
{
    [Fact]
    public async Task Register_WithValidSignature_ReturnsDerivedDeviceCode()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        DeviceIdentity identity = DeviceIdentity.Create();

        using HttpResponseMessage response = await TestProtocol.RegisterAsync(host.Client, identity);
        DeviceRegistrationResponse body = await TestProtocol.ReadRegistrationAsync(response);

        Assert.Equal(identity.DeviceCode.ToCompactString(), body.DeviceCode);
        Assert.Equal(identity.DeviceCode.ToDisplayString(), body.DeviceCodeDisplay);
        Assert.Equal(identity.FingerprintHex, body.Fingerprint);
        Assert.True(DateTimeOffset.UtcNow - body.RegisteredAtUtc < TimeSpan.FromMinutes(1));

        string registryFile = ServerDataLayout.GetDevicesFilePath(host.DataDirectory);
        Assert.True(File.Exists(registryFile));
        string json = await File.ReadAllTextAsync(registryFile);
        Assert.DoesNotContain(Convert.ToBase64String(identity.Seed), json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Register_WithTamperedBody_ReturnsUniformUnauthorized()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        DeviceIdentity identity = DeviceIdentity.Create();

        using HttpRequestMessage request = TestProtocol.CreateSignedRequest(
            HttpMethod.Post,
            DeviceEndpoints.RegisterPath,
            identity,
            new { collisionCounter = 0, deviceName = "office-pc", platform = "linux" });

        request.Content = new StringContent(
            "{\"collisionCounter\":0,\"deviceName\":\"evil\",\"platform\":\"linux\"}",
            Encoding.UTF8,
            "application/json");

        using HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        ErrorEnvelope error = await TestProtocol.ReadErrorAsync(response);
        Assert.Equal(1012, error.Error.Code);
        Assert.Equal("authentication failed", error.Error.Message);
    }

    [Fact]
    public async Task Register_WithoutSignatureHeaders_ReturnsUnauthorized()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();

        using var content = new StringContent(
            "{\"collisionCounter\":0,\"deviceName\":\"office-pc\",\"platform\":\"linux\"}",
            Encoding.UTF8,
            "application/json");

        using HttpResponseMessage response = await host.Client.PostAsync(
            new Uri(DeviceEndpoints.RegisterPath, UriKind.Relative),
            content);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        ErrorEnvelope error = await TestProtocol.ReadErrorAsync(response);
        Assert.Equal(1012, error.Error.Code);
    }

    [Fact]
    public async Task Register_WithStaleTimestamp_ReturnsUnauthorized()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        DeviceIdentity identity = DeviceIdentity.Create();

        long staleTimestamp = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds();
        using HttpRequestMessage request = TestProtocol.CreateSignedRequest(
            HttpMethod.Post,
            DeviceEndpoints.RegisterPath,
            identity,
            new { collisionCounter = 0, deviceName = "office-pc", platform = "linux" },
            staleTimestamp);

        using HttpResponseMessage response = await host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Register_WithSameKeyTwice_IsIdempotent()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();
        DeviceIdentity identity = DeviceIdentity.Create();

        using HttpResponseMessage first = await TestProtocol.RegisterAsync(host.Client, identity);
        DeviceRegistrationResponse firstBody = await TestProtocol.ReadRegistrationAsync(first);

        using HttpResponseMessage second = await TestProtocol.RegisterAsync(host.Client, identity);
        DeviceRegistrationResponse secondBody = await TestProtocol.ReadRegistrationAsync(second);

        Assert.Equal(firstBody.DeviceCode, secondBody.DeviceCode);
        Assert.Equal(firstBody.Fingerprint, secondBody.Fingerprint);
        Assert.Equal(firstBody.RegisteredAtUtc, secondBody.RegisteredAtUtc);
    }

    [Fact]
    public async Task Register_WhenCodeBelongsToAnotherKey_Returns409_AndCounterBumpSucceeds()
    {
        string dataDirectory = ServerTestHost.CreateTempDirectory();
        DeviceIdentity identity = DeviceIdentity.Create();
        DeviceIdentity occupant = DeviceIdentity.Create();

        var seeded = new
        {
            schemaVersion = 1,
            devices = new[]
            {
                new
                {
                    deviceCode = identity.DeviceCode.ToCompactString(),
                    publicKey = DeviceRequestSignature.EncodePublicKey(occupant.PublicKey),
                    fingerprint = occupant.FingerprintHex,
                    collisionCounter = 0,
                    deviceName = "other-pc",
                    platform = "linux",
                    registeredAtUtc = DateTimeOffset.UtcNow,
                },
            },
        };

        string registryFile = ServerDataLayout.GetDevicesFilePath(dataDirectory);
        await File.WriteAllTextAsync(registryFile, JsonSerializer.Serialize(seeded, TestProtocol.Json));

        ServerOptions options = ServerTestHost.CreateOptions(dataDirectory);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        using HttpResponseMessage conflict = await TestProtocol.RegisterAsync(host.Client, identity);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        ErrorEnvelope error = await TestProtocol.ReadErrorAsync(conflict);
        Assert.Equal(1001, error.Error.Code);

        DeviceIdentity bumped = DeviceIdentity.FromSeed(identity.Seed, 1);
        using HttpResponseMessage retried = await TestProtocol.RegisterAsync(host.Client, bumped);
        DeviceRegistrationResponse body = await TestProtocol.ReadRegistrationAsync(retried);

        Assert.Equal(bumped.DeviceCode.ToCompactString(), body.DeviceCode);
        Assert.NotEqual(identity.DeviceCode.ToCompactString(), body.DeviceCode);
    }
}
