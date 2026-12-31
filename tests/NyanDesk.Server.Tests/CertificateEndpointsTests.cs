using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using NyanDesk.Core.Certificates;
using NyanDesk.Server.Endpoints;

namespace NyanDesk.Server.Tests;

public sealed class CertificateEndpointsTests
{
    [Fact]
    public async Task CertificateEndpoints_Are404WhenNoCertificateExists()
    {
        ServerOptions options = ServerTestHost.CreateOptions(ServerTestHost.CreateTempDirectory());
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        using HttpResponseMessage info = await host.Client.GetAsync(CertificateEndpoints.InfoPath);
        Assert.Equal(HttpStatusCode.NotFound, info.StatusCode);
        JsonElement infoBody = await ReadJsonAsync(info);
        Assert.Equal(1016, infoBody.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Contains(
            "cert generate",
            infoBody.GetProperty("error").GetProperty("message").GetString(),
            StringComparison.Ordinal);

        using HttpResponseMessage ca = await host.Client.GetAsync(CertificateEndpoints.CaPath);
        Assert.Equal(HttpStatusCode.NotFound, ca.StatusCode);
    }

    [Fact]
    public async Task CertificateEndpoints_ReturnPublicMetadataAndCaPem()
    {
        string dataDir = ServerTestHost.CreateTempDirectory();
        var store = new ServerCertificateStore(dataDir);
        ServerCertificateOperationResult generated = await store.GenerateAsync(new CertificateGenerationOptions
        {
            HostNames = ["desk.internal"],
        });
        ServerOptions options = ServerTestHost.CreateOptions(dataDir);
        await using ServerTestHost host = await ServerTestHost.StartAsync(options);

        using HttpResponseMessage info = await host.Client.GetAsync(CertificateEndpoints.InfoPath);
        string infoText = await info.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, info.StatusCode);
        Assert.DoesNotContain("PRIVATE KEY", infoText, StringComparison.Ordinal);
        JsonElement body = await ReadJsonAsync(info);
        Assert.Equal(
            generated.Status.Authority.Sha256Fingerprint,
            body.GetProperty("caFingerprint").GetString());
        Assert.Equal(
            generated.Status.Server.Sha256Fingerprint,
            body.GetProperty("serverFingerprint").GetString());
        Assert.Equal("/api/v1/certificate/ca", body.GetProperty("caDownloadPath").GetString());
        Assert.Contains("desk.internal", body.GetProperty("dnsNames").EnumerateArray().Select(x => x.GetString()));
        Assert.Contains("127.0.0.1", body.GetProperty("ipAddresses").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(
            generated.Status.Authority.Subject,
            body.GetProperty("caSubject").GetString());

        using HttpResponseMessage ca = await host.Client.GetAsync(CertificateEndpoints.CaPath);
        string caText = await ca.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, ca.StatusCode);
        Assert.Equal("application/x-pem-file", ca.Content.Headers.ContentType?.MediaType);
        Assert.Contains("BEGIN CERTIFICATE", caText, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE KEY", caText, StringComparison.Ordinal);
        Assert.Equal(
            generated.Status.Authority.Sha256Fingerprint,
            CertificateInspection.GetFingerprint(CertificateLoader.LoadSingleCertificate(caText)));
        Assert.Contains("attachment", ca.Content.Headers.ContentDisposition?.ToString() ?? string.Empty);
    }

    [Fact]
    public async Task HttpsServer_UsesGeneratedCertificateAndRequiresTrustedCa()
    {
        string dataDir = ServerTestHost.CreateTempDirectory();
        var store = new ServerCertificateStore(dataDir);
        ServerCertificateOperationResult generated = await store.GenerateAsync(new CertificateGenerationOptions
        {
            HostNames = ["desk.internal"],
        });

        ServerOptions options = ServerTestHost.CreateOptions(dataDir) with
        {
            Urls = ["https://127.0.0.1:0"],
        };

        WebApplication app = NyanDeskServer.Build(options);
        try
        {
            await app.StartAsync();
            string baseAddress = app.Urls.First();
            Assert.StartsWith("https://", baseAddress, StringComparison.OrdinalIgnoreCase);
            var baseUri = new Uri(baseAddress);

            using X509Certificate2 authority = CertificateLoader.LoadSingleCertificate(
                await File.ReadAllTextAsync(generated.AuthorityCertificatePath));

            using var trust = new TlsTrustContext(authority);
            using var client = new HttpClient(trust.CreateHandler())
            {
                BaseAddress = baseUri,
                Timeout = TimeSpan.FromSeconds(20),
            };

            using HttpResponseMessage health = await client.GetAsync("/api/v1/health");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);

            using HttpResponseMessage certInfo = await client.GetAsync(CertificateEndpoints.InfoPath);
            Assert.Equal(HttpStatusCode.OK, certInfo.StatusCode);
            JsonElement infoBody = await ReadJsonAsync(certInfo);
            Assert.Equal(
                generated.Status.Authority.Sha256Fingerprint,
                infoBody.GetProperty("caFingerprint").GetString());

            using HttpResponseMessage ca = await client.GetAsync(CertificateEndpoints.CaPath);
            Assert.Equal(HttpStatusCode.OK, ca.StatusCode);
            Assert.Equal(
                generated.Status.Server.Sha256Fingerprint,
                CertificateInspection.GetFingerprint(CertificateLoader.LoadSingleCertificate(
                    await File.ReadAllTextAsync(generated.ServerCertificatePath))));

            // Without the imported CA the .NET client must reject the private CA.
            using var untrusted = new TlsTrustContext(null);
            using var rejectedClient = new HttpClient(untrusted.CreateHandler())
            {
                BaseAddress = baseUri,
                Timeout = TimeSpan.FromSeconds(20),
            };
            await Assert.ThrowsAsync<HttpRequestException>(() => rejectedClient.GetAsync("/api/v1/health"));
            Assert.True(untrusted.HasTrustFailure);
            Assert.Contains("尚未导入", untrusted.LastFailureReason, StringComparison.Ordinal);

            string serverLog = await File.ReadAllTextAsync(Path.Combine(dataDir, "server.log"));
            Assert.DoesNotContain("BEGIN PRIVATE KEY", serverLog, StringComparison.Ordinal);
            string serverKey = await File.ReadAllTextAsync(generated.ServerPrivateKeyPath);
            string keyBody = serverKey
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(line => !line.StartsWith("-----", StringComparison.Ordinal)) ?? "PRIVATE-KEY";
            Assert.DoesNotContain(keyBody[..Math.Min(24, keyBody.Length)], serverLog, StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [Fact]
    public void HttpsBuild_WithoutCertificateFailsWithActionableMessage()
    {
        string dataDir = ServerTestHost.CreateTempDirectory();
        ServerOptions options = ServerTestHost.CreateOptions(dataDir) with
        {
            Urls = ["https://127.0.0.1:0"],
        };

        CertificateException error = Assert.Throws<CertificateException>(() => NyanDeskServer.Build(options));
        Assert.Equal(CertificateError.NotFound, error.Error);
        Assert.Contains("cert generate", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cli_CertGenerateShowExportAndImportWork()
    {
        string dataDir = ServerTestHost.CreateTempDirectory();
        Assert.Equal(
            0,
            await Program.Main(["cert", "generate", "--data-dir", dataDir, "--hostname", "cli.test"]));
        var store = new ServerCertificateStore(dataDir);
        CertificateStatusInfo? status = store.TryGetStatus();
        Assert.NotNull(status);
        Assert.Contains("cli.test", status!.Server.DnsNames);

        Assert.Equal(0, await Program.Main(["cert", "show", "--data-dir", dataDir]));

        string exportPath = Path.Combine(dataDir, "exported", "ca.crt");
        Assert.Equal(
            0,
            await Program.Main(["cert", "export-ca", "--data-dir", dataDir, "--out", exportPath]));
        Assert.True(File.Exists(exportPath));

        string importDir = Path.Combine(dataDir, "imported");
        CertificateMaterial material = CertificateGenerator.Generate(new CertificateGenerationOptions
        {
            HostNames = ["imported.test"],
        });
        string caPath = Path.Combine(dataDir, "in-ca.crt");
        string certPath = Path.Combine(dataDir, "in-server.crt");
        string keyPath = Path.Combine(dataDir, "in-server.key");
        await File.WriteAllTextAsync(caPath, material.AuthorityCertificatePem);
        await File.WriteAllTextAsync(certPath, material.ServerCertificatePem);
        await File.WriteAllTextAsync(keyPath, material.ServerPrivateKeyPem);

        Assert.Equal(
            0,
            await Program.Main([
                "cert", "import", "--data-dir", importDir,
                "--ca", caPath, "--cert", certPath, "--key", keyPath,
            ]));
        var importedStore = new ServerCertificateStore(importDir);
        CertificateStatusInfo? imported = importedStore.TryGetStatus();
        Assert.NotNull(imported);
        Assert.Equal(material.Status.Authority.Sha256Fingerprint, imported!.Authority.Sha256Fingerprint);
        Assert.Equal(material.Status.Server.Sha256Fingerprint, imported.Server.Sha256Fingerprint);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(importedStore.ServerKeyPath));
        }
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        string text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }
}
