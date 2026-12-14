using System.Net;
using System.Net.Http.Json;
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
    }

    [Fact]
    public async Task ServerKeyBootstrap_GeneratesKeyOnceAndNeverStoresPlaintext()
    {
        string dataDirectory = ServerTestHost.CreateTempDirectory();
        try
        {
            ServerKeyInitialization first = await ServerKeyBootstrap.EnsureAsync(dataDirectory, providedKey: null);
            Assert.True(first.Created);
            Assert.NotNull(first.PlaintextKey);
            Assert.Equal(114, first.PlaintextKey.Length);
            Assert.Contains(first.PlaintextKey, char.IsAsciiDigit);
            Assert.Contains(first.PlaintextKey, char.IsAsciiLetterUpper);
            Assert.Contains(first.PlaintextKey, char.IsAsciiLetterLower);
            Assert.Contains(first.PlaintextKey, c => ServerKeyGenerator.SpecialCharacters.Contains(c, StringComparison.Ordinal));

            string persisted = await File.ReadAllTextAsync(ServerDataLayout.GetAdminKeyFilePath(dataDirectory));
            Assert.DoesNotContain(first.PlaintextKey, persisted, StringComparison.Ordinal);

            AdminKeyRecord? record = await ServerKeyBootstrap.TryLoadAsync(dataDirectory);
            Assert.NotNull(record);
            Assert.True(ServerKeyBootstrap.Verify(first.PlaintextKey, record));
            Assert.False(ServerKeyBootstrap.Verify(first.PlaintextKey + "x", record));

            ServerKeyInitialization second = await ServerKeyBootstrap.EnsureAsync(dataDirectory, providedKey: null);
            Assert.False(second.Created);
            Assert.Null(second.PlaintextKey);

            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(ServerDataLayout.GetAdminKeyFilePath(dataDirectory)));
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(dataDirectory));
            }        }
        finally
        {
            Directory.Delete(dataDirectory, recursive: true);
        }
    }
}
