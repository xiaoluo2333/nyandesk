using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using NyanDesk.Core.Certificates;
using NyanDesk.Server.Tls;
using NyanDesk.Server.Web;
using NyanDesk.Server.Endpoints;

namespace NyanDesk.Server.Tests;

public sealed class TlsSettingsEndpointsTests
{
    private const string BootstrapDeviceName = "xiaoluo114514QAQ";

    [Fact]
    public async Task WebTlsEndpoints_RequireSessionAndExposeDefaults()
    {
        using var temp = new TempDirectory();
        await using TlsServerHost server = await TlsServerHost.StartAsync(temp.Path);
        using HttpClient anonymous = server.CreateClient(server.SelfSignedAuthorityPem);
        using HttpResponseMessage unauthorized = await anonymous.GetAsync(TlsSettingsEndpoints.BasePath);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        using var forbiddenRequest = new HttpRequestMessage(HttpMethod.Post, TlsSettingsEndpoints.Port80Path)
        {
            Content = JsonContent.Create(new { policy = "off" }),
        };
        using HttpResponseMessage forbidden = await anonymous.SendAsync(forbiddenRequest);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        await server.LoginAsync();
        using HttpResponseMessage statusResponse = await server.Client.GetAsync(TlsSettingsEndpoints.BasePath);
        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
        JsonElement status = await ReadJsonAsync(statusResponse);
        Assert.Equal("self_signed", status.GetProperty("mode").GetString());
        Assert.Equal("redirect", status.GetProperty("port80Policy").GetString());
        Assert.True(status.GetProperty("tlsActive").GetBoolean());
        Assert.False(status.GetProperty("port80Listening").GetBoolean());
        Assert.Equal("127.0.0.1", status.GetProperty("currentHost").GetString());
        Assert.Equal(
            server.SelfSignedServerFingerprint,
            status.GetProperty("certificate").GetProperty("serverFingerprint").GetString());
        Assert.Equal(
            server.SelfSignedAuthorityFingerprint,
            status.GetProperty("privateCaFingerprint").GetString());
        Assert.Equal(
            "/api/v1/certificate/ca",
            status.GetProperty("browserTrust").GetProperty("caDownloadPath").GetString());
        JsonElement acme = status.GetProperty("acme");
        Assert.False(acme.GetProperty("enabled").GetBoolean());
        Assert.Equal("http-01", acme.GetProperty("challenge").GetString());
    }

