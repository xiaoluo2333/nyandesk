using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NyanDesk.Core.Certificates;

namespace NyanDesk.Core.Tests;

public sealed class PublicCertificateTests
{
    private const string PfxPassword = "Public-Cert-Pass-2026!";

    [Fact]
    public async Task PublicImport_AcceptsCompleteIpChain_AndStoresRestrictedKey()
    {
        TestChain chain = CreateChain(["desk.example.com"], ["203.0.113.10"]);
        string fullChain = chain.LeafPem + chain.IntermediatePem + chain.RootPem;
        var request = new PublicCertificateImportRequest(
            ServerCertificateKind.PublicIp,
            "203.0.113.10",
            ChainPem: fullChain,
            PrivateKeyPem: chain.LeafKeyPem);

        PublicCertificateMaterial material = PublicCertificateValidator.Validate(request);
        Assert.Contains("203.0.113.10", material.Server.IpAddresses);
        Assert.Contains("desk.example.com", material.Server.DnsNames);
        Assert.True(material.Chain.Count >= 1);
        Assert.False(material.RootTrustedByOs);
        Assert.Equal(ServerCertificateKind.PublicIp, material.Kind);
        Assert.DoesNotContain("PRIVATE KEY", material.FullChainPem, StringComparison.Ordinal);
        Assert.Contains("BEGIN PRIVATE KEY", material.PrivateKeyPem, StringComparison.Ordinal);

        using var temp = new TempDirectory();
        var store = new ServerCertificateStore(temp.Path);
        await store.WritePublicCertificateAsync(material);
        Assert.True(store.HasPublicCertificate);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(store.PublicKeyPath));
        }

        using ServerTlsCertificate tls = store.LoadPublicTlsCertificate();
        Assert.Equal(material.Server.Sha256Fingerprint, tls.Status.Server.Sha256Fingerprint);
        Assert.True(tls.ServerCertificate.HasPrivateKey);
        Assert.NotEmpty(tls.ChainCertificates);
        Assert.False(tls.RootTrustedByOs);
    }

    [Fact]
    public void PublicImport_RejectsSanMismatchWithActionableMessage()
    {
        TestChain chain = CreateChain(["a.example.com"], []);
        string fullChain = chain.LeafPem + chain.IntermediatePem + chain.RootPem;

        CertificateException ipMismatch = Assert.Throws<CertificateException>(() =>
            PublicCertificateValidator.Validate(new PublicCertificateImportRequest(
                ServerCertificateKind.PublicIp,
                "1.2.3.4",
                ChainPem: fullChain,
                PrivateKeyPem: chain.LeafKeyPem)));
        Assert.Equal(CertificateError.HostMismatch, ipMismatch.Error);
        Assert.Equal("证书只覆盖 a.example.com，当前用 1.2.3.4 访问", ipMismatch.Message);

        CertificateException domainMismatch = Assert.Throws<CertificateException>(() =>
            PublicCertificateValidator.Validate(new PublicCertificateImportRequest(
                ServerCertificateKind.PublicDomain,
                "b.example.com",
                ChainPem: fullChain,
                PrivateKeyPem: chain.LeafKeyPem)));
        Assert.Equal(CertificateError.HostMismatch, domainMismatch.Error);
        Assert.Equal("证书只覆盖 a.example.com，当前用 b.example.com 访问", domainMismatch.Message);

        CertificateException ipModeWithDomainHost = Assert.Throws<CertificateException>(() =>
            PublicCertificateValidator.Validate(new PublicCertificateImportRequest(
                ServerCertificateKind.PublicIp,
                "a.example.com",
                ChainPem: fullChain,
                PrivateKeyPem: chain.LeafKeyPem)));
        Assert.Equal(CertificateError.HostMismatch, ipModeWithDomainHost.Error);
        Assert.Contains("IP 版证书需通过 IP 地址访问", ipModeWithDomainHost.Message, StringComparison.Ordinal);

        CertificateException domainModeWithIpHost = Assert.Throws<CertificateException>(() =>
            PublicCertificateValidator.Validate(new PublicCertificateImportRequest(
                ServerCertificateKind.PublicDomain,
                "1.2.3.4",
                ChainPem: fullChain,
                PrivateKeyPem: chain.LeafKeyPem)));
        Assert.Equal(CertificateError.HostMismatch, domainModeWithIpHost.Error);
        Assert.Contains("域名版证书需通过域名访问", domainModeWithIpHost.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PublicImport_MatchesWildcardDomainSan()
    {
        TestChain chain = CreateChain(["*.example.com"], []);
        PublicCertificateMaterial material = PublicCertificateValidator.Validate(
            new PublicCertificateImportRequest(
                ServerCertificateKind.PublicDomain,
                "desk.example.com",
                ChainPem: chain.LeafPem + chain.IntermediatePem + chain.RootPem,
                PrivateKeyPem: chain.LeafKeyPem));
        Assert.Contains("*.example.com", material.Server.DnsNames);
    }

    [Fact]
    public void PublicImport_RejectsKeyMismatchAndIncompleteChain()
    {
        TestChain first = CreateChain(["desk.example.com"], ["203.0.113.10"]);
        TestChain second = CreateChain(["desk.example.com"], ["203.0.113.10"]);
        string fullChain = first.LeafPem + first.IntermediatePem + first.RootPem;

        CertificateException keyMismatch = Assert.Throws<CertificateException>(() =>
            PublicCertificateValidator.Validate(new PublicCertificateImportRequest(
                ServerCertificateKind.PublicIp,
                "203.0.113.10",
                ChainPem: fullChain,
                PrivateKeyPem: second.LeafKeyPem)));
        Assert.Equal(CertificateError.KeyMismatch, keyMismatch.Error);
        Assert.Contains("私钥与证书不匹配", keyMismatch.Message, StringComparison.Ordinal);

        CertificateException leafOnly = Assert.Throws<CertificateException>(() =>
            PublicCertificateValidator.Validate(new PublicCertificateImportRequest(
                ServerCertificateKind.PublicIp,
                "203.0.113.10",
                ChainPem: first.LeafPem,
                PrivateKeyPem: first.LeafKeyPem)));
        Assert.Equal(CertificateError.ChainIncomplete, leafOnly.Error);
        Assert.Contains("证书链不完整", leafOnly.Message, StringComparison.Ordinal);

        CertificateException missingIntermediate = Assert.Throws<CertificateException>(() =>
            PublicCertificateValidator.Validate(new PublicCertificateImportRequest(
                ServerCertificateKind.PublicIp,
                "203.0.113.10",
                ChainPem: first.LeafPem + first.RootPem,
                PrivateKeyPem: first.LeafKeyPem)));
        Assert.Equal(CertificateError.ChainIncomplete, missingIntermediate.Error);
        Assert.Contains("证书链不完整", missingIntermediate.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PublicImport_AcceptsPfxAndRejectsWrongPassword()
    {
        TestChain chain = CreateChain(["desk.example.com"], []);
        using X509Certificate2 root = CertificateLoader.LoadSingleCertificate(chain.RootPem);
        using X509Certificate2 intermediate = CertificateLoader.LoadSingleCertificate(chain.IntermediatePem);
        using X509Certificate2 leaf = CertificateLoader.LoadCertificateWithPrivateKey(
            chain.LeafPem,
            chain.LeafKeyPem);
        var collection = new X509Certificate2Collection { leaf, intermediate, root };
        byte[] pfx = collection.Export(X509ContentType.Pkcs12, PfxPassword)!;

        PublicCertificateMaterial material = PublicCertificateValidator.Validate(
            new PublicCertificateImportRequest(
                ServerCertificateKind.PublicDomain,
                "desk.example.com",
                Pfx: pfx,
                PfxPassword: PfxPassword));
        Assert.Contains("desk.example.com", material.Server.DnsNames);
        Assert.True(material.Chain.Count >= 1);

        CertificateException wrongPassword = Assert.Throws<CertificateException>(() =>
            PublicCertificateValidator.Validate(new PublicCertificateImportRequest(
                ServerCertificateKind.PublicDomain,
                "desk.example.com",
                Pfx: pfx,
                PfxPassword: "wrong-password-xyz")));
        Assert.Equal(CertificateError.WrongPassword, wrongPassword.Error);
        Assert.DoesNotContain("wrong-password-xyz", wrongPassword.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(PfxPassword, wrongPassword.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PublicImport_RejectsExpiredLeaf()
    {
        TestChain chain = CreateChain(
            ["desk.example.com"],
            ["203.0.113.10"],
            notBefore: DateTimeOffset.UtcNow.AddDays(-30),
            notAfter: DateTimeOffset.UtcNow.AddDays(-1));
        CertificateException expired = Assert.Throws<CertificateException>(() =>
            PublicCertificateValidator.Validate(new PublicCertificateImportRequest(
                ServerCertificateKind.PublicIp,
                "203.0.113.10",
                ChainPem: chain.LeafPem + chain.IntermediatePem + chain.RootPem,
                PrivateKeyPem: chain.LeafKeyPem)));
        Assert.Equal(CertificateError.CertificateExpired, expired.Error);
    }

    private static TestChain CreateChain(
        IReadOnlyList<string> dnsNames,
        IReadOnlyList<string> ipAddresses,
        DateTimeOffset? notBefore = null,
        DateTimeOffset? notAfter = null)
    {
        DateTimeOffset start = DateTimeOffset.UtcNow.AddDays(-60);
        DateTimeOffset rootEnd = DateTimeOffset.UtcNow.AddYears(5);
        DateTimeOffset leafStart = notBefore ?? DateTimeOffset.UtcNow.AddMinutes(-5);
        DateTimeOffset leafEnd = notAfter ?? DateTimeOffset.UtcNow.AddDays(60);

        using RSA rootKey = RSA.Create(2048);
        var rootRequest = new CertificateRequest(
            "CN=Public Test Root,O=NyanDesk Test",
            rootKey,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        rootRequest.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(true, true, 1, true));
        rootRequest.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature,
                true));
        rootRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(rootRequest.PublicKey, false));
        using X509Certificate2 root = rootRequest.CreateSelfSigned(start, rootEnd);

        using RSA intermediateKey = RSA.Create(2048);
        var intermediateRequest = new CertificateRequest(
            "CN=Public Test Intermediate,O=NyanDesk Test",
            intermediateKey,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        intermediateRequest.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(true, true, 0, true));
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
        using X509Certificate2 leafPublic = leafRequest.Create(intermediate, leafStart, leafEnd, CreateSerial());

        return new TestChain(
            root.ExportCertificatePem() + "\n",
            intermediatePublic.ExportCertificatePem() + "\n",
            leafPublic.ExportCertificatePem() + "\n",
            leafKey.ExportPkcs8PrivateKeyPem());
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

    private sealed record TestChain(
        string RootPem,
        string IntermediatePem,
        string LeafPem,
        string LeafKeyPem);

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "nyandesk-public-cert-tests",
                Guid.NewGuid().ToString("N"));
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
