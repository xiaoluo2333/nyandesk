using Microsoft.AspNetCore.Builder;
using NyanDesk.Client;
using NyanDesk.Core.Certificates;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol;
using NyanDesk.Server;
using Xunit.Abstractions;

namespace NyanDesk.Integration.Tests;

/// <summary>
/// Real HTTPS/WSS loopback tests for the self-signed CA flow: server CLI-style
/// certificate generation, client CA import, TLS 1.3 validation, WebSocket over
/// TLS, and rotation behaviour when the client still trusts the old CA.
/// </summary>
public sealed class CertificateTrustIntegrationTests
{
    private readonly ITestOutputHelper _output;

    public CertificateTrustIntegrationTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task PrivateCa_EnablesHttpsAndWss_AndRotationReportsActionableError()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            "nyandesk-cert-integration",
            Guid.NewGuid().ToString("N"));
        string serverData = Path.Combine(root, "server");
        string clientData = Path.Combine(root, "client");
        Directory.CreateDirectory(serverData);
        Directory.CreateDirectory(clientData);

        var serverStore = new ServerCertificateStore(serverData);
        var clientStore = new ClientCertificateStore(clientData);
        WebApplication? app = null;
        try
        {
            ServerCertificateOperationResult generated = await serverStore.GenerateAsync(
                new CertificateGenerationOptions { HostNames = ["desk.integration"] });
            app = await StartHttpsServerAsync(serverData);
            string baseAddress = app.Urls.First();
            _output.WriteLine($"HTTPS server: {baseAddress}");

            // Without an imported CA, the .NET client rejects the private CA.
            using (TlsTrustContext emptyTrust = clientStore.CreateTrustContext())
            using (var identityEmpty = new DeviceIdentityService(new EphemeralStore(DeviceIdentity.Create())))
            await using (var rejectedClient = new NyanDeskServerClient(new Uri(baseAddress), identityEmpty, null, emptyTrust))
            {
                await Assert.ThrowsAsync<HttpRequestException>(() => rejectedClient.GetHealthAsync());
                Assert.True(emptyTrust.HasTrustFailure);
                Assert.Contains("尚未导入", emptyTrust.LastFailureReason, StringComparison.Ordinal);
                Assert.NotNull(emptyTrust.LastPresentedCertificate);
            }

            // Import the server CA (as the client settings page does) and run the full chain.
            TrustImportResult imported = await clientStore.ImportAsync(
                await File.ReadAllBytesAsync(generated.AuthorityCertificatePath),
                "nyandesk-ca.crt",
                password: null);
            Assert.Equal(generated.Status.Authority.Sha256Fingerprint, imported.Authority.Sha256Fingerprint);

            using (TlsTrustContext trust = clientStore.CreateTrustContext())
            using (var identity = new DeviceIdentityService(new EphemeralStore(DeviceIdentity.Create())))
            await using (var client = new NyanDeskServerClient(new Uri(baseAddress), identity, null, trust))
            {
                ServerHealth health = await client.GetHealthAsync();
                Assert.Equal("NyanDesk", health.Product);

                ServerCertificateInfo certificate = await client.GetCertificateInfoAsync();
                Assert.Equal(generated.Status.Authority.Sha256Fingerprint, certificate.CaFingerprint);
                Assert.Equal(generated.Status.Server.Sha256Fingerprint, certificate.ServerFingerprint);
                Assert.Contains("desk.integration", certificate.DnsNames);
                Assert.Contains("127.0.0.1", certificate.IpAddresses);
                Assert.Null(trust.LastFailureReason);

                DeviceRegistration registration = await client.RegisterAsync("tls-client", "linux");
                ServerSession session = await client.LoginWithServerKeyAsync(
                    ServerHost.ServerKey,
                    registration.DeviceCode);
                await using SignalConnection signal = await client.ConnectSignalAsync(session, "controller");
                SignalPongPayload pong = await signal.PingAsync();
                Assert.True(pong.ServerTimeUtc > DateTimeOffset.UtcNow.AddMinutes(-5));
                await signal.CloseAsync();
            }

            // Rotate the server CA; the client still trusts the old CA and must fail clearly.
            await app.StopAsync();
            await app.DisposeAsync();
            app = null;

            ServerCertificateOperationResult rotated = await serverStore.GenerateAsync(
                new CertificateGenerationOptions { HostNames = ["desk.integration"], Rotate = true });
            Assert.True(rotated.Rotated);
            Assert.NotEqual(
                generated.Status.Authority.Sha256Fingerprint,
                rotated.Status.Authority.Sha256Fingerprint);

            app = await StartHttpsServerAsync(serverData);
            baseAddress = app.Urls.First();

            using (TlsTrustContext staleTrust = clientStore.CreateTrustContext())
            using (var identity = new DeviceIdentityService(new EphemeralStore(DeviceIdentity.Create())))
            await using (var staleClient = new NyanDeskServerClient(new Uri(baseAddress), identity, null, staleTrust))
            {
                await Assert.ThrowsAsync<HttpRequestException>(() => staleClient.GetHealthAsync());
                Assert.True(staleTrust.HasTrustFailure);
                Assert.Contains("不受信任", staleTrust.LastFailureReason, StringComparison.Ordinal);
                Assert.Contains("轮换", staleTrust.LastFailureReason, StringComparison.Ordinal);
                Assert.Contains(
                    rotated.Status.Server.Sha256Fingerprint[..16],
                    staleTrust.LastFailureReason,
                    StringComparison.Ordinal);
                Assert.Contains(
                    generated.Status.Authority.Sha256Fingerprint[..16],
                    staleTrust.LastFailureReason,
                    StringComparison.Ordinal);
            }

            // Re-importing the rotated CA restores trust using the same IP-only endpoint.
            TrustImportResult reimported = await clientStore.ImportAsync(
                await File.ReadAllBytesAsync(rotated.AuthorityCertificatePath),
                "nyandesk-ca-rotated.crt",
                password: null);
            Assert.True(reimported.Replaced);
            Assert.Equal(generated.Status.Authority.Sha256Fingerprint, reimported.PreviousAuthorityFingerprint);

            using (TlsTrustContext freshTrust = clientStore.CreateTrustContext())
            using (var identity = new DeviceIdentityService(new EphemeralStore(DeviceIdentity.Create())))
            await using (var freshClient = new NyanDeskServerClient(new Uri(baseAddress), identity, null, freshTrust))
            {
                ServerHealth health = await freshClient.GetHealthAsync();
                Assert.Equal("NyanDesk", health.Product);
                ServerCertificateInfo certificate = await freshClient.GetCertificateInfoAsync();
                Assert.Equal(rotated.Status.Authority.Sha256Fingerprint, certificate.CaFingerprint);
                Assert.Equal(rotated.Status.Server.Sha256Fingerprint, certificate.ServerFingerprint);
                Assert.Null(freshTrust.LastFailureReason);
            }
        }
        finally
        {
            if (app is not null)
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }

            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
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

    private static async Task<WebApplication> StartHttpsServerAsync(string dataDirectory)
    {
        var options = new ServerOptions
        {
            DataDirectory = dataDirectory,
            Version = "0.0.0-test",
            Urls = ["https://127.0.0.1:0"],
            ServerKey = ServerHost.ServerKey,
        };
        WebApplication app = NyanDeskServer.Build(options);
        await app.StartAsync();
        return app;
    }

    private sealed class EphemeralStore(DeviceIdentity identity) : IDeviceIdentityStore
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
