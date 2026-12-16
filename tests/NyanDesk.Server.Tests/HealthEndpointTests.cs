using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NyanDesk.Protocol.Transport;
using NyanDesk.Server.Crypto;
using NyanDesk.Server.Endpoints;

namespace NyanDesk.Server.Tests;

public sealed class HealthEndpointTests
{
    [Fact]
    public async Task Health_ReturnsProductVersionAndProtocol()
    {
        await using ServerTestHost host = await ServerTestHost.StartAsync();

        using HttpResponseMessage response = await host.Client.GetAsync(new Uri("/api/v1/health", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        HealthResponse? health = await response.Content.ReadFromJsonAsync<HealthResponse>(TestProtocol.Json);
        Assert.NotNull(health);
        Assert.Equal("NyanDesk", health.Product);
        Assert.Equal("0.0.0-test", health.Version);
        Assert.Equal("nd/1", health.Protocol);
        Assert.True(
            DateTimeOffset.UtcNow - health.ServerTimeUtc.ToUniversalTime() < TimeSpan.FromMinutes(1),
            "health serverTimeUtc should be close to now");
        Assert.NotNull(health.DataPlane);
        Assert.Equal("websocket", health.DataPlane!.Transport);
        Assert.Equal(QuicSupport.Current.IsSupported, health.DataPlane.QuicSupported);
        Assert.False(string.IsNullOrWhiteSpace(health.DataPlane.QuicReason));
    }

    [Fact]
    public async Task ServerKeyBootstrap_EncryptsKeyAndReturnsItOnce()
    {
        string dataDirectory = ServerTestHost.CreateTempDirectory();
        try
        {
            var options = new ServerOptions
            {
                DataDirectory = dataDirectory,
                Urls = [ServerTestHost.LoopbackEphemeralUrl],
            };

            using var store = new AdminKeyStore(options, NullLogger<AdminKeyStore>.Instance);
            ServerKeyInitialization first = await store.EnsureInitializedAsync();
            Assert.True(first.Created);
            Assert.NotNull(first.PlaintextKey);
            Assert.Equal(114, first.PlaintextKey.Length);
            Assert.Contains(first.PlaintextKey, char.IsAsciiDigit);
            Assert.Contains(first.PlaintextKey, char.IsAsciiLetterUpper);
            Assert.Contains(first.PlaintextKey, char.IsAsciiLetterLower);
            Assert.Contains(first.PlaintextKey, c => ServerKeyGenerator.SpecialCharacters.Contains(c, StringComparison.Ordinal));

            byte[] persisted = await File.ReadAllBytesAsync(XlKeyStore.GetPath(dataDirectory));
            Assert.DoesNotContain(first.PlaintextKey, Encoding.UTF8.GetString(persisted), StringComparison.Ordinal);

            XlKeyContent? loaded = await XlKeyStore.TryLoadAsync(dataDirectory);
            Assert.NotNull(loaded);
            Assert.Equal(first.PlaintextKey, loaded!.ServerKey);
            Assert.Equal(XlKeyFile.ComputeFingerprint(first.PlaintextKey), loaded.Fingerprint);

            Assert.True(await store.VerifyAsync(first.PlaintextKey));
            Assert.False(await store.VerifyAsync(first.PlaintextKey + "x"));

            using var restarted = new AdminKeyStore(options, NullLogger<AdminKeyStore>.Instance);
            ServerKeyInitialization second = await restarted.EnsureInitializedAsync();
            Assert.False(second.Created);
            Assert.Null(second.PlaintextKey);
            Assert.True(await restarted.VerifyAsync(first.PlaintextKey));

            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(XlKeyStore.GetPath(dataDirectory)));
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(MasterKeyFile.GetPath(dataDirectory)));
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(dataDirectory));
            }
        }
        finally
        {
            Directory.Delete(dataDirectory, recursive: true);
        }
    }
}
