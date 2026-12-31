using System.Globalization;
using System.Security.Cryptography.X509Certificates;

namespace NyanDesk.Core.Certificates;

/// <summary>Import request for an existing CA and server certificate bundle.</summary>
public sealed record ServerCertificateImportRequest(
    string? AuthorityCertificatePem = null,
    string? ServerCertificatePem = null,
    string? ServerPrivateKeyPem = null,
    byte[]? Pfx = null,
    string? PfxPassword = null);

/// <summary>Loaded TLS certificate and authority returned by <see cref="ServerCertificateStore.LoadTlsCertificate"/>.</summary>
public sealed class ServerTlsCertificate : IDisposable
{
    /// <summary>Creates the holder.</summary>
    public ServerTlsCertificate(
        X509Certificate2 serverCertificate,
        X509Certificate2 authorityCertificate,
        CertificateStatusInfo status)
        : this(serverCertificate, authorityCertificate, status, [], false)
    {
    }

    /// <summary>Creates a holder with an optional public chain and trust origin.</summary>
    public ServerTlsCertificate(
        X509Certificate2 serverCertificate,
        X509Certificate2 authorityCertificate,
        CertificateStatusInfo status,
        IReadOnlyList<X509Certificate2> chainCertificates,
        bool rootTrustedByOs)
    {
        ServerCertificate = serverCertificate;
        AuthorityCertificate = authorityCertificate;
        Status = status;
        ChainCertificates = chainCertificates;
        RootTrustedByOs = rootTrustedByOs;
    }

    /// <summary>Server leaf certificate with its private key, suitable for Kestrel.</summary>
    public X509Certificate2 ServerCertificate { get; }

    /// <summary>CA (or first chain authority) certificate without private key.</summary>
    public X509Certificate2 AuthorityCertificate { get; }

    /// <summary>Sanitized certificate status.</summary>
    public CertificateStatusInfo Status { get; }

    /// <summary>Intermediate/root certificates supplied with a public certificate chain.</summary>
    public IReadOnlyList<X509Certificate2> ChainCertificates { get; }

    /// <summary>Whether a public chain reached an operating-system trusted root.</summary>
    public bool RootTrustedByOs { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        var disposed = new HashSet<X509Certificate2>(ReferenceEqualityComparer.Instance);
        ServerCertificate.Dispose();
        disposed.Add(ServerCertificate);
        if (disposed.Add(AuthorityCertificate))
        {
            AuthorityCertificate.Dispose();
        }

        foreach (X509Certificate2 certificate in ChainCertificates)
        {
            if (disposed.Add(certificate))
            {
                certificate.Dispose();
            }
        }
    }
}

/// <summary>
/// Server-owned certificate files under <c>&lt;data&gt;/certs</c>. Private keys are
/// written atomically with 0600 permissions (restricted DACL on Windows) and are
/// never included in logs or status payloads.
/// </summary>
public sealed class ServerCertificateStore
{
    /// <summary>Directory name below the server data directory.</summary>
    public const string DirectoryName = "certs";

    /// <summary>CA certificate file name.</summary>
    public const string AuthorityCertificateFileName = "ca.crt";

    /// <summary>CA private key file name.</summary>
    public const string AuthorityKeyFileName = "ca.key";

    /// <summary>Server certificate file name.</summary>
    public const string ServerCertificateFileName = "server.crt";

    /// <summary>Server private key file name.</summary>
    public const string ServerKeyFileName = "server.key";

    /// <summary>Subdirectory holding the imported public certificate track.</summary>
    public const string PublicDirectoryName = "public";

    /// <summary>File name holding the imported public full chain (leaf first).</summary>
    public const string PublicFullChainFileName = "fullchain.crt";

    /// <summary>File name holding the imported public certificate private key.</summary>
    public const string PublicKeyFileName = "server.key";

    /// <summary>HTTP path where clients can download the CA certificate.</summary>
    public const string AuthorityDownloadPath = "/api/v1/certificate/ca";

    private readonly string _certificateDirectory;
    private readonly string _archiveDirectory;
    private readonly string _exportDirectory;

