using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using NyanDesk.Core.Certificates;
using NyanDesk.Ipc;
using NyanDesk.Server;
using NyanDesk.Shell.Linux;

namespace NyanDesk.Shell.Tests;

public sealed class CertificateBridgeTests : IAsyncLifetime
{
    private const string PfxPassword = "Bridge-Test-Pass-987!";
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "nyandesk-cert-bridge-tests-" + Guid.NewGuid().ToString("N"));
    private HostBridge _bridge = null!;
    private HttpClient _client = null!;
    private string _token = string.Empty;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(_root, "web", "assets"));
        await File.WriteAllTextAsync(
            Path.Combine(_root, "web", "index.html"),
            "<!doctype html><html><head><title>NyanDesk</title></head><body><div id=\"app\"></div></body></html>");
        _bridge = await HostBridge.StartAsync(new HostBridgeOptions
        {
            WebRoot = Path.Combine(_root, "web"),
            Version = "0.4.8-alpha-test",
            Port = 0,
            DataDirectory = Path.Combine(_root, "data"),
            IpcEndpoint = IpcServerEndpointFor("missing-cert-bridge"),
        });
        _client = new HttpClient { BaseAddress = _bridge.Url };
        string bootstrap = await _client.GetStringAsync(HostBridge.BootstrapPath);
        Match match = Regex.Match(bootstrap, "\"token\":\"([0-9a-f]{64})\"");
        Assert.True(match.Success);
        _token = match.Groups[1].Value;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _bridge.DisposeAsync();
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task CertificateEndpoints_RequireHostTokenAndStartEmpty()
    {
        (HttpStatusCode unauthorized, _) = await SendAsync(HttpMethod.Get, "/host/api/certificate", withToken: false);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized);

        (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, "/host/api/certificate");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(body.GetProperty("hasTrustedAuthority").GetBoolean());
        Assert.False(body.GetProperty("hasGeneratedBundle").GetBoolean());
        Assert.True(body.GetProperty("windowsVerificationPending").GetBoolean());
        Assert.Equal(OperatingSystem.IsWindows() ? "windows" : "linux", body.GetProperty("platform").GetString());
    }

    [Fact]
    public async Task GenerateExportImportAndTrust_WorkAndNeverLogSecrets()
    {
        (HttpStatusCode genStatus, JsonElement genBody) = await SendAsync(
            HttpMethod.Post,
            "/host/api/certificate/generate",
            JsonSerializer.Serialize(new { hostname = "bridge.test" }));
        Assert.Equal(HttpStatusCode.OK, genStatus);
        JsonElement genState = genBody.GetProperty("state");
        Assert.True(genState.GetProperty("hasGeneratedBundle").GetBoolean());
        JsonElement bundle = genState.GetProperty("generatedBundle");
        Assert.Contains("bridge.test", bundle.GetProperty("sans").GetString(), StringComparison.Ordinal);
        Assert.Contains("IP:127.0.0.1", bundle.GetProperty("sans").GetString(), StringComparison.Ordinal);
        string serverKeyPath = bundle.GetProperty("serverPrivateKeyPath").GetString()!;
        Assert.True(File.Exists(serverKeyPath));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(serverKeyPath));
        }

        (HttpStatusCode exportStatus, JsonElement exportBody) = await SendAsync(
            HttpMethod.Post,
            "/host/api/certificate/export",
            "{}");
        Assert.Equal(HttpStatusCode.OK, exportStatus);
        Assert.Equal("generated", exportBody.GetProperty("source").GetString());
        string exportPath = exportBody.GetProperty("path").GetString()!;
        Assert.True(File.Exists(exportPath));
        Assert.Contains("BEGIN CERTIFICATE", exportBody.GetProperty("pem").GetString(), StringComparison.Ordinal);

        CertificateMaterial first = CertificateGenerator.Generate();
        string firstBase64 = Convert.ToBase64String(
            Encoding.UTF8.GetBytes(first.AuthorityCertificatePem));
        (HttpStatusCode importStatus, JsonElement importBody) = await SendAsync(
            HttpMethod.Post,
            "/host/api/certificate/import",
            JsonSerializer.Serialize(new
            {
                fileName = "nyandesk-ca.crt",
                contentBase64 = firstBase64,
            }));
        Assert.Equal(HttpStatusCode.OK, importStatus);
        Assert.False(importBody.GetProperty("replaced").GetBoolean());
        JsonElement trusted = importBody.GetProperty("state").GetProperty("trustedAuthority");
        Assert.Equal(
            first.Status.Authority.Sha256Fingerprint,
            trusted.GetProperty("sha256Fingerprint").GetString());

        CertificateMaterial second = CertificateGenerator.Generate();
        (HttpStatusCode replaceStatus, JsonElement replaceBody) = await SendAsync(
            HttpMethod.Post,
            "/host/api/certificate/import",
            JsonSerializer.Serialize(new
            {
                fileName = "rotated-ca.pem",
                contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(second.AuthorityCertificatePem)),
            }));
        Assert.Equal(HttpStatusCode.OK, replaceStatus);
        Assert.True(replaceBody.GetProperty("replaced").GetBoolean());
        Assert.Equal(
            first.Status.Authority.Sha256Fingerprint,
            replaceBody.GetProperty("previousFingerprint").GetString());

        byte[] pfx = CertificateLoader.ExportServerPfx(second, PfxPassword);
        (HttpStatusCode pfxStatus, JsonElement pfxBody) = await SendAsync(
            HttpMethod.Post,
            "/host/api/certificate/import",
            JsonSerializer.Serialize(new
            {
                fileName = "server.pfx",
                contentBase64 = Convert.ToBase64String(pfx),
                password = PfxPassword,
            }));
        Assert.Equal(HttpStatusCode.OK, pfxStatus);
        Assert.Equal(
            second.Status.Authority.Sha256Fingerprint,
            pfxBody.GetProperty("state").GetProperty("trustedAuthority").GetProperty("sha256Fingerprint").GetString());

        (HttpStatusCode badPasswordStatus, JsonElement badPasswordBody) = await SendAsync(
            HttpMethod.Post,
            "/host/api/certificate/import",
            JsonSerializer.Serialize(new
            {
                fileName = "server.pfx",
                contentBase64 = Convert.ToBase64String(pfx),
                password = "wrong-password-xyz",
            }));
        Assert.Equal(HttpStatusCode.BadRequest, badPasswordStatus);
        string badPasswordText = badPasswordBody.GetRawText();
        Assert.DoesNotContain("wrong-password-xyz", badPasswordText, StringComparison.Ordinal);
        Assert.DoesNotContain(PfxPassword, badPasswordText, StringComparison.Ordinal);
        Assert.Equal(
            "certificate_error",
            badPasswordBody.GetProperty("error").GetProperty("code").GetString());

        string trustDirectory = Path.Combine(_root, "data", "certificates");
        string exportedTrust = Path.Combine(trustDirectory, "exports");
        string trustedPem = await File.ReadAllTextAsync(Path.Combine(trustDirectory, "trusted-ca.pem"));
        using X509Certificate2 trustedCertificate = CertificateLoader.LoadSingleCertificate(trustedPem);
        Assert.Equal(
            second.Status.Authority.Sha256Fingerprint,
            CertificateInspection.GetFingerprint(trustedCertificate));
        Assert.True(Directory.Exists(exportedTrust));

        (HttpStatusCode trustStatus, JsonElement trustBody) = await SendAsync(
            HttpMethod.Post,
            "/host/api/certificate/trust/install",
            "{}");
        Assert.Equal(HttpStatusCode.OK, trustStatus);
        if (OperatingSystem.IsLinux() && !Environment.IsPrivilegedProcess)
        {
            Assert.False(trustBody.GetProperty("installed").GetBoolean());
            Assert.True(trustBody.GetProperty("requiresElevation").GetBoolean());
            string commands = string.Join('\n', trustBody.GetProperty("commands").EnumerateArray()
                .Select(item => item.GetString()));
            Assert.Contains("update-ca-certificates", commands, StringComparison.Ordinal);
        }

        string hostLog = await File.ReadAllTextAsync(Path.Combine(_root, "data", "host.log"));
        Assert.DoesNotContain("PRIVATE KEY", hostLog, StringComparison.Ordinal);
        Assert.DoesNotContain(PfxPassword, hostLog, StringComparison.Ordinal);
        Assert.DoesNotContain("wrong-password-xyz", hostLog, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProbeAndHealth_UsePrivateCaTrustForIpEndpoint()
    {
        string serverData = Path.Combine(_root, "https-server");
        Directory.CreateDirectory(serverData);
        var serverStore = new ServerCertificateStore(serverData);
        ServerCertificateOperationResult generated = await serverStore.GenerateAsync(
            new CertificateGenerationOptions { HostNames = ["bridge-probe.test"] });

        WebApplication app = NyanDeskServer.Build(new ServerOptions
        {
            DataDirectory = serverData,
            Version = "0.0.0-test",
            Urls = ["https://127.0.0.1:0"],
            ServerKey = "NyanDesk@Bridge-2026-" + new string('b', 114 - "NyanDesk@Bridge-2026-".Length),
        });
        try
        {
            await app.StartAsync();
            string baseAddress = app.Urls.First();

            // Health fails before the CA is imported and explains what to do.
            (HttpStatusCode healthBeforeStatus, JsonElement healthBefore) = await SendAsync(
                HttpMethod.Post,
                "/host/api/server/health",
                JsonSerializer.Serialize(new { url = baseAddress }));
            Assert.Equal(HttpStatusCode.OK, healthBeforeStatus);
            Assert.False(healthBefore.GetProperty("reachable").GetBoolean());
            Assert.Contains("尚未导入", healthBefore.GetProperty("error").GetString(), StringComparison.Ordinal);

            (HttpStatusCode probeBeforeStatus, JsonElement probeBefore) = await SendAsync(
                HttpMethod.Post,
                "/host/api/certificate/probe",
                JsonSerializer.Serialize(new { url = baseAddress }));
            Assert.Equal(HttpStatusCode.OK, probeBeforeStatus);
            Assert.False(probeBefore.GetProperty("trusted").GetBoolean());
            JsonElement presented = probeBefore.GetProperty("presentedCertificate");
            Assert.Equal(
                generated.Status.Server.Sha256Fingerprint,
                presented.GetProperty("sha256Fingerprint").GetString());

            (HttpStatusCode importStatus, _) = await SendAsync(
                HttpMethod.Post,
                "/host/api/certificate/import",
                JsonSerializer.Serialize(new
                {
                    fileName = "ca.crt",
                    contentBase64 = Convert.ToBase64String(
                        Encoding.UTF8.GetBytes(await File.ReadAllTextAsync(generated.AuthorityCertificatePath))),
                }));
            Assert.Equal(HttpStatusCode.OK, importStatus);

            (HttpStatusCode probeStatus, JsonElement probe) = await SendAsync(
                HttpMethod.Post,
                "/host/api/certificate/probe",
                JsonSerializer.Serialize(new { url = baseAddress }));
            Assert.Equal(HttpStatusCode.OK, probeStatus);
            Assert.True(probe.GetProperty("reachable").GetBoolean());
            Assert.True(probe.GetProperty("trusted").GetBoolean());
            Assert.True(probe.GetProperty("caMatches").GetBoolean());
            Assert.Equal(
                generated.Status.Server.Sha256Fingerprint,
                probe.GetProperty("serverCertificate").GetProperty("serverFingerprint").GetString());
            Assert.Contains(
                "bridge-probe.test",
                probe.GetProperty("serverCertificate").GetProperty("dnsNames").EnumerateArray()
                    .Select(item => item.GetString()));

            (HttpStatusCode healthAfterStatus, JsonElement healthAfter) = await SendAsync(
                HttpMethod.Post,
                "/host/api/server/health",
                JsonSerializer.Serialize(new { url = baseAddress }));
            Assert.Equal(HttpStatusCode.OK, healthAfterStatus);
            Assert.True(healthAfter.GetProperty("reachable").GetBoolean());
            Assert.Equal("NyanDesk", healthAfter.GetProperty("product").GetString());
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private static IpcServerEndpoint IpcServerEndpointFor(string suffix) =>
        OperatingSystem.IsWindows()
            ? IpcServerEndpoint.ForNamedPipe("nyandesk-cert-bridge-" + suffix + "-" + Guid.NewGuid().ToString("N"))
            : IpcServerEndpoint.ForUnixSocket(
                Path.Combine(Path.GetTempPath(), "nyandesk-cert-bridge-" + suffix + "-" + Guid.NewGuid().ToString("N") + ".sock"));

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
        HttpMethod method,
        string path,
        string? json = null,
        bool withToken = true)
    {
        using var request = new HttpRequestMessage(method, path);
        if (withToken)
        {
            request.Headers.Add(HostBridge.TokenHeader, _token);
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using HttpResponseMessage response = await _client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, string.IsNullOrWhiteSpace(text)
            ? default
            : JsonDocument.Parse(text).RootElement.Clone());
    }
}
