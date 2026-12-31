using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NyanDesk.Core.Certificates;

namespace NyanDesk.Core.Tests;

public sealed class CertificateTests
{
    private const string PfxPassword = "NyanDesk-Test-Pass-2026!";

    [Fact]
    public void Generator_CreatesCaAndServerCertificateWithRequiredSans()
    {
        CertificateMaterial material = CertificateGenerator.Generate(new CertificateGenerationOptions
        {
            HostNames = ["desk.internal"],
            IpAddresses = ["10.1.2.3"],
            IncludeLocalAddresses = true,
        });

        Assert.True(material.Status.Authority.IsCertificateAuthority);
        Assert.False(material.Status.Server.IsCertificateAuthority);
        Assert.Equal(64, material.Status.Authority.Sha256Fingerprint.Length);
        Assert.Equal(64, material.Status.Server.Sha256Fingerprint.Length);
        Assert.DoesNotContain("PRIVATE KEY", material.AuthorityCertificatePem, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE KEY", material.ServerCertificatePem, StringComparison.Ordinal);
        Assert.Contains("BEGIN PRIVATE KEY", material.AuthorityPrivateKeyPem, StringComparison.Ordinal);
        Assert.Contains("BEGIN PRIVATE KEY", material.ServerPrivateKeyPem, StringComparison.Ordinal);

        Assert.Contains("localhost", material.Status.Server.DnsNames);
        Assert.Contains("desk.internal", material.Status.Server.DnsNames);
        Assert.Contains(Environment.MachineName, material.Status.Server.DnsNames);
        Assert.Contains("127.0.0.1", material.Status.Server.IpAddresses);
        Assert.Contains("::1", material.Status.Server.IpAddresses);
        Assert.Contains("10.1.2.3", material.Status.Server.IpAddresses);
        Assert.Equal("RSA-2048", material.Status.Server.KeyAlgorithm);
        Assert.Equal("RSA-3072", material.Status.Authority.KeyAlgorithm);

        double leafDays = (material.Status.Server.NotAfterUtc - material.Status.Server.NotBeforeUtc).TotalDays;
        double caYears = (material.Status.Authority.NotAfterUtc - material.Status.Authority.NotBeforeUtc).TotalDays / 365.25;
        Assert.InRange(leafDays, 89, 91);
        Assert.InRange(caYears, 9.9, 10.1);

        using X509Certificate2 authority = CertificateLoader.LoadSingleCertificate(material.AuthorityCertificatePem);
        using X509Certificate2 server = CertificateLoader.LoadSingleCertificate(material.ServerCertificatePem);
        Assert.True(CertificateInspection.IsIssuedBy(server, authority));
        Assert.True(CertificateInspection.HasServerAuthenticationEku(server));

        using X509Certificate2 withKey = CertificateLoader.LoadCertificateWithPrivateKey(
            material.ServerCertificatePem,
            material.ServerPrivateKeyPem);
        Assert.True(withKey.HasPrivateKey);
    }

    [Fact]
    public void Generator_RejectsInvalidIpAndHostname()
    {
        CertificateException ipError = Assert.Throws<CertificateException>(() =>
            CertificateGenerator.Generate(new CertificateGenerationOptions
            {
                IpAddresses = ["not-an-ip"],
            }));
        Assert.Equal(CertificateError.InvalidRequest, ipError.Error);

        CertificateException hostError = Assert.Throws<CertificateException>(() =>
            CertificateGenerator.Generate(new CertificateGenerationOptions
            {
                HostNames = ["bad host"],
            }));
        Assert.Equal(CertificateError.InvalidRequest, hostError.Error);
    }

    [Fact]
    public void Pfx_RoundTripsAndWrongPasswordDoesNotLeakSecret()
    {
        CertificateMaterial material = CertificateGenerator.Generate();
        byte[] pfx = CertificateLoader.ExportServerPfx(material, PfxPassword);

        IReadOnlyList<X509Certificate2> certificates = CertificateLoader.LoadPfx(pfx, PfxPassword);
        Assert.True(certificates.Count >= 2);
        Assert.Contains(certificates, certificate => certificate.HasPrivateKey);
        Assert.Contains(certificates, CertificateInspection.IsCertificateAuthority);

        CertificateException wrong = Assert.Throws<CertificateException>(() =>
            CertificateLoader.LoadPfx(pfx, "wrong-password-value"));
        Assert.Equal(CertificateError.WrongPassword, wrong.Error);
        Assert.DoesNotContain("wrong-password-value", wrong.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(PfxPassword, wrong.Message, StringComparison.Ordinal);

        CertificateException missing = Assert.Throws<CertificateException>(() =>
            CertificateLoader.LoadPfx(pfx, null));
        Assert.Equal(CertificateError.WrongPassword, missing.Error);
    }

    [Fact]
    public void PemImport_ValidatesKeyMatchAndIssuer()
    {
        CertificateMaterial first = CertificateGenerator.Generate();
        CertificateMaterial second = CertificateGenerator.Generate();

        CertificateException mismatch = Assert.Throws<CertificateException>(() =>
            CertificateLoader.LoadCertificateWithPrivateKey(
                first.ServerCertificatePem,
                second.ServerPrivateKeyPem));
        Assert.Equal(CertificateError.KeyMismatch, mismatch.Error);

        using X509Certificate2 authorityFirst = CertificateLoader.LoadSingleCertificate(first.AuthorityCertificatePem);
        using X509Certificate2 authoritySecond = CertificateLoader.LoadSingleCertificate(second.AuthorityCertificatePem);
        using X509Certificate2 leafFirst = CertificateLoader.LoadSingleCertificate(first.ServerCertificatePem);
        Assert.True(CertificateInspection.IsIssuedBy(leafFirst, authorityFirst));
        Assert.False(CertificateInspection.IsIssuedBy(leafFirst, authoritySecond));
        Assert.False(CertificateLoader.PrivateKeyMatchesCertificate(leafFirst, second.ServerPrivateKeyPem));
    }

    [Fact]
    public async Task ClientStore_ImportPemTracksReplacementAndExports()
    {
        using var temp = new TempDirectory();
        var store = new ClientCertificateStore(temp.Path);
        CertificateMaterial first = CertificateGenerator.Generate();
        CertificateMaterial second = CertificateGenerator.Generate();

        TrustImportResult firstResult = await store.ImportAsync(
            System.Text.Encoding.UTF8.GetBytes(first.AuthorityCertificatePem),
            "ca-first.crt",
            password: null);
        Assert.False(firstResult.Replaced);
        Assert.Null(firstResult.PreviousAuthorityFingerprint);
        Assert.Equal(first.Status.Authority.Sha256Fingerprint, firstResult.Authority.Sha256Fingerprint);

        ClientCertificateState state = store.GetState();
        Assert.NotNull(state.TrustedAuthority);
        Assert.Equal(first.Status.Authority.Sha256Fingerprint, state.TrustedAuthority!.Sha256Fingerprint);
        Assert.Equal("ca-first.crt", state.TrustedSource);
        Assert.NotNull(state.TrustedAtUtc);

        TrustImportResult secondResult = await store.ImportAsync(
            System.Text.Encoding.UTF8.GetBytes(second.AuthorityCertificatePem),
            "ca-second.crt",
            password: null);
        Assert.True(secondResult.Replaced);
        Assert.Equal(first.Status.Authority.Sha256Fingerprint, secondResult.PreviousAuthorityFingerprint);

        TrustImportResult sameAgain = await store.ImportAsync(
            System.Text.Encoding.UTF8.GetBytes(second.AuthorityCertificatePem),
            "ca-second.crt",
            password: null);
        Assert.False(sameAgain.Replaced);
        Assert.Equal(second.Status.Authority.Sha256Fingerprint, sameAgain.PreviousAuthorityFingerprint);

        TrustedCertificateExport export = await store.ExportAuthorityAsync();
        Assert.Equal("trusted", export.Source);
        Assert.True(File.Exists(export.Path));
        Assert.Equal(second.Status.Authority.Sha256Fingerprint, export.Fingerprint);
        Assert.Contains("BEGIN CERTIFICATE", File.ReadAllText(export.Path), StringComparison.Ordinal);

        CertificateException leafOnly = await Assert.ThrowsAsync<CertificateException>(() =>
            store.ImportAsync(
                System.Text.Encoding.UTF8.GetBytes(first.ServerCertificatePem),
                "leaf.pem",
                password: null));
        Assert.Equal(CertificateError.NoCertificateAuthority, leafOnly.Error);
    }

    [Fact]
    public async Task ClientStore_ImportPfxRequiresCorrectPasswordAndDoesNotSavePrivateKey()
    {
        using var temp = new TempDirectory();
        var store = new ClientCertificateStore(temp.Path);
        CertificateMaterial material = CertificateGenerator.Generate();
        byte[] pfx = CertificateLoader.ExportServerPfx(material, PfxPassword);

        CertificateException wrong = await Assert.ThrowsAsync<CertificateException>(() =>
            store.ImportAsync(pfx, "server.pfx", "bad-password-123"));
        Assert.Equal(CertificateError.WrongPassword, wrong.Error);
        Assert.DoesNotContain("bad-password-123", wrong.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(PfxPassword, wrong.Message, StringComparison.Ordinal);

        TrustImportResult result = await store.ImportAsync(pfx, "server.pfx", PfxPassword);
        Assert.Equal(material.Status.Authority.Sha256Fingerprint, result.Authority.Sha256Fingerprint);
        Assert.Equal(material.Status.Server.Sha256Fingerprint, result.LeafFingerprint);

        string storeText = string.Join(
            "\n",
            Directory.GetFiles(store.StoreDirectory, "*", SearchOption.AllDirectories)
                .Select(File.ReadAllText));
        Assert.DoesNotContain("PRIVATE KEY", storeText, StringComparison.Ordinal);
        Assert.DoesNotContain(PfxPassword, storeText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClientStore_RejectsExpiredAuthorityCertificate()
    {
        using var temp = new TempDirectory();
        var store = new ClientCertificateStore(temp.Path);
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=Expired Test CA,O=NyanDesk",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(true, true, 0, true));
        using X509Certificate2 expired = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddYears(-2),
            DateTimeOffset.UtcNow.AddDays(-1));
        string pem = expired.ExportCertificatePem();

        CertificateException error = await Assert.ThrowsAsync<CertificateException>(() =>
            store.ImportAsync(System.Text.Encoding.UTF8.GetBytes(pem), "expired.crt", null));
        Assert.Equal(CertificateError.CertificateExpired, error.Error);
    }

    [Fact]
    public async Task ClientStore_GenerateWritesRestrictedFilesAndExportsGeneratedCa()
    {
        using var temp = new TempDirectory();
        var store = new ClientCertificateStore(temp.Path);

        CertificateException exportMissing = await Assert.ThrowsAsync<CertificateException>(() =>
            store.ExportAuthorityAsync());
        Assert.Equal(CertificateError.NotFound, exportMissing.Error);

        ClientCertificateState state = await store.GenerateAsync(new CertificateGenerationOptions
        {
            HostNames = ["local.test"],
        });
        Assert.Null(state.TrustedAuthority);
        Assert.NotNull(state.GeneratedBundle);
        Assert.Contains("local.test", state.GeneratedBundle!.Server.DnsNames);

        string generated = store.GeneratedDirectory;
        Assert.True(File.Exists(Path.Combine(generated, "ca.crt")));
        Assert.True(File.Exists(Path.Combine(generated, "server.crt")));
        string keyPath = Path.Combine(generated, "server.key");
        Assert.True(File.Exists(keyPath));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(keyPath));
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(generated));
        }

        TrustedCertificateExport export = await store.ExportAuthorityAsync();
        Assert.Equal("generated", export.Source);
        Assert.True(File.Exists(export.Path));
    }

    [Fact]
    public async Task ServerStore_GenerateRefusesOverwriteAndRotateArchivesOldFiles()
    {
        using var temp = new TempDirectory();
        var store = new ServerCertificateStore(temp.Path);
        Assert.Null(store.TryGetStatus());

        ServerCertificateOperationResult generated = await store.GenerateAsync(new CertificateGenerationOptions
        {
            HostNames = ["desk.internal"],
        });
        Assert.False(generated.Rotated);
        Assert.True(File.Exists(generated.AuthorityCertificatePath));
        Assert.True(File.Exists(generated.ServerCertificatePath));
        Assert.True(File.Exists(generated.ServerPrivateKeyPath));
        Assert.Equal("/api/v1/certificate/ca", generated.AuthorityDownloadPath);
        Assert.Contains("desk.internal", generated.Status.Server.DnsNames);
        Assert.DoesNotContain("PRIVATE KEY", generated.ToString(), StringComparison.Ordinal);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(generated.ServerPrivateKeyPath));
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(store.CertificateDirectory));
        }

        CertificateException exists = await Assert.ThrowsAsync<CertificateException>(() =>
            store.GenerateAsync(new CertificateGenerationOptions()));
        Assert.Equal(CertificateError.AlreadyExists, exists.Error);

        ServerCertificateOperationResult rotated = await store.GenerateAsync(new CertificateGenerationOptions
        {
            HostNames = ["desk.internal"],
            Rotate = true,
        });
        Assert.True(rotated.Rotated);
        Assert.Equal(generated.Status.Authority.Sha256Fingerprint, rotated.PreviousAuthorityFingerprint);
        Assert.NotEqual(
            generated.Status.Authority.Sha256Fingerprint,
            rotated.Status.Authority.Sha256Fingerprint);
        Assert.True(Directory.Exists(store.ArchiveDirectory));
        string[] archived = Directory.GetDirectories(store.ArchiveDirectory);
        Assert.Single(archived);
        Assert.True(File.Exists(Path.Combine(archived[0], "ca.crt")));
        Assert.True(File.Exists(Path.Combine(archived[0], "server.key")));

        using ServerTlsCertificate tls = store.LoadTlsCertificate();
        Assert.True(tls.ServerCertificate.HasPrivateKey);
        Assert.True(CertificateInspection.IsIssuedBy(tls.ServerCertificate, tls.AuthorityCertificate));
        Assert.Equal(rotated.Status.Server.Sha256Fingerprint, tls.Status.Server.Sha256Fingerprint);

        string exportedPath = Path.Combine(temp.Path, "copy", "ca.crt");
        string written = await store.ExportAuthorityAsync(exportedPath);
        Assert.Equal(Path.GetFullPath(exportedPath), written);
        Assert.Contains("BEGIN CERTIFICATE", await File.ReadAllTextAsync(written), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServerStore_ImportValidatesPemAndPfxBundles()
    {
        using var temp = new TempDirectory();
        CertificateMaterial material = CertificateGenerator.Generate();
        CertificateMaterial other = CertificateGenerator.Generate();

        var pemStore = new ServerCertificateStore(Path.Combine(temp.Path, "pem"));
        ServerCertificateOperationResult pemResult = await pemStore.ImportAsync(
            new ServerCertificateImportRequest(
                material.AuthorityCertificatePem,
                material.ServerCertificatePem,
                material.ServerPrivateKeyPem));
        Assert.Equal(material.Status.Authority.Sha256Fingerprint, pemResult.Status.Authority.Sha256Fingerprint);
        Assert.Equal(material.Status.Server.Sha256Fingerprint, pemResult.Status.Server.Sha256Fingerprint);
        using (ServerTlsCertificate tls = pemStore.LoadTlsCertificate())
        {
            Assert.True(tls.ServerCertificate.HasPrivateKey);
        }

        CertificateException caOnly = await Assert.ThrowsAsync<CertificateException>(() =>
            pemStore.ImportAsync(new ServerCertificateImportRequest(
                AuthorityCertificatePem: material.AuthorityCertificatePem)));
        Assert.Equal(CertificateError.InvalidRequest, caOnly.Error);

        CertificateException wrongCa = await Assert.ThrowsAsync<CertificateException>(() =>
            pemStore.ImportAsync(new ServerCertificateImportRequest(
                material.AuthorityCertificatePem,
                other.ServerCertificatePem,
                other.ServerPrivateKeyPem)));
        Assert.Equal(CertificateError.LeafNotIssuedByAuthority, wrongCa.Error);

        CertificateException mismatch = await Assert.ThrowsAsync<CertificateException>(() =>
            pemStore.ImportAsync(new ServerCertificateImportRequest(
                material.AuthorityCertificatePem,
                material.ServerCertificatePem,
                other.ServerPrivateKeyPem)));
        Assert.Equal(CertificateError.KeyMismatch, mismatch.Error);

        var pfxStore = new ServerCertificateStore(Path.Combine(temp.Path, "pfx"));
        byte[] pfx = CertificateLoader.ExportServerPfx(material, PfxPassword);
        ServerCertificateOperationResult pfxResult = await pfxStore.ImportAsync(
            new ServerCertificateImportRequest(Pfx: pfx, PfxPassword: PfxPassword));
        Assert.Equal(material.Status.Authority.Sha256Fingerprint, pfxResult.Status.Authority.Sha256Fingerprint);
        Assert.Equal(material.Status.Server.Sha256Fingerprint, pfxResult.Status.Server.Sha256Fingerprint);

        CertificateException wrongPassword = await Assert.ThrowsAsync<CertificateException>(() =>
            pfxStore.ImportAsync(new ServerCertificateImportRequest(Pfx: pfx, PfxPassword: "bad-secret-999")));
        Assert.Equal(CertificateError.WrongPassword, wrongPassword.Error);
        Assert.DoesNotContain("bad-secret-999", wrongPassword.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(PfxPassword, wrongPassword.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TlsTrust_AcceptsImportedCaAndExplainsRotation()
    {
        CertificateMaterial first = CertificateGenerator.Generate();
        CertificateMaterial second = CertificateGenerator.Generate();
        using X509Certificate2 caFirst = CertificateLoader.LoadSingleCertificate(first.AuthorityCertificatePem);
        using X509Certificate2 caSecond = CertificateLoader.LoadSingleCertificate(second.AuthorityCertificatePem);
        using X509Certificate2 leafFirst = CertificateLoader.LoadSingleCertificate(first.ServerCertificatePem);
        using X509Certificate2 leafSecond = CertificateLoader.LoadSingleCertificate(second.ServerCertificatePem);

        using var trust = new TlsTrustContext(caFirst);
        Assert.True(trust.Validate(
            leafFirst,
            null,
            SslPolicyErrors.RemoteCertificateChainErrors,
            "127.0.0.1"));
        Assert.Null(trust.LastFailureReason);
        Assert.NotNull(trust.LastPresentedCertificate);
        Assert.Equal(first.Status.Server.Sha256Fingerprint, trust.LastPresentedCertificate!.Sha256Fingerprint);

        Assert.False(trust.Validate(
            leafSecond,
            null,
            SslPolicyErrors.RemoteCertificateChainErrors,
            "127.0.0.1"));
        Assert.NotNull(trust.LastFailureReason);
        Assert.Contains("不受信任", trust.LastFailureReason, StringComparison.Ordinal);
        Assert.Contains("轮换", trust.LastFailureReason, StringComparison.Ordinal);
        Assert.Contains(second.Status.Server.Sha256Fingerprint[..16], trust.LastFailureReason, StringComparison.Ordinal);
        Assert.Contains(first.Status.Authority.Sha256Fingerprint[..16], trust.LastFailureReason, StringComparison.Ordinal);

        using var trustSecond = new TlsTrustContext(caSecond);
        Assert.True(trustSecond.Validate(
            leafSecond,
            null,
            SslPolicyErrors.RemoteCertificateChainErrors,
            "127.0.0.1"));
    }

    [Fact]
    public void TlsTrust_RejectsMissingCaNameMismatchAndUncoversSystemTrust()
    {
        CertificateMaterial material = CertificateGenerator.Generate();
        using X509Certificate2 ca = CertificateLoader.LoadSingleCertificate(material.AuthorityCertificatePem);
        using X509Certificate2 leaf = CertificateLoader.LoadSingleCertificate(material.ServerCertificatePem);

        using var empty = new TlsTrustContext(null);
        Assert.False(empty.Validate(leaf, null, SslPolicyErrors.RemoteCertificateChainErrors, "127.0.0.1"));
        Assert.Contains("尚未导入", empty.LastFailureReason, StringComparison.Ordinal);

        // System-trusted certificates remain accepted when the platform reports no errors.
        Assert.True(empty.Validate(leaf, null, SslPolicyErrors.None, "127.0.0.1"));

        using var trust = new TlsTrustContext(ca);
        Assert.False(trust.Validate(leaf, null, SslPolicyErrors.RemoteCertificateNameMismatch, "desk.example.com"));
        Assert.Contains("不匹配", trust.LastFailureReason, StringComparison.Ordinal);

        Assert.True(TlsTrustContext.CertificateHostnameMatches(leaf, "127.0.0.1"));
        Assert.True(TlsTrustContext.CertificateHostnameMatches(leaf, "localhost"));
        Assert.True(TlsTrustContext.CertificateHostnameMatches(leaf, Environment.MachineName));
        Assert.False(TlsTrustContext.CertificateHostnameMatches(leaf, "example.com"));
    }

    [Fact]
    public async Task SystemTrustInstaller_LinuxReturnsActionableGuidanceWithoutPrivileges()
    {
        if (!OperatingSystem.IsLinux() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var temp = new TempDirectory();
        CertificateMaterial material = CertificateGenerator.Generate();
        string exportPath = Path.Combine(temp.Path, "nyandesk-ca.crt");
        await File.WriteAllTextAsync(exportPath, material.AuthorityCertificatePem);

        SystemTrustResult result = await SystemTrustInstaller.InstallAsync(
            material.AuthorityCertificatePem,
            material.Status.Authority.Sha256Fingerprint,
            exportPath);

        Assert.False(result.Installed);
        Assert.True(result.RequiresElevation);
        Assert.Equal("linux", result.Platform);
        Assert.NotEmpty(result.Commands);
        Assert.Contains(
            result.Commands,
            command => command.Contains("update-ca-certificates", StringComparison.Ordinal));
        Assert.Contains(
            result.Commands,
            command => command.Contains(exportPath, StringComparison.Ordinal));
        Assert.Contains("管理员权限", result.Message, StringComparison.Ordinal);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "nyandesk-cert-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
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
}
