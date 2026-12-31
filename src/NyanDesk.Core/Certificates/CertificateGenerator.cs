using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace NyanDesk.Core.Certificates;

/// <summary>
/// Generates a self-signed local CA and a server leaf certificate with SAN entries
/// covering loopback, local interface addresses and configured hostnames.
/// </summary>
public static class CertificateGenerator
{
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";

    /// <summary>Generates fresh CA and server certificate material.</summary>
    public static CertificateMaterial Generate(CertificateGenerationOptions? options = null)
    {
        options ??= new CertificateGenerationOptions();
        if (options.LeafValidityDays is < 1 or > 3650)
        {
            throw new CertificateException(CertificateError.InvalidRequest, "服务器证书有效期必须在 1–3650 天之间。");
        }

        if (options.AuthorityValidityYears is < 1 or > 30)
        {
            throw new CertificateException(CertificateError.InvalidRequest, "CA 有效期必须在 1–30 年之间。");
        }

        SanSet san = BuildSubjectAlternativeNames(options);
        if (san.DnsNames.Count == 0 && san.IpAddresses.Count == 0)
        {
            throw new CertificateException(CertificateError.InvalidRequest, "服务器证书至少需要一个 SAN 主机名或 IP。");
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset notBefore = now.AddMinutes(-5);
        DateTimeOffset caNotAfter = now.AddYears(options.AuthorityValidityYears);
        DateTimeOffset leafNotAfter = now.AddDays(options.LeafValidityDays);

        using RSA caKey = RSA.Create(3072);
        string caSuffix = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
        var caRequest = new CertificateRequest(
            BuildDistinguishedName($"NyanDesk Local CA {caSuffix}"),
            caKey,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        caRequest.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: true, pathLengthConstraint: 0, critical: true));
        caRequest.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature,
                critical: true));
        caRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(caRequest.PublicKey, critical: false));

        using X509Certificate2 caCertificate = caRequest.CreateSelfSigned(notBefore, caNotAfter);

        string primaryName = san.DnsNames.FirstOrDefault() ?? san.IpAddresses[0].ToString();
        using RSA leafKey = RSA.Create(2048);
        var leafRequest = new CertificateRequest(
            BuildDistinguishedName(primaryName),
            leafKey,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        leafRequest.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(certificateAuthority: false, hasPathLengthConstraint: false, pathLengthConstraint: 0, critical: true));
        leafRequest.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                critical: true));
        leafRequest.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(ServerAuthOid) }, critical: false));
        leafRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(leafRequest.PublicKey, critical: false));

        var sanBuilder = new SubjectAlternativeNameBuilder();
        foreach (string dnsName in san.DnsNames)
        {
            sanBuilder.AddDnsName(dnsName);
        }

        foreach (IPAddress address in san.IpAddresses)
        {
            sanBuilder.AddIpAddress(address);
        }

        leafRequest.CertificateExtensions.Add(sanBuilder.Build());

        byte[] serial = CreateSerialNumber();
        using X509Certificate2 leafPublic = leafRequest.Create(caCertificate, notBefore, leafNotAfter, serial);
        using X509Certificate2 leafCertificate = leafPublic.CopyWithPrivateKey(leafKey);

        string caPem = caCertificate.ExportCertificatePem();
        string leafPem = leafCertificate.ExportCertificatePem();
        var status = new CertificateStatusInfo(
            CertificateInspection.Describe(caCertificate),
            CertificateInspection.Describe(leafCertificate));

        return new CertificateMaterial(
            caPem,
            caKey.ExportPkcs8PrivateKeyPem(),
            leafPem,
            leafKey.ExportPkcs8PrivateKeyPem(),
            status);
    }

    private static SanSet BuildSubjectAlternativeNames(CertificateGenerationOptions options)
    {
        var dns = new List<string>();
        var dnsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ips = new List<IPAddress>();
        var ipSeen = new HashSet<string>(StringComparer.Ordinal);

        void AddDns(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            string trimmed = value.Trim();
            if (IPAddress.TryParse(trimmed, out IPAddress? parsed))
            {
                AddIp(parsed);
                return;
            }

            if (trimmed.Length > 253 || trimmed.Any(char.IsWhiteSpace))
            {
                throw new CertificateException(CertificateError.InvalidRequest, $"主机名无效：{trimmed}");
            }

            if (dnsSeen.Add(trimmed))
            {
                dns.Add(trimmed);
            }
        }

        void AddIp(IPAddress address)
        {
            string key = address.ToString();
            if (ipSeen.Add(key))
            {
                ips.Add(address);
            }
        }

        foreach (string hostName in options.HostNames)
        {
            AddDns(hostName);
        }

        foreach (string ip in options.IpAddresses)
        {
            if (!IPAddress.TryParse(ip.Trim(), out IPAddress? parsed))
            {
                throw new CertificateException(CertificateError.InvalidRequest, $"IP 地址无效：{ip}");
            }

            AddIp(parsed);
        }

        if (options.IncludeLocalAddresses)
        {
            AddDns("localhost");
            AddDns(Environment.MachineName);
            AddIp(IPAddress.Loopback);
            AddIp(IPAddress.IPv6Loopback);
            foreach (IPAddress address in EnumerateLocalAddresses())
            {
                AddIp(address);
            }
        }

        return new SanSet(dns, ips);
    }

    private static IEnumerable<IPAddress> EnumerateLocalAddresses()
    {
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            yield break;
        }

        foreach (NetworkInterface networkInterface in interfaces)
        {
            if (networkInterface.OperationalStatus != OperationalStatus.Up &&
                networkInterface.OperationalStatus != OperationalStatus.Unknown)
            {
                continue;
            }

            UnicastIPAddressInformationCollection addresses;
            try
            {
                addresses = networkInterface.GetIPProperties().UnicastAddresses;
            }
            catch (NetworkInformationException)
            {
                continue;
            }

            foreach (UnicastIPAddressInformation address in addresses)
            {
                if (address.Address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
                {
                    yield return address.Address;
                }
            }
        }
    }

    private static X500DistinguishedName BuildDistinguishedName(string commonName)
    {
        string escaped = commonName
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("+", "\\+", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("<", "\\<", StringComparison.Ordinal)
            .Replace(">", "\\>", StringComparison.Ordinal)
            .Replace(";", "\\;", StringComparison.Ordinal);
        return new X500DistinguishedName($"CN={escaped},O=NyanDesk");
    }

    private static byte[] CreateSerialNumber()
    {
        byte[] serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        if (serial[0] == 0)
        {
            serial[0] = 0x01;
        }

        return serial;
    }

    private sealed record SanSet(List<string> DnsNames, List<IPAddress> IpAddresses);
}