    /// <summary>Creates a store rooted at <paramref name="dataDirectory"/>.</summary>
    public ServerCertificateStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        DataDirectory = Path.GetFullPath(dataDirectory);
        _certificateDirectory = Path.Combine(DataDirectory, DirectoryName);
        _archiveDirectory = Path.Combine(_certificateDirectory, "archive");
        _exportDirectory = Path.Combine(_certificateDirectory, "exports");
    }

    /// <summary>Server data directory that owns this store.</summary>
    public string DataDirectory { get; }

    /// <summary>Directory holding the active certificate files.</summary>
    public string CertificateDirectory => _certificateDirectory;

    /// <summary>Path of the active CA certificate.</summary>
    public string AuthorityCertificatePath => Path.Combine(_certificateDirectory, AuthorityCertificateFileName);

    /// <summary>Path of the active CA private key.</summary>
    public string AuthorityKeyPath => Path.Combine(_certificateDirectory, AuthorityKeyFileName);

    /// <summary>Path of the active server certificate.</summary>
    public string ServerCertificatePath => Path.Combine(_certificateDirectory, ServerCertificateFileName);

    /// <summary>Path of the active server private key.</summary>
    public string ServerKeyPath => Path.Combine(_certificateDirectory, ServerKeyFileName);

    /// <summary>Directory used for archived certificates after rotation.</summary>
    public string ArchiveDirectory => _archiveDirectory;

    /// <summary>Directory used for exported CA copies.</summary>
    public string ExportDirectory => _exportDirectory;

    /// <summary>Directory holding the imported public certificate track.</summary>
    public string PublicCertificateDirectory => Path.Combine(_certificateDirectory, PublicDirectoryName);

    /// <summary>Path of the imported public full chain (leaf first).</summary>
    public string PublicFullChainPath =>
        Path.Combine(PublicCertificateDirectory, PublicFullChainFileName);

    /// <summary>Path of the imported public certificate private key.</summary>
    public string PublicKeyPath => Path.Combine(PublicCertificateDirectory, PublicKeyFileName);

    /// <summary>Whether a public certificate bundle has been imported.</summary>
    public bool HasPublicCertificate =>
        File.Exists(PublicFullChainPath) && File.Exists(PublicKeyPath);

    /// <summary>Returns whether any active certificate file exists.</summary>
    public bool Exists =>
        File.Exists(AuthorityCertificatePath) ||
        File.Exists(ServerCertificatePath) ||
        File.Exists(ServerKeyPath);

    /// <summary>Reads the public certificate status, or <c>null</c> when not generated yet.</summary>
    public CertificateStatusInfo? TryGetStatus()
    {
        if (!File.Exists(AuthorityCertificatePath) || !File.Exists(ServerCertificatePath))
        {
            return null;
        }

        try
        {
            using X509Certificate2 authority = CertificateLoader.LoadCertificateFromFile(AuthorityCertificatePath);
            using X509Certificate2 server = CertificateLoader.LoadCertificateFromFile(ServerCertificatePath);
            return new CertificateStatusInfo(
                CertificateInspection.Describe(authority),
                CertificateInspection.Describe(server));
        }
        catch (CertificateException)
        {
            return null;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Generates a fresh CA and server certificate, archiving any previous files when rotating.</summary>
    public async Task<ServerCertificateOperationResult> GenerateAsync(
        CertificateGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new CertificateGenerationOptions();
        if (Exists && !options.Rotate)
        {
            throw new CertificateException(
                CertificateError.AlreadyExists,
                "服务器证书已存在。使用 cert rotate 轮换证书，或显式覆盖。");
        }

        CertificateMaterial material = CertificateGenerator.Generate(options);
        string? previousFingerprint = TryReadAuthorityFingerprint();
        if (Exists)
        {
            ArchiveCurrentFiles();
        }

        await WriteMaterialAsync(material, cancellationToken).ConfigureAwait(false);
        return BuildResult(material.Status, previousFingerprint);
    }

    /// <summary>Imports an existing CA and server certificate (PEM bundle or PFX).</summary>
    public async Task<ServerCertificateOperationResult> ImportAsync(
        ServerCertificateImportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        LoadedCertificateMaterial material = ReadImportMaterial(request);
        string? previousFingerprint = TryReadAuthorityFingerprint();
        if (Exists)
        {
            ArchiveCurrentFiles();
        }

        await WriteMaterialAsync(material.Material, cancellationToken).ConfigureAwait(false);
        return BuildResult(material.Material.Status, previousFingerprint);
    }

    /// <summary>Loads the server certificate with private key and the CA for Kestrel.</summary>
    public ServerTlsCertificate LoadTlsCertificate()
    {
        if (!File.Exists(AuthorityCertificatePath) ||
            !File.Exists(ServerCertificatePath) ||
            !File.Exists(ServerKeyPath))
        {
            throw new CertificateException(
                CertificateError.NotFound,
                "未找到服务器证书。请先运行 `NyanDesk.Server cert generate` 生成自签证书。");
        }

        X509Certificate2? authority = null;
        X509Certificate2? server = null;
        try
        {
            authority = CertificateLoader.LoadCertificateFromFile(AuthorityCertificatePath);
            string serverPem = File.ReadAllText(ServerCertificatePath);
            string keyPem = File.ReadAllText(ServerKeyPath);
            server = CertificateLoader.LoadCertificateWithPrivateKey(serverPem, keyPem);

            CertificateError authorityValidity = CertificateInspection.CheckValidity(authority);
            if (authorityValidity == CertificateError.CertificateExpired)
            {
                throw new CertificateException(CertificateError.CertificateExpired, "CA 证书已过期，请轮换证书。");
            }

            CertificateError serverValidity = CertificateInspection.CheckValidity(server);
            if (serverValidity == CertificateError.CertificateExpired)
            {
                throw new CertificateException(CertificateError.CertificateExpired, "服务器证书已过期，请轮换证书。");
            }

            if (!CertificateInspection.IsIssuedBy(server, authority))
            {
                throw new CertificateException(
                    CertificateError.LeafNotIssuedByAuthority,
                    "服务器证书并非由当前 CA 签发，请重新生成或导入匹配的证书。");
            }

            var status = new CertificateStatusInfo(
                CertificateInspection.Describe(authority),
                CertificateInspection.Describe(server));
            return new ServerTlsCertificate(server, authority, status);
        }
        catch
        {
            server?.Dispose();
            authority?.Dispose();
            throw;
        }
    }

    /// <summary>Reads the CA PEM or throws when no CA is present.</summary>
    public string ReadAuthorityCertificatePem()
    {
        if (!File.Exists(AuthorityCertificatePath))
        {
            throw new CertificateException(CertificateError.NotFound, "尚未生成服务器证书。");
        }

        return File.ReadAllText(AuthorityCertificatePath);
    }

    /// <summary>Exports the CA certificate to a copy under the export directory or an explicit path.</summary>
    public async Task<string> ExportAuthorityAsync(
        string? destinationPath = null,
        CancellationToken cancellationToken = default)
    {
        string pem = ReadAuthorityCertificatePem();
        string path;
        if (!string.IsNullOrWhiteSpace(destinationPath))
        {
            path = Path.GetFullPath(destinationPath);
        }
        else
        {
            using X509Certificate2 certificate = CertificateLoader.LoadSingleCertificate(pem);
            string fingerprint = CertificateInspection.GetFingerprint(certificate);
            path = Path.Combine(_exportDirectory, $"nyandesk-ca-{ShortFingerprint(fingerprint)}.crt");
        }

        await CertificateFile.WritePublicAsync(path, System.Text.Encoding.UTF8.GetBytes(pem), cancellationToken)
            .ConfigureAwait(false);
        return path;
    }

    /// <summary>Validates a public certificate import request without touching disk.</summary>
    public PublicCertificateMaterial ValidatePublicCertificate(
        PublicCertificateImportRequest request,
        DateTimeOffset? now = null) =>
        PublicCertificateValidator.Validate(request, now);

    /// <summary>Writes validated public certificate material to the public track.</summary>
    public async Task WritePublicCertificateAsync(
        PublicCertificateMaterial material,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(material);
        CertificateFile.EnsurePrivateDirectory(PublicCertificateDirectory);
        await CertificateFile.WritePublicAsync(
            PublicFullChainPath,
            System.Text.Encoding.UTF8.GetBytes(material.FullChainPem),
            cancellationToken).ConfigureAwait(false);
        await CertificateFile.WriteSecretAsync(
            PublicKeyPath,
            System.Text.Encoding.UTF8.GetBytes(material.PrivateKeyPem),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Builds an in-memory TLS holder from validated public certificate material.</summary>
    public ServerTlsCertificate BuildPublicTlsCertificate(PublicCertificateMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        IReadOnlyList<X509Certificate2> certificates = CertificateLoader.LoadCertificatesFromPem(material.FullChainPem);
        X509Certificate2? leaf = null;
        var chain = new List<X509Certificate2>();
        try
        {
            string leafPem = certificates[0].ExportCertificatePem();
            leaf = CertificateLoader.LoadCertificateWithPrivateKey(leafPem, material.PrivateKeyPem);
            for (int i = 1; i < certificates.Count; i++)
            {
                chain.Add(certificates[i]);
            }

            if (chain.Count == 0)
            {
                throw new CertificateException(
                    CertificateError.ChainIncomplete,
                    "证书链不完整：缺少中间证书或根证书。");
            }

            X509Certificate2 authority = chain[0];
            var status = new CertificateStatusInfo(
                CertificateInspection.Describe(authority),
                CertificateInspection.Describe(leaf));
            certificates[0].Dispose();
            return new ServerTlsCertificate(
                leaf,
                authority,
                status,
                chain,
                material.RootTrustedByOs);
        }
        catch
        {
            leaf?.Dispose();
            foreach (X509Certificate2 certificate in chain)
            {
                certificate.Dispose();
            }

            if (certificates.Count > 0)
            {
                certificates[0].Dispose();
            }

            throw;
        }
    }

    /// <summary>Loads the public certificate track for Kestrel after re-validating it.</summary>
    public ServerTlsCertificate LoadPublicTlsCertificate()
    {
        if (!HasPublicCertificate)
        {
            throw new CertificateException(
                CertificateError.NotFound,
                "尚未导入公开证书。请在 Web 设置页导入公开证书后再切换。");
        }

        string fullChainPem = File.ReadAllText(PublicFullChainPath);
        string keyPem = File.ReadAllText(PublicKeyPath);
        PublicCertificateMaterial material = PublicCertificateValidator.ValidateStored(fullChainPem, keyPem);
        return BuildPublicTlsCertificate(material);
    }

    /// <summary>Reads the raw public track files for transactional rollback.</summary>
    public (byte[]? FullChain, byte[]? Key) ReadPublicFilesSnapshot() =>
        (File.Exists(PublicFullChainPath) ? File.ReadAllBytes(PublicFullChainPath) : null,
         File.Exists(PublicKeyPath) ? File.ReadAllBytes(PublicKeyPath) : null);

    /// <summary>Restores (or removes) the public track files after a failed hot reload.</summary>
    public async Task RestorePublicFilesAsync(
        byte[]? fullChain,
        byte[]? key,
        CancellationToken cancellationToken = default)
    {
        if (fullChain is null || key is null)
        {
            if (File.Exists(PublicFullChainPath))
            {
                File.Delete(PublicFullChainPath);
            }

            if (File.Exists(PublicKeyPath))
            {
                File.Delete(PublicKeyPath);
            }

            return;
        }

        CertificateFile.EnsurePrivateDirectory(PublicCertificateDirectory);
        await CertificateFile.WritePublicAsync(PublicFullChainPath, fullChain, cancellationToken)
            .ConfigureAwait(false);
        await CertificateFile.WriteSecretAsync(PublicKeyPath, key, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Short lowercase prefix used in exported file names.</summary>
    public static string ShortFingerprint(string fingerprint) =>
        fingerprint.Length <= 8 ? fingerprint.ToLowerInvariant() : fingerprint[..8].ToLowerInvariant();

    private async Task WriteMaterialAsync(CertificateMaterial material, CancellationToken cancellationToken)
    {
        await CertificateFile.WritePublicAsync(
            AuthorityCertificatePath,
            System.Text.Encoding.UTF8.GetBytes(material.AuthorityCertificatePem),
            cancellationToken).ConfigureAwait(false);
        if (material.AuthorityPrivateKeyPem is not null)
        {
            await CertificateFile.WriteSecretAsync(
                AuthorityKeyPath,
                System.Text.Encoding.UTF8.GetBytes(material.AuthorityPrivateKeyPem),
                cancellationToken).ConfigureAwait(false);
        }
        else if (File.Exists(AuthorityKeyPath))
        {
            File.Delete(AuthorityKeyPath);
        }

        await CertificateFile.WritePublicAsync(
            ServerCertificatePath,
            System.Text.Encoding.UTF8.GetBytes(material.ServerCertificatePem),
            cancellationToken).ConfigureAwait(false);
        await CertificateFile.WriteSecretAsync(
            ServerKeyPath,
            System.Text.Encoding.UTF8.GetBytes(material.ServerPrivateKeyPem),
            cancellationToken).ConfigureAwait(false);
    }

    private ServerCertificateOperationResult BuildResult(CertificateStatusInfo status, string? previousFingerprint)
    {
        bool rotated = !string.IsNullOrEmpty(previousFingerprint) &&
            !string.Equals(previousFingerprint, status.Authority.Sha256Fingerprint, StringComparison.Ordinal);
        return new ServerCertificateOperationResult(
            status,
            previousFingerprint,
            rotated,
            AuthorityCertificatePath,
            ServerCertificatePath,
            ServerKeyPath,
            AuthorityDownloadPath);
    }

    private string? TryReadAuthorityFingerprint()
    {
        if (!File.Exists(AuthorityCertificatePath))
        {
            return null;
        }

        try
        {
            using X509Certificate2 certificate = CertificateLoader.LoadCertificateFromFile(AuthorityCertificatePath);
            return CertificateInspection.GetFingerprint(certificate);
        }
        catch (CertificateException)
        {
            return null;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private void ArchiveCurrentFiles()
    {
        string stamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff", CultureInfo.InvariantCulture);
        string target = Path.Combine(_archiveDirectory, stamp);
        int suffix = 1;
        while (Directory.Exists(target))
        {
            target = Path.Combine(_archiveDirectory, stamp + "-" + suffix.ToString(CultureInfo.InvariantCulture));
            suffix++;
        }

        Directory.CreateDirectory(target);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                target,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        foreach (string name in new[]
        {
            AuthorityCertificateFileName,
            AuthorityKeyFileName,
            ServerCertificateFileName,
            ServerKeyFileName,
        })
        {
            string source = Path.Combine(_certificateDirectory, name);
            if (File.Exists(source))
            {
                File.Move(source, Path.Combine(target, name), overwrite: true);
            }
        }
    }

    private static LoadedCertificateMaterial ReadImportMaterial(ServerCertificateImportRequest request)
    {
        bool hasPfx = request.Pfx is { Length: > 0 };
        bool hasPem = !string.IsNullOrWhiteSpace(request.AuthorityCertificatePem);
        if (hasPfx && hasPem)
        {
            throw new CertificateException(CertificateError.InvalidRequest, "PFX 与 PEM 不能同时提供。");
        }

        if (!hasPfx && !hasPem)
        {
            throw new CertificateException(CertificateError.InvalidRequest, "请提供 CA PEM 或 PFX 文件。");
        }

        if (hasPfx)
        {
            return ParsePfx(request);
        }

        return ParsePem(request);
    }

    private static LoadedCertificateMaterial ParsePfx(ServerCertificateImportRequest request)
    {
        IReadOnlyList<X509Certificate2> certificates = CertificateLoader.LoadPfx(request.Pfx!, request.PfxPassword);
        X509Certificate2? authority = certificates.FirstOrDefault(CertificateInspection.IsCertificateAuthority);
        if (authority is null)
        {
            throw new CertificateException(
                CertificateError.NoCertificateAuthority,
                "PFX 中没有 CA 证书。请提供包含 CA 与服务器证书的 PFX，或改用 PEM 导入。");
        }

        EnsureCaUsable(authority);

        X509Certificate2? leaf = certificates.FirstOrDefault(certificate =>
            !CertificateInspection.IsCertificateAuthority(certificate) && certificate.HasPrivateKey);
        if (leaf is null)
        {
            throw new CertificateException(
                CertificateError.MissingPrivateKey,
                "PFX 中没有带私钥的服务器证书。");
        }

        EnsureServerCertificateUsable(leaf, authority);
        string caKeyPem = authority.HasPrivateKey ? CertificateLoader.ExportPrivateKeyPem(authority) : string.Empty;
        var material = new CertificateMaterial(
            authority.ExportCertificatePem(),
            string.IsNullOrEmpty(caKeyPem) ? null : caKeyPem,
            leaf.ExportCertificatePem(),
            CertificateLoader.ExportPrivateKeyPem(leaf),
            new CertificateStatusInfo(
                CertificateInspection.Describe(authority),
                CertificateInspection.Describe(leaf)));
        return new LoadedCertificateMaterial(material);
    }

    private static LoadedCertificateMaterial ParsePem(ServerCertificateImportRequest request)
    {
        IReadOnlyList<X509Certificate2> authorityCertificates =
            CertificateLoader.LoadCertificatesFromPem(request.AuthorityCertificatePem!);
        X509Certificate2? authority = authorityCertificates.FirstOrDefault(CertificateInspection.IsCertificateAuthority);
        if (authority is null)
        {
            throw new CertificateException(
                CertificateError.NotCertificateAuthority,
                "提供的 PEM 证书不是 CA 证书（缺少 CA 基本约束）。");
        }

        EnsureCaUsable(authority);

        bool hasServerCert = !string.IsNullOrWhiteSpace(request.ServerCertificatePem);
        bool hasServerKey = !string.IsNullOrWhiteSpace(request.ServerPrivateKeyPem);
        if (hasServerCert != hasServerKey)
        {
            throw new CertificateException(
                CertificateError.InvalidRequest,
                "导入服务器证书时必须同时提供证书与私钥。");
        }

        if (!hasServerCert)
        {
            throw new CertificateException(
                CertificateError.InvalidRequest,
                "导入新的 CA 时需要同时提供由该 CA 签发的服务器证书与私钥（或使用 PFX）。");
        }

        using X509Certificate2 leaf = CertificateLoader.LoadCertificateWithPrivateKey(
            request.ServerCertificatePem!,
            request.ServerPrivateKeyPem!);
        EnsureServerCertificateUsable(leaf, authority);

        var material = new CertificateMaterial(
            authority.ExportCertificatePem(),
            null,
            leaf.ExportCertificatePem(),
            request.ServerPrivateKeyPem!.Trim() + "\n",
            new CertificateStatusInfo(
                CertificateInspection.Describe(authority),
                CertificateInspection.Describe(leaf)));
        return new LoadedCertificateMaterial(material);
    }

    private static void EnsureCaUsable(X509Certificate2 authority)
    {
        CertificateError validity = CertificateInspection.CheckValidity(authority);
        if (validity == CertificateError.CertificateExpired)
        {
            throw new CertificateException(CertificateError.CertificateExpired, "CA 证书已过期。");
        }
    }

    private static void EnsureServerCertificateUsable(X509Certificate2 leaf, X509Certificate2 authority)
    {
        CertificateError validity = CertificateInspection.CheckValidity(leaf);
        if (validity == CertificateError.CertificateExpired)
        {
            throw new CertificateException(CertificateError.CertificateExpired, "服务器证书已过期。");
        }

        if (!CertificateInspection.HasServerAuthenticationEku(leaf))
        {
            throw new CertificateException(
                CertificateError.InvalidRequest,
                "服务器证书缺少 serverAuth 扩展密钥用法。");
        }

        if (!CertificateInspection.IsIssuedBy(leaf, authority))
        {
            throw new CertificateException(
                CertificateError.LeafNotIssuedByAuthority,
                "服务器证书并非由提供的 CA 签发。");
        }
    }

    private sealed record LoadedCertificateMaterial(CertificateMaterial Material);
}
