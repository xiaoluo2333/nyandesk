using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace NyanDesk.Core.Certificates;

/// <summary>
/// Client-side certificate store under <c>&lt;data&gt;/certificates</c>: the
/// trusted private CA, generated local bundles and exported CA copies. Private
/// keys from imported PFX files are never persisted on the client.
/// </summary>
public sealed class ClientCertificateStore
{
    /// <summary>Directory name below the client data directory.</summary>
    public const string DirectoryName = "certificates";

    /// <summary>File name of the trusted CA PEM.</summary>
    public const string TrustedAuthorityFileName = "trusted-ca.pem";

    /// <summary>Metadata file for the trusted CA import.</summary>
    public const string TrustMetadataFileName = "trust.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _root;
    private readonly string _generatedDirectory;
    private readonly string _exportDirectory;

    /// <summary>Creates a client certificate store rooted at <paramref name="dataDirectory"/>.</summary>
    public ClientCertificateStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        _root = Path.Combine(Path.GetFullPath(dataDirectory), DirectoryName);
        _generatedDirectory = Path.Combine(_root, "generated");
        _exportDirectory = Path.Combine(_root, "exports");
    }

    /// <summary>Directory holding client certificate state.</summary>
    public string StoreDirectory => _root;

    /// <summary>Path of the trusted CA PEM file.</summary>
    public string TrustedAuthorityPath => Path.Combine(_root, TrustedAuthorityFileName);

    /// <summary>Directory for locally generated bundles.</summary>
    public string GeneratedDirectory => _generatedDirectory;

    /// <summary>Directory for exported CA copies.</summary>
    public string ExportDirectory => _exportDirectory;

    /// <summary>Reads the current sanitized state.</summary>
    public ClientCertificateState GetState()
    {
        CertificateSubjectInfo? trusted = null;
        DateTimeOffset? trustedAt = null;
        string? source = null;
        if (File.Exists(TrustedAuthorityPath))
        {
            using X509Certificate2 certificate = CertificateLoader.LoadCertificateFromFile(TrustedAuthorityPath);
            trusted = CertificateInspection.Describe(certificate);
            TrustMetadata? metadata = TryReadMetadata();
            if (metadata is not null &&
                string.Equals(metadata.Fingerprint, trusted.Sha256Fingerprint, StringComparison.Ordinal))
            {
                trustedAt = metadata.ImportedAtUtc;
                source = metadata.Source;
            }
        }

        CertificateStatusInfo? generated = null;
        string generatedCa = Path.Combine(_generatedDirectory, ServerCertificateStore.AuthorityCertificateFileName);
        string generatedServer = Path.Combine(_generatedDirectory, ServerCertificateStore.ServerCertificateFileName);
        if (File.Exists(generatedCa) && File.Exists(generatedServer))
        {
            try
            {
                using X509Certificate2 ca = CertificateLoader.LoadCertificateFromFile(generatedCa);
                using X509Certificate2 server = CertificateLoader.LoadCertificateFromFile(generatedServer);
                generated = new CertificateStatusInfo(
                    CertificateInspection.Describe(ca),
                    CertificateInspection.Describe(server));
            }
            catch (CertificateException)
            {
                generated = null;
            }
            catch (CryptographicException)
            {
                generated = null;
            }
        }

        return new ClientCertificateState(
            trusted,
            trustedAt,
            source,
            generated,
            TrustedAuthorityPath,
            _generatedDirectory,
            _exportDirectory);
    }

    /// <summary>Loads a TLS validation context from the trusted CA (or none when absent).</summary>
    public TlsTrustContext CreateTrustContext()
    {
        if (!File.Exists(TrustedAuthorityPath))
        {
            return new TlsTrustContext(null);
        }

        X509Certificate2 certificate;
        try
        {
            certificate = CertificateLoader.LoadCertificateFromFile(TrustedAuthorityPath);
        }
        catch (CryptographicException ex)
        {
            throw new CertificateException(CertificateError.InvalidPem, "已保存的 CA 证书无法读取。", ex);
        }

        if (!CertificateInspection.IsCertificateAuthority(certificate))
        {
            certificate.Dispose();
            throw new CertificateException(
                CertificateError.NotCertificateAuthority,
                "已保存的信任根不是 CA 证书，请重新导入。");
        }

        return new TlsTrustContext(certificate);
    }

    /// <summary>Imports a CA certificate from PEM text or a PFX/PKCS#12 blob.</summary>
    public async Task<TrustImportResult> ImportAsync(
        byte[] data,
        string fileName,
        string? password,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0)
        {
            throw new CertificateException(CertificateError.InvalidRequest, "证书文件为空。");
        }

        string extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        bool looksPem = LooksLikePem(data);
        CertificateSubjectInfo? leafInfo = null;
        X509Certificate2 authority;

        if (looksPem || extension is ".pem" or ".crt" or ".cer" or ".ca")
        {
            string pem = Encoding.UTF8.GetString(data);
            IReadOnlyList<X509Certificate2> certificates = CertificateLoader.LoadCertificatesFromPem(pem);
            X509Certificate2? foundAuthority = certificates.FirstOrDefault(CertificateInspection.IsCertificateAuthority);
            if (foundAuthority is null)
            {
                throw new CertificateException(
                    CertificateError.NoCertificateAuthority,
                    "文件中未找到 CA 证书。请导入服务器 CA（PEM）或包含 CA 的 PFX。");
            }

            authority = foundAuthority;
            X509Certificate2? leaf = certificates.FirstOrDefault(certificate =>
                !CertificateInspection.IsCertificateAuthority(certificate));
            if (leaf is not null)
            {
                leafInfo = CertificateInspection.Describe(leaf);
            }
        }
        else
        {
            IReadOnlyList<X509Certificate2> certificates = CertificateLoader.LoadPfx(
                data,
                string.IsNullOrEmpty(password) ? null : password);
            X509Certificate2? foundAuthority = certificates.FirstOrDefault(CertificateInspection.IsCertificateAuthority);
            if (foundAuthority is null)
            {
                throw new CertificateException(
                    CertificateError.NoCertificateAuthority,
                    "PFX 中未找到 CA 证书。请导入包含 CA 的 PFX 或服务器 CA PEM。");
            }

            authority = foundAuthority;
            X509Certificate2? leaf = certificates.FirstOrDefault(certificate =>
                !CertificateInspection.IsCertificateAuthority(certificate));
            if (leaf is not null)
            {
                leafInfo = CertificateInspection.Describe(leaf);
            }
        }

        try
        {
            CertificateError validity = CertificateInspection.CheckValidity(authority);
            if (validity == CertificateError.CertificateExpired)
            {
                throw new CertificateException(CertificateError.CertificateExpired, "CA 证书已过期，请获取新的 CA 证书。");
            }

            string? previousFingerprint = TryReadTrustedFingerprint();
            CertificateSubjectInfo authorityInfo = CertificateInspection.Describe(authority);
            await CertificateFile.WritePublicAsync(
                TrustedAuthorityPath,
                Encoding.UTF8.GetBytes(authority.ExportCertificatePem() + "\n"),
                cancellationToken).ConfigureAwait(false);

            var metadata = new TrustMetadata(
                authorityInfo.Sha256Fingerprint,
                authorityInfo.Subject,
                authorityInfo.NotBeforeUtc,
                authorityInfo.NotAfterUtc,
                DateTimeOffset.UtcNow,
                string.IsNullOrWhiteSpace(fileName) ? "import" : Path.GetFileName(fileName),
                leafInfo?.Sha256Fingerprint);
            await CertificateFile.WriteSecretAsync(
                Path.Combine(_root, TrustMetadataFileName),
                JsonSerializer.SerializeToUtf8Bytes(metadata, JsonOptions),
                cancellationToken).ConfigureAwait(false);

            bool replaced = !string.IsNullOrEmpty(previousFingerprint) &&
                !string.Equals(previousFingerprint, authorityInfo.Sha256Fingerprint, StringComparison.Ordinal);
            return new TrustImportResult(
                authorityInfo,
                previousFingerprint,
                replaced,
                leafInfo?.Sha256Fingerprint,
                metadata.Source ?? "import");
        }
        finally
        {
            authority.Dispose();
        }
    }

    /// <summary>Generates a local CA and server bundle for use by a self-hosted server.</summary>
    public async Task<ClientCertificateState> GenerateAsync(
        CertificateGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        CertificateMaterial material = CertificateGenerator.Generate(options ?? new CertificateGenerationOptions());
        CertificateFile.EnsurePrivateDirectory(_generatedDirectory);

        await CertificateFile.WritePublicAsync(
            Path.Combine(_generatedDirectory, ServerCertificateStore.AuthorityCertificateFileName),
            Encoding.UTF8.GetBytes(material.AuthorityCertificatePem),
            cancellationToken).ConfigureAwait(false);
        await CertificateFile.WriteSecretAsync(
            Path.Combine(_generatedDirectory, ServerCertificateStore.AuthorityKeyFileName),
            Encoding.UTF8.GetBytes(material.AuthorityPrivateKeyPem ?? string.Empty),
            cancellationToken).ConfigureAwait(false);
        await CertificateFile.WritePublicAsync(
            Path.Combine(_generatedDirectory, ServerCertificateStore.ServerCertificateFileName),
            Encoding.UTF8.GetBytes(material.ServerCertificatePem),
            cancellationToken).ConfigureAwait(false);
        await CertificateFile.WriteSecretAsync(
            Path.Combine(_generatedDirectory, ServerCertificateStore.ServerKeyFileName),
            Encoding.UTF8.GetBytes(material.ServerPrivateKeyPem),
            cancellationToken).ConfigureAwait(false);

        return GetState();
    }

    /// <summary>Exports the trusted CA (or the generated CA when none is trusted) to a PEM file.</summary>
    public async Task<TrustedCertificateExport> ExportAuthorityAsync(
        string? destinationPath = null,
        CancellationToken cancellationToken = default)
    {
        string? pem = null;
        string source;
        if (File.Exists(TrustedAuthorityPath))
        {
            pem = File.ReadAllText(TrustedAuthorityPath);
            source = "trusted";
        }
        else
        {
            string generatedCa = Path.Combine(_generatedDirectory, ServerCertificateStore.AuthorityCertificateFileName);
            if (File.Exists(generatedCa))
            {
                pem = File.ReadAllText(generatedCa);
                source = "generated";
            }
            else
            {
                source = string.Empty;
            }
        }

        if (string.IsNullOrWhiteSpace(pem))
        {
            throw new CertificateException(
                CertificateError.NotFound,
                "尚未导入或生成 CA 证书，无法导出。");
        }

        using X509Certificate2 certificate = CertificateLoader.LoadSingleCertificate(pem);
        string fingerprint = CertificateInspection.GetFingerprint(certificate);
        string path = !string.IsNullOrWhiteSpace(destinationPath)
            ? Path.GetFullPath(destinationPath)
            : Path.Combine(_exportDirectory, $"nyandesk-ca-{ServerCertificateStore.ShortFingerprint(fingerprint)}.crt");
        await CertificateFile.WritePublicAsync(path, Encoding.UTF8.GetBytes(pem), cancellationToken)
            .ConfigureAwait(false);
        return new TrustedCertificateExport(path, pem, fingerprint, source);
    }

    /// <summary>Removes the saved trusted CA and metadata.</summary>
    public void ClearTrust()
    {
        if (File.Exists(TrustedAuthorityPath))
        {
            File.Delete(TrustedAuthorityPath);
        }

        string metadataPath = Path.Combine(_root, TrustMetadataFileName);
        if (File.Exists(metadataPath))
        {
            File.Delete(metadataPath);
        }
    }

    private string? TryReadTrustedFingerprint()
    {
        if (!File.Exists(TrustedAuthorityPath))
        {
            return null;
        }

        try
        {
            using X509Certificate2 certificate = CertificateLoader.LoadCertificateFromFile(TrustedAuthorityPath);
            return CertificateInspection.GetFingerprint(certificate);
        }
        catch (CertificateException)
        {
            return null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private TrustMetadata? TryReadMetadata()
    {
        string path = Path.Combine(_root, TrustMetadataFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<TrustMetadata>(File.ReadAllBytes(path), JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static bool LooksLikePem(byte[] data)
    {
        string head = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 64));
        return head.Contains("-----BEGIN", StringComparison.Ordinal);
    }

    private sealed record TrustMetadata(
        string Fingerprint,
        string Subject,
        DateTimeOffset NotBeforeUtc,
        DateTimeOffset NotAfterUtc,
        DateTimeOffset ImportedAtUtc,
        string? Source,
        string? LeafFingerprint);
}