    [Fact]
    public async Task PublicCertificateImport_HotReloadsAndRejectsSanMismatchWithoutInterruption()
    {
        using var temp = new TempDirectory();
        await using TlsServerHost server = await TlsServerHost.StartAsync(temp.Path);
        await server.LoginAsync();

        TestChain publicChain = TestChain.Create(["localhost", "desk.example.com"], ["127.0.0.1"]);
        JsonElement imported = await server.ImportAsync(
            "public_ip",
            publicChain.LeafPem + publicChain.IntermediatePem + publicChain.RootPem,
            publicChain.LeafKeyPem);
        Assert.Equal("public_ip", imported.GetProperty("status").GetProperty("mode").GetString());
        Assert.True(imported.GetProperty("reloaded").GetBoolean());
        Assert.Equal(
            publicChain.LeafFingerprint,
            imported.GetProperty("status").GetProperty("certificate").GetProperty("serverFingerprint").GetString());
        Assert.True(
            imported.GetProperty("status").GetProperty("certificate").GetProperty("chainComplete").GetBoolean());
        Assert.False(
            imported.GetProperty("status").GetProperty("certificate").GetProperty("rootTrustedByOs").GetBoolean());

        // The next TLS handshake must present the imported certificate without restarting the server.
        server.UsePublicTrust(publicChain.RootPem);
        using HttpClient probe = server.CreateClient(publicChain.RootPem);
        using HttpResponseMessage health = await probe.GetAsync("/api/v1/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        using HttpResponseMessage certInfo = await probe.GetAsync("/api/v1/certificate");
        Assert.Equal(HttpStatusCode.OK, certInfo.StatusCode);
        JsonElement certInfoBody = await ReadJsonAsync(certInfo);
        Assert.Equal(publicChain.LeafFingerprint, certInfoBody.GetProperty("serverFingerprint").GetString());
        string presented = await TlsServerHost.GetPresentedFingerprintAsync(server.BaseAddress, publicChain.RootPem);
        Assert.Equal(publicChain.LeafFingerprint, presented);

        // A certificate covering a different host is rejected with the exact gap and the old cert keeps serving.
        TestChain mismatched = TestChain.Create(["a.example.com"], []);
        using HttpResponseMessage rejected = await server.PostJsonAsync(
            TlsSettingsEndpoints.ImportPath,
            new
            {
                mode = "public_ip",
                fileName = "fullchain.pem",
                contentBase64 = Convert.ToBase64String(
                    Encoding.UTF8.GetBytes(mismatched.LeafPem + mismatched.IntermediatePem + mismatched.RootPem)),
                privateKeyContentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(mismatched.LeafKeyPem)),
            });
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        JsonElement rejectionBody = await ReadJsonAsync(rejected);
        Assert.Equal("certificate_error", rejectionBody.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(
            "证书只覆盖 a.example.com，当前用 127.0.0.1 访问",
            rejectionBody.GetProperty("error").GetProperty("message").GetString());

        using HttpResponseMessage stillHealthy = await probe.GetAsync("/api/v1/health");
        Assert.Equal(HttpStatusCode.OK, stillHealthy.StatusCode);
        Assert.Equal(
            publicChain.LeafFingerprint,
            await TlsServerHost.GetPresentedFingerprintAsync(server.BaseAddress, publicChain.RootPem));

        using HttpResponseMessage statusAfterReject = await server.Client.GetAsync(TlsSettingsEndpoints.BasePath);
        JsonElement statusBody = await ReadJsonAsync(statusAfterReject);
        Assert.Equal("public_ip", statusBody.GetProperty("mode").GetString());
        Assert.Equal(
            publicChain.LeafFingerprint,
            statusBody.GetProperty("certificate").GetProperty("serverFingerprint").GetString());

        // Switching back restores the self-signed private track and the original client trust.
        using HttpResponseMessage switched = await server.PostJsonAsync(
            TlsSettingsEndpoints.ModePath,
            new { mode = "self_signed" });
        Assert.Equal(HttpStatusCode.OK, switched.StatusCode);
        JsonElement switchedBody = await ReadJsonAsync(switched);
        Assert.Equal("self_signed", switchedBody.GetProperty("status").GetProperty("mode").GetString());
        Assert.Equal(
            server.SelfSignedServerFingerprint,
            await TlsServerHost.GetPresentedFingerprintAsync(server.BaseAddress, server.SelfSignedAuthorityPem));
    }

    [Fact]
    public async Task Port80PolicyPersistsBothModes()
    {
        using var temp = new TempDirectory();
        await using TlsServerHost server = await TlsServerHost.StartAsync(temp.Path);
        await server.LoginAsync();

        using HttpResponseMessage offResponse = await server.PostJsonAsync(
            TlsSettingsEndpoints.Port80Path,
            new { policy = "off" });
        Assert.Equal(HttpStatusCode.OK, offResponse.StatusCode);
        JsonElement offBody = await ReadJsonAsync(offResponse);
        Assert.Equal("off", offBody.GetProperty("port80Policy").GetString());
        Assert.Equal(
            ServerTlsSettingsStore.Port80Off,
            new ServerTlsSettingsStore(temp.Path).Load().Port80Policy);

        using HttpResponseMessage redirectResponse = await server.PostJsonAsync(
            TlsSettingsEndpoints.Port80Path,
            new { policy = "redirect" });
        Assert.Equal(HttpStatusCode.OK, redirectResponse.StatusCode);
        JsonElement redirectBody = await ReadJsonAsync(redirectResponse);
        Assert.Equal("redirect", redirectBody.GetProperty("port80Policy").GetString());
        Assert.Equal(
            ServerTlsSettingsStore.Port80Redirect,
            new ServerTlsSettingsStore(temp.Path).Load().Port80Policy);

        using HttpResponseMessage invalid = await server.PostJsonAsync(
            TlsSettingsEndpoints.Port80Path,
            new { policy = "bogus" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        string text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private sealed class TlsServerHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly CookieContainer _cookies = new();
        private readonly List<TlsTrustContext> _trusts = [];
        private HttpClient _client;

        private TlsServerHost(
            WebApplication app,
            string baseAddress,
            string authorityPem,
            string authorityFingerprint,
            string serverFingerprint)
        {
            _app = app;
            BaseAddress = baseAddress;
            SelfSignedAuthorityPem = authorityPem;
            SelfSignedAuthorityFingerprint = authorityFingerprint;
            SelfSignedServerFingerprint = serverFingerprint;
            _client = CreateClient(authorityPem);
        }

        public string BaseAddress { get; }

        public HttpClient Client => _client;

        public string SelfSignedAuthorityPem { get; }

        public string SelfSignedAuthorityFingerprint { get; }

        public string SelfSignedServerFingerprint { get; }

        public static async Task<TlsServerHost> StartAsync(string dataDirectory)
        {
            var store = new ServerCertificateStore(dataDirectory);
            ServerCertificateOperationResult generated = await store.GenerateAsync(
                new CertificateGenerationOptions { HostNames = ["localhost"] });
            string authorityPem = await File.ReadAllTextAsync(generated.AuthorityCertificatePath);
            var options = new ServerOptions
            {
                DataDirectory = dataDirectory,
                Version = "0.0.0-test",
                Urls = ["https://127.0.0.1:0"],
                ServerKey = ServerTestHost.TestServerKey,
            };
            WebApplication app = NyanDeskServer.Build(options);
            await app.StartAsync();
            return new TlsServerHost(
                app,
                app.Urls.First(),
                authorityPem,
                generated.Status.Authority.Sha256Fingerprint,
                generated.Status.Server.Sha256Fingerprint);
        }

        public HttpClient CreateClient(string rootPem)
        {
            X509Certificate2 root = CertificateLoader.LoadSingleCertificate(rootPem);
            var trust = new TlsTrustContext(root);
            _trusts.Add(trust);
            SocketsHttpHandler handler = trust.CreateHandler();
            handler.UseCookies = true;
            handler.CookieContainer = _cookies;
            return new HttpClient(handler)
            {
                BaseAddress = new Uri(BaseAddress),
                Timeout = TimeSpan.FromSeconds(20),
            };
        }

        public async Task LoginAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/web-login")
            {
                Content = JsonContent.Create(new
                {
                    deviceName = BootstrapDeviceName,
                    serverKey = ServerTestHost.TestServerKey,
                }),
            };
            request.Headers.Add("X-NyanDesk-Web", "1");
            using HttpResponseMessage response = await _client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? cookies));
            Assert.Contains(
                cookies,
                cookie => cookie.StartsWith(WebEndpoints.SessionCookieName, StringComparison.Ordinal));
        }

        public void UsePublicTrust(string rootPem)
        {
            _client.Dispose();
            _client = CreateClient(rootPem);
        }

        public async Task<JsonElement> ImportAsync(string mode, string chainPem, string keyPem)
        {
            using HttpResponseMessage response = await PostJsonAsync(
                TlsSettingsEndpoints.ImportPath,
                new
                {
                    mode,
                    fileName = "fullchain.pem",
                    contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(chainPem)),
                    privateKeyContentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(keyPem)),
                });
            string body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, body);
            return JsonDocument.Parse(body).RootElement.Clone();
        }

        public Task<HttpResponseMessage> PostJsonAsync(string path, object body)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = JsonContent.Create(body),
            };
            request.Headers.Add("X-NyanDesk-Web", "1");
            return _client.SendAsync(request);
        }

        public static async Task<string> GetPresentedFingerprintAsync(string baseAddress, string rootPem)
        {
            using X509Certificate2 root = CertificateLoader.LoadSingleCertificate(rootPem);
            using var trust = new TlsTrustContext(root);
            using SocketsHttpHandler handler = trust.CreateHandler();
            using var client = new HttpClient(handler)
            {
                BaseAddress = new Uri(baseAddress),
                Timeout = TimeSpan.FromSeconds(20),
            };
            using HttpResponseMessage response = await client.GetAsync("/api/v1/health");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return trust.LastPresentedCertificate?.Sha256Fingerprint ?? string.Empty;
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            foreach (TlsTrustContext trust in _trusts)
            {
                trust.Dispose();
            }

            await _app.StopAsync().ConfigureAwait(false);
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed record TestChain(
        string RootPem,
        string IntermediatePem,
        string LeafPem,
        string LeafKeyPem,
        string LeafFingerprint)
    {
        public static TestChain Create(IReadOnlyList<string> dnsNames, IReadOnlyList<string> ipAddresses)
        {
            DateTimeOffset start = DateTimeOffset.UtcNow.AddHours(-1);
            DateTimeOffset rootEnd = DateTimeOffset.UtcNow.AddYears(5);

            using RSA rootKey = RSA.Create(2048);
            var rootRequest = new CertificateRequest(
                "CN=Server Test Public Root",
                rootKey,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 1, true));
            rootRequest.CertificateExtensions.Add(
                new X509KeyUsageExtension(
                    X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature,
                    true));
            rootRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(rootRequest.PublicKey, false));
            using X509Certificate2 root = rootRequest.CreateSelfSigned(start, rootEnd);

            using RSA intermediateKey = RSA.Create(2048);
            var intermediateRequest = new CertificateRequest(
                "CN=Server Test Public Intermediate",
                intermediateKey,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            intermediateRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
            intermediateRequest.CertificateExtensions.Add(
                new X509KeyUsageExtension(
                    X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature,
                    true));
            intermediateRequest.CertificateExtensions.Add(
                new X509SubjectKeyIdentifierExtension(intermediateRequest.PublicKey, false));
            using X509Certificate2 intermediatePublic = intermediateRequest.Create(
                root,
                start,
                DateTimeOffset.UtcNow.AddYears(2),
                CreateSerial());
            using X509Certificate2 intermediate = intermediatePublic.CopyWithPrivateKey(intermediateKey);

            using RSA leafKey = RSA.Create(2048);
            var leafRequest = new CertificateRequest(
                $"CN={dnsNames.FirstOrDefault() ?? ipAddresses[0]}",
                leafKey,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            leafRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            leafRequest.CertificateExtensions.Add(
                new X509KeyUsageExtension(
                    X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                    true));
            leafRequest.CertificateExtensions.Add(
                new X509EnhancedKeyUsageExtension(
                    new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") },
                    false));
            leafRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(leafRequest.PublicKey, false));
            var san = new SubjectAlternativeNameBuilder();
            foreach (string dns in dnsNames)
            {
                san.AddDnsName(dns);
            }

            foreach (string ip in ipAddresses)
            {
                san.AddIpAddress(IPAddress.Parse(ip));
            }

            leafRequest.CertificateExtensions.Add(san.Build());
            using X509Certificate2 leafPublic = leafRequest.Create(
                intermediate,
                DateTimeOffset.UtcNow.AddMinutes(-5),
                DateTimeOffset.UtcNow.AddDays(60),
                CreateSerial());
            return new TestChain(
                root.ExportCertificatePem() + "\n",
                intermediatePublic.ExportCertificatePem() + "\n",
                leafPublic.ExportCertificatePem() + "\n",
                leafKey.ExportPkcs8PrivateKeyPem(),
                CertificateInspection.GetFingerprint(leafPublic));
        }

        private static byte[] CreateSerial()
        {
            byte[] serial = RandomNumberGenerator.GetBytes(16);
            serial[0] &= 0x7F;
            if (serial[0] == 0)
            {
                serial[0] = 0x01;
            }

            return serial;
        }
    }
}
