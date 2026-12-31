using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace NyanDesk.Core.Certificates;

/// <summary>Public certificate inspection helpers shared by the server and client.</summary>
public static class CertificateInspection
{
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";

    /// <summary>Lowercase hexadecimal SHA-256 fingerprint of the DER-encoded certificate.</summary>
    public static string GetFingerprint(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return Convert.ToHexStringLower(SHA256.HashData(certificate.RawData));
    }

    /// <summary>Formats a lowercase hexadecimal fingerprint as uppercase colon-separated pairs.</summary>
    public static string FormatFingerprint(string fingerprint)
    {
        ArgumentNullException.ThrowIfNull(fingerprint);
        string normalized = fingerprint.Trim().Replace(":", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        if (normalized.Length == 0)
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(normalized.Length + normalized.Length / 2);
        for (int i = 0; i < normalized.Length; i++)
        {
            if (i > 0 && i % 2 == 0)
            {
                builder.Append(':');
            }

            builder.Append(normalized[i]);
        }

        return builder.ToString();
    }

    /// <summary>Builds a sanitized description of a certificate.</summary>
    public static CertificateSubjectInfo Describe(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        IReadOnlyList<string> dnsNames = GetSubjectAlternativeNames(certificate, dns: true);
        IReadOnlyList<string> ipAddresses = GetSubjectAlternativeNames(certificate, dns: false);

        return new CertificateSubjectInfo(
            certificate.Subject,
            certificate.Issuer,
            certificate.SerialNumber,
            GetFingerprint(certificate),
            new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero),
            new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero),
            IsCertificateAuthority(certificate),
            dnsNames,
            ipAddresses,
            DescribeKeyAlgorithm(certificate));
    }

    /// <summary>Returns whether the certificate carries the CA basic constraint.</summary>
    public static bool IsCertificateAuthority(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        foreach (X509Extension extension in certificate.Extensions)
        {
            if (extension is X509BasicConstraintsExtension basic)
            {
                return basic.CertificateAuthority;
            }
        }

        return false;
    }

    /// <summary>Returns whether the certificate is a self-signed CA root.</summary>
    public static bool IsSelfSignedRootCa(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return IsCertificateAuthority(certificate) &&
            certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData);
    }

    /// <summary>Returns whether the certificate allows TLS server authentication.</summary>
    public static bool HasServerAuthenticationEku(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        foreach (X509Extension extension in certificate.Extensions)
        {
            if (extension is X509EnhancedKeyUsageExtension eku)
            {
                foreach (Oid oid in eku.EnhancedKeyUsages)
                {
                    if (string.Equals(oid.Value, ServerAuthOid, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        // Certificates without an EKU extension are unconstrained; accept them as server certs.
        return true;
    }

    /// <summary>Checks the certificate validity window against the provided time.</summary>
    public static CertificateError CheckValidity(X509Certificate2 certificate, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        DateTimeOffset current = now ?? DateTimeOffset.UtcNow;
        DateTimeOffset notBefore = new(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero);
        DateTimeOffset notAfter = new(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero);
        if (current < notBefore)
        {
            return CertificateError.CertificateNotYetValid;
        }

        if (current > notAfter)
        {
            return CertificateError.CertificateExpired;
        }

        return CertificateError.None;
    }

    /// <summary>Validates that <paramref name="leaf"/> chains to <paramref name="authority"/>.</summary>
    public static bool IsIssuedBy(X509Certificate2 leaf, X509Certificate2 authority)
    {
        ArgumentNullException.ThrowIfNull(leaf);
        ArgumentNullException.ThrowIfNull(authority);

        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
        chain.ChainPolicy.VerificationTime = leaf.NotBefore.ToUniversalTime() <= DateTime.UtcNow &&
            leaf.NotAfter.ToUniversalTime() >= DateTime.UtcNow
            ? DateTime.UtcNow
            : new DateTimeOffset(leaf.NotBefore.ToUniversalTime(), TimeSpan.Zero).UtcDateTime;
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(authority);
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(ServerAuthOid));

        return chain.Build(leaf) && chain.ChainElements.Count >= 2;
    }

    /// <summary>Extracts DNS names or IP addresses from the SAN extension.</summary>
    public static IReadOnlyList<string> GetSubjectAlternativeNames(X509Certificate2 certificate, bool dns)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        X509Extension? extension = certificate.Extensions["2.5.29.17"];
        if (extension is null)
        {
            return [];
        }

        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var reader = new AsnReader(extension.RawData, AsnEncodingRules.DER);
            AsnReader sequence = reader.ReadSequence();
            var dnsTag = new Asn1Tag(TagClass.ContextSpecific, 2);
            var ipTag = new Asn1Tag(TagClass.ContextSpecific, 7);
            while (sequence.HasData)
            {
                Asn1Tag tag = sequence.PeekTag();
                if (dns && tag.HasSameClassAndValue(dnsTag))
                {
                    string value = sequence.ReadCharacterString(UniversalTagNumber.IA5String, dnsTag);
                    if (seen.Add(value))
                    {
                        results.Add(value);
                    }
                }
                else if (!dns && tag.HasSameClassAndValue(ipTag))
                {
                    byte[] raw = sequence.ReadOctetString(ipTag);
                    string value = raw.Length switch
                    {
                        4 => new IPAddress(raw).ToString(),
                        16 => new IPAddress(raw).ToString(),
                        _ => string.Empty,
                    };
                    if (value.Length > 0 && seen.Add(value))
                    {
                        results.Add(value);
                    }
                }
                else
                {
                    sequence.ReadEncodedValue();
                }
            }
        }
        catch (AsnContentException)
        {
            return results;
        }

        return results;
    }

    private static string DescribeKeyAlgorithm(X509Certificate2 certificate)
    {
        using RSA? rsa = certificate.GetRSAPublicKey();
        if (rsa is not null)
        {
            return $"RSA-{rsa.KeySize}";
        }

        using ECDsa? ecdsa = certificate.GetECDsaPublicKey();
        if (ecdsa is not null)
        {
            return $"ECDSA-{ecdsa.KeySize}";
        }

        return certificate.PublicKey.Oid.FriendlyName ?? certificate.PublicKey.Oid.Value ?? "unknown";
    }
}
