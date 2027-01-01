using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace NyanDesk.Core.Certificates;

/// <summary>Parses PEM and PFX material without exposing private keys in errors.</summary>
public static class CertificateLoader
{
    /// <summary>Imports every CERTIFICATE block from PEM text.</summary>
    public static IReadOnlyList<X509Certificate2> LoadCertificatesFromPem(string pem)
    {
        if (string.IsNullOrWhiteSpace(pem) || !pem.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal))
        {
            throw new CertificateException(CertificateError.InvalidPem, "PEM 文件中没有证书。");
        }

        var collection = new X509Certificate2Collection();
        try
        {
            collection.ImportFromPem(pem);
        }
        catch (CryptographicException ex)
        {
            throw new CertificateException(CertificateError.InvalidPem, "PEM 证书解析失败。", ex);
        }

        if (collection.Count == 0)
        {
            throw new CertificateException(CertificateError.InvalidPem, "PEM 文件中没有证书。");
        }

        return [.. collection];
    }

    /// <summary>Loads a PEM certificate and key pair, validating that the key matches.</summary>
    public static X509Certificate2 LoadCertificateWithPrivateKey(string certificatePem, string privateKeyPem)
    {
        IReadOnlyList<X509Certificate2> certificates = LoadCertificatesFromPem(certificatePem);
        X509Certificate2 certificate = certificates[0];
        try
        {
            if (!PrivateKeyMatchesCertificate(certificate, privateKeyPem))
            {
                throw new CertificateException(CertificateError.KeyMismatch, "私钥与证书不匹配。");
            }

            using X509Certificate2 ephemeral = X509Certificate2.CreateFromPem(certificatePem, privateKeyPem);
            byte[] pfx = ephemeral.Export(X509ContentType.Pkcs12);
            return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.Exportable);
        }
        catch (CertificateException)
        {
            throw;
        }
        catch (CryptographicException ex)
        {
            throw new CertificateException(CertificateError.KeyMismatch, "私钥与证书不匹配或私钥格式无效。", ex);
        }
    }

    /// <summary>Loads all certificates from a PKCS#12/PFX blob using an optional password.</summary>
    public static IReadOnlyList<X509Certificate2> LoadPfx(byte[] pfx, string? password)
    {
        ArgumentNullException.ThrowIfNull(pfx);
        if (pfx.Length == 0)
        {
            throw new CertificateException(CertificateError.InvalidPfx, "PFX 文件为空。");
        }

        try
        {
            X509Certificate2Collection collection = X509CertificateLoader.LoadPkcs12Collection(
                pfx,
                password,
                X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
            if (collection.Count == 0)
            {
                throw new CertificateException(CertificateError.InvalidPfx, "PFX 文件中没有证书。");
            }

            return [.. collection];
        }
        catch (CertificateException)
        {
            throw;
        }
        catch (CryptographicException ex)
        {
            // Never include the password or exception message that might echo it.
            throw new CertificateException(CertificateError.WrongPassword, "PFX 口令错误或文件已损坏。", ex);
        }
    }

    /// <summary>Exports the PKCS#8 private key of a certificate loaded with a private key.</summary>
    public static string ExportPrivateKeyPem(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        using RSA? rsa = certificate.GetRSAPrivateKey();
        if (rsa is not null)
        {
            return rsa.ExportPkcs8PrivateKeyPem();
        }

        using ECDsa? ecdsa = certificate.GetECDsaPrivateKey();
        if (ecdsa is not null)
        {
            return ecdsa.ExportPkcs8PrivateKeyPem();
        }

        throw new CertificateException(CertificateError.MissingPrivateKey, "PFX 中没有可用的私钥。");
    }

    /// <summary>Exports a CA and leaf certificate plus key as a password-protected PFX blob.</summary>
    public static byte[] ExportServerPfx(CertificateMaterial material, string? password)
    {
        ArgumentNullException.ThrowIfNull(material);
        using X509Certificate2 authority = LoadSingleCertificate(material.AuthorityCertificatePem);
        using X509Certificate2 leaf = LoadCertificateWithPrivateKey(
            material.ServerCertificatePem,
            material.ServerPrivateKeyPem);
        var collection = new X509Certificate2Collection { leaf, authority };
        return collection.Export(X509ContentType.Pkcs12, password)
            ?? throw new CertificateException(CertificateError.InvalidPfx, "PFX 导出失败。");
    }

    /// <summary>Loads the first certificate from PEM text.</summary>
    public static X509Certificate2 LoadSingleCertificate(string pem)
    {
        IReadOnlyList<X509Certificate2> certificates = LoadCertificatesFromPem(pem);
        return certificates[0];
    }

    /// <summary>Loads the first certificate from a PEM file.</summary>
    public static X509Certificate2 LoadCertificateFromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new CertificateException(CertificateError.NotFound, "证书文件不存在。");
        }

        return LoadSingleCertificate(File.ReadAllText(path));
    }

    /// <summary>Extracts the first private key PEM block from a combined PEM document.</summary>
    public static string? TryExtractPrivateKeyPem(string pem)
    {
        if (string.IsNullOrWhiteSpace(pem))
        {
            return null;
        }

        string normalized = pem.Replace("\r\n", "\n", StringComparison.Ordinal);
        var builder = new StringBuilder();
        bool capturing = false;
        foreach (string rawLine in normalized.Split('\n'))
        {
            string line = rawLine.Trim();
            if (!capturing)
            {
                if (line.StartsWith("-----BEGIN ", StringComparison.Ordinal) &&
                    line.Contains("PRIVATE KEY-----", StringComparison.Ordinal))
                {
                    capturing = true;
                    builder.AppendLine(line);
                }

                continue;
            }

            builder.AppendLine(line);
            if (line.StartsWith("-----END ", StringComparison.Ordinal) &&
                line.Contains("PRIVATE KEY-----", StringComparison.Ordinal))
            {
                return builder.ToString();
            }
        }

        return null;
    }

    /// <summary>Reads a PEM private key and checks that it matches the certificate public key.</summary>
    public static bool PrivateKeyMatchesCertificate(X509Certificate2 certificate, string privateKeyPem)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        if (string.IsNullOrWhiteSpace(privateKeyPem))
        {
            return false;
        }

        byte[] certSpki;
        using (RSA? publicRsa = certificate.GetRSAPublicKey())
        {
            if (publicRsa is not null)
            {
                certSpki = publicRsa.ExportSubjectPublicKeyInfo();
            }
            else
            {
                using ECDsa? publicEcdsa = certificate.GetECDsaPublicKey();
                if (publicEcdsa is null)
                {
                    return false;
                }

                certSpki = publicEcdsa.ExportSubjectPublicKeyInfo();
            }
        }

        try
        {
            byte[] keySpki;
            using (RSA? rsa = RSA.Create())
            {
                if (TryImportKey(rsa, privateKeyPem))
                {
                    keySpki = rsa.ExportSubjectPublicKeyInfo();
                    return CryptographicOperations.FixedTimeEquals(certSpki, keySpki);
                }
            }

            using ECDsa? ecdsa = ECDsa.Create();
            TryImportKey(ecdsa, privateKeyPem);
            keySpki = ecdsa.ExportSubjectPublicKeyInfo();
            return CryptographicOperations.FixedTimeEquals(certSpki, keySpki);
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool TryImportKey(AsymmetricAlgorithm key, string privateKeyPem)
    {
        try
        {
            key.ImportFromPem(privateKeyPem);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
