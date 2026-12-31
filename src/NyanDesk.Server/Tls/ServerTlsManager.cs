using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NyanDesk.Core.Certificates;

namespace NyanDesk.Server.Tls;

/// <summary>
/// Owns the two certificate tracks (private self-signed and public web) and hot
/// swaps the active web certificate without restarting Kestrel. On import failure
/// the previous certificate and files remain active and serving.
/// </summary>
public sealed class ServerTlsManager : IDisposable
{
    private readonly ServerCertificateStore _store;
    private readonly ServerTlsSettingsStore _settingsStore;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private readonly bool _enableTls;
    private readonly List<ServerTlsCertificate> _retired = [];
    private ServerTlsSettings _settings;
    private ServerCertificateKind _mode;
    private ServerTlsCertificate? _selfSigned;
    private ServerTlsCertificate? _public;
    private TlsBinding? _selfSignedBinding;
    private TlsBinding? _publicBinding;
    private TlsBinding? _webBinding;
    private bool _port80Listening;
    private DateTimeOffset? _lastReloadAtUtc;
    private string? _lastError;
    private bool _disposed;

    /// <summary>Creates the manager; when TLS is enabled the self-signed track must exist.</summary>
    public ServerTlsManager(ServerOptions options, bool enableTls)
    {
        ArgumentNullException.ThrowIfNull(options);
        _store = new ServerCertificateStore(options.DataDirectory);
        _settingsStore = new ServerTlsSettingsStore(options.DataDirectory);
        _enableTls = enableTls;
        _settings = _settingsStore.Load();
        _mode = ServerTlsSettingsStore.ParseMode(_settings.CertificateMode);

        if (!_enableTls)
        {
            return;
        }

        _selfSigned = _store.LoadTlsCertificate();
        _selfSignedBinding = new TlsBinding(_selfSigned);
        _webBinding = _selfSignedBinding;

        if (_mode != ServerCertificateKind.SelfSigned)
        {
            try
            {
                _public = _store.LoadPublicTlsCertificate();
                _publicBinding = new TlsBinding(_public);
                _webBinding = _publicBinding;
            }
            catch (Exception ex) when (ex is CertificateException
                or CryptographicException
                or IOException
                or UnauthorizedAccessException)
            {
                _lastError = "公开证书不可用，已回退到自签证书：" + ex.Message;
                _mode = ServerCertificateKind.SelfSigned;
                _settings.CertificateMode = ServerTlsSettingsStore.ModeSelfSigned;
                try
                {
                    _settingsStore.SaveAsync(_settings).GetAwaiter().GetResult();
                }
                catch (Exception saveError) when (saveError is IOException or UnauthorizedAccessException)
                {
                    // Keep serving with the self-signed track even if the fallback cannot be persisted.
                }
            }
        }
    }

    /// <summary>Local certificate store used by the manager.</summary>
    public ServerCertificateStore CertificateStore => _store;

    /// <summary>Whether TLS listeners are enabled for this server instance.</summary>
    public bool TlsActive => _enableTls;

    /// <summary>Effective certificate mode (falls back to self-signed when public is unusable).</summary>
    public ServerCertificateKind EffectiveMode
    {
        get
        {
            lock (_sync)
            {
                return _mode;
            }
        }
    }

    /// <summary>Current port-80 policy read live by the gate middleware.</summary>
    public Port80Policy Port80Policy
    {
        get
        {
            lock (_sync)
            {
                return ServerTlsSettingsStore.ParsePort80Policy(_settings.Port80Policy);
            }
        }
    }

    /// <summary>Whether the process actually bound a port-80 listener.</summary>
    public bool Port80Listening
    {
        get
        {
            lock (_sync)
            {
                return _port80Listening;
            }
        }
    }

    /// <summary>Records whether a port-80 listener was bound for status display.</summary>
    public void SetPort80Listening(bool listening)
    {
        lock (_sync)
        {
            _port80Listening = listening;
        }
    }

    /// <summary>Leaf certificate used as Kestrel's initial web-track certificate.</summary>
    public X509Certificate2 GetWebServerCertificate()
    {
        lock (_sync)
        {
            return (_webBinding ?? _selfSignedBinding
                ?? throw new InvalidOperationException("TLS is not enabled for this server."))
                .Certificate.ServerCertificate;
        }
    }

    /// <summary>Certificate context (with chain) used for each new web TLS connection.</summary>
    public SslStreamCertificateContext GetWebCertificateContext() =>
        SnapshotBinding(web: true).Context;

    /// <summary>Leaf certificate used as Kestrel's initial private-track certificate.</summary>
    public X509Certificate2 GetPrivateServerCertificate() =>
        SnapshotBinding(web: false).Certificate.ServerCertificate;

    /// <summary>Certificate context (with chain) used for every private TLS connection.</summary>
    public SslStreamCertificateContext GetPrivateCertificateContext() =>
        SnapshotBinding(web: false).Context;

    /// <summary>Builds the current sanitized TLS status.</summary>
    public ServerTlsStatusView GetStatus(string currentHost)
    {
        lock (_sync)
        {
            TlsBinding? active = _enableTls ? _webBinding : null;
            ServerTlsCertificateView? certificate = active is null
                ? null
                : BuildCertificateView(active.Certificate, _mode);
            string? caFingerprint = _selfSigned?.Status.Authority.Sha256Fingerprint;
            return new ServerTlsStatusView(
                ServerTlsSettingsStore.ToCode(_mode),
                ServerTlsSettingsStore.ToCode(ServerTlsSettingsStore.ParsePort80Policy(_settings.Port80Policy)),
                _enableTls,
                currentHost,
                certificate,
                _selfSigned is not null,
                caFingerprint,
                new BrowserTrustGuideView(ServerCertificateStore.AuthorityDownloadPath, caFingerprint),
                MapAcme(_settings.Acme),
                _port80Listening,
                _lastReloadAtUtc,
                _lastError);
        }
    }

    /// <summary>
    /// Validates and imports a public certificate, then hot-swaps the web track.
    /// Validation failures and persistence failures leave the previous certificate active.
    /// </summary>
    public async Task<ServerTlsActionResultView> ImportPublicAsync(
        PublicCertificateImportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Kind == ServerCertificateKind.SelfSigned)
        {
            throw new CertificateException(
                CertificateError.InvalidRequest,
                "自签证书不使用公开证书导入。");
        }

        PublicCertificateMaterial material = _store.ValidatePublicCertificate(request);
        ServerTlsCertificate newCertificate = _store.BuildPublicTlsCertificate(material);
        TlsBinding newBinding;
        try
        {
            newBinding = new TlsBinding(newCertificate);
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidOperationException)
        {
            newCertificate.Dispose();
            throw new CertificateException(
                CertificateError.InvalidRequest,
                "证书无法用于 TLS 服务：" + ex.Message,
                ex);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        bool moved = false;
        try
        {
            ServerTlsSettings previousSettings = ServerTlsSettingsStore.Clone(_settings);
            (byte[]? previousFullChain, byte[]? previousKey) = _store.ReadPublicFilesSnapshot();
            string? previousFingerprint = _public?.Status.Server.Sha256Fingerprint;
            ServerTlsSettings updated = ServerTlsSettingsStore.Clone(_settings);
            updated.CertificateMode = ServerTlsSettingsStore.ToCode(request.Kind);

            try
            {
                await _store.WritePublicCertificateAsync(material, cancellationToken).ConfigureAwait(false);
                await _settingsStore.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
                lock (_sync)
                {
                    if (_public is not null && !ReferenceEquals(_public, newCertificate))
                    {
                        _retired.Add(_public);
                    }

                    _public = newCertificate;
                    _publicBinding = newBinding;
                    _webBinding = newBinding;
                    _mode = request.Kind;
                    _settings = updated;
                    _lastReloadAtUtc = DateTimeOffset.UtcNow;
                    _lastError = null;
                    moved = true;
                }

                string fingerprint = newCertificate.Status.Server.Sha256Fingerprint;
                string message = BuildImportMessage(request.Kind, previousFingerprint, fingerprint);
                return new ServerTlsActionResultView(
                    GetStatus(request.ExpectedHost),
                    message,
                    previousFingerprint,
                    Reloaded: _enableTls);
            }
            catch (Exception ex) when (ex is IOException
                or UnauthorizedAccessException
                or CryptographicException
                or CertificateException)
            {
                try
                {
                    await _store.RestorePublicFilesAsync(previousFullChain, previousKey, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception restoreError) when (restoreError is IOException or UnauthorizedAccessException)
                {
                    // Best effort rollback; the old in-memory certificate is still serving.
                }

                try
                {
                    await _settingsStore.SaveAsync(previousSettings, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception restoreError) when (restoreError is IOException or UnauthorizedAccessException)
                {
                }

                string failureMessage = "证书保存失败，已回滚并继续使用原证书：" + ex.Message;
                lock (_sync)
                {
                    _lastError = failureMessage;
                }

                throw ex as CertificateException
                    ?? new CertificateException(CertificateError.StoreFailure, failureMessage, ex);
            }
        }
        finally
        {
            if (!moved)
            {
                newCertificate.Dispose();
            }

            _gate.Release();
        }
    }

    /// <summary>Switches the web track back to the local self-signed certificate.</summary>
    public async Task<ServerTlsActionResultView> ActivateSelfSignedAsync(
        string currentHost,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string? previousFingerprint;
            TlsBinding binding = _selfSignedBinding
                ?? throw new CertificateException(
                    CertificateError.NotFound,
                    "自签证书不可用，请先运行 `NyanDesk.Server cert generate`。");
            ServerTlsSettings updated = ServerTlsSettingsStore.Clone(_settings);
            updated.CertificateMode = ServerTlsSettingsStore.ModeSelfSigned;
            try
            {
                await _settingsStore.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
                lock (_sync)
                {
                    previousFingerprint = _webBinding?.Certificate.Status.Server.Sha256Fingerprint;
                    _settings = updated;
                    _mode = ServerCertificateKind.SelfSigned;
                    _webBinding = binding;
                    _lastReloadAtUtc = DateTimeOffset.UtcNow;
                    _lastError = null;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new CertificateException(
                    CertificateError.StoreFailure,
                    "切换证书失败，已保留当前证书：" + ex.Message,
                    ex);
            }

            bool changed = !string.Equals(previousFingerprint, binding.Certificate.Status.Server.Sha256Fingerprint, StringComparison.Ordinal);
            string message = changed ? "已切换为自签证书。" : "当前已使用自签证书。";
            return new ServerTlsActionResultView(
                GetStatus(currentHost),
                message,
                previousFingerprint,
                Reloaded: changed && _enableTls);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Persists the port-80 policy (redirect only or off).</summary>
    public async Task<ServerTlsStatusView> UpdatePort80PolicyAsync(
        string policyCode,
        string currentHost,
        CancellationToken cancellationToken = default)
    {
        string normalized = policyCode?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalized is not (ServerTlsSettingsStore.Port80Redirect or ServerTlsSettingsStore.Port80Off))
        {
            throw new CertificateException(
                CertificateError.InvalidRequest,
                "80 端口策略只能是 redirect 或 off。");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ServerTlsSettings updated = ServerTlsSettingsStore.Clone(_settings);
            updated.Port80Policy = normalized;
            ServerTlsSettings previous = ServerTlsSettingsStore.Clone(_settings);
            try
            {
                await _settingsStore.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
                lock (_sync)
                {
                    _settings = updated;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try
                {
                    await _settingsStore.SaveAsync(previous, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception restoreError) when (restoreError is IOException or UnauthorizedAccessException)
                {
                }

                throw new CertificateException(
                    CertificateError.StoreFailure,
                    "80 端口策略保存失败：" + ex.Message,
                    ex);
            }

            return GetStatus(currentHost);
        }
        finally
        {
            _gate.Release();
        }
    }

    private TlsBinding SnapshotBinding(bool web)
    {
        lock (_sync)
        {
            TlsBinding? binding = web
                ? (_webBinding ?? _selfSignedBinding)
                : (_selfSignedBinding ?? _webBinding);
            return binding ?? throw new InvalidOperationException("TLS is not enabled for this server.");
        }
    }

    private static ServerTlsCertificateView BuildCertificateView(
        ServerTlsCertificate certificate,
        ServerCertificateKind mode)
    {
        CertificateSubjectInfo server = certificate.Status.Server;
        bool isPublic = mode != ServerCertificateKind.SelfSigned;
        IReadOnlyList<string> chainFingerprints = isPublic
            ? [.. certificate.ChainCertificates.Select(CertificateInspection.GetFingerprint)]
            : [];
        return new ServerTlsCertificateView(
            server.Subject,
            server.Issuer,
            server.Sha256Fingerprint,
            server.SerialNumber,
            server.NotBeforeUtc,
            server.NotAfterUtc,
            server.DnsNames,
            server.IpAddresses,
            chainFingerprints,
            ChainComplete: true,
            RootTrustedByOs: isPublic && certificate.RootTrustedByOs);
    }

    private static ServerAcmeReservedView MapAcme(AcmeReservedSettings settings) =>
        new(
            Enabled: false,
            settings.Email,
            [.. settings.Domains],
            settings.DirectoryUrl,
            settings.Challenge);

    private static string BuildImportMessage(
        ServerCertificateKind kind,
        string? previousFingerprint,
        string fingerprint)
    {
        string label = kind == ServerCertificateKind.PublicIp ? "公开证书（IP 版）" : "公开证书（域名版）";
        if (!string.IsNullOrEmpty(previousFingerprint) &&
            !string.Equals(previousFingerprint, fingerprint, StringComparison.Ordinal))
        {
            return $"已导入{label}并热加载（{Short(previousFingerprint)} → {Short(fingerprint)}）。";
        }

        return $"已导入{label}并热加载（{Short(fingerprint)}）。";
    }

    private static string Short(string fingerprint) =>
        fingerprint.Length <= 16 ? fingerprint.ToLowerInvariant() : fingerprint[..16].ToLowerInvariant();

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_sync)
        {
            _selfSigned?.Dispose();
            _public?.Dispose();
            foreach (ServerTlsCertificate certificate in _retired)
            {
                certificate.Dispose();
            }

            _retired.Clear();
            _selfSigned = null;
            _public = null;
            _selfSignedBinding = null;
            _publicBinding = null;
            _webBinding = null;
        }

        _gate.Dispose();
    }

    private sealed class TlsBinding
    {
        public TlsBinding(ServerTlsCertificate certificate)
        {
            Certificate = certificate;
            var additional = new X509Certificate2Collection();
            foreach (X509Certificate2 chainCertificate in certificate.ChainCertificates)
            {
                if (!CertificateInspection.IsSelfSignedRootCa(chainCertificate))
                {
                    additional.Add(chainCertificate);
                }
            }

            Context = SslStreamCertificateContext.Create(
                certificate.ServerCertificate,
                additional,
                offline: true);
        }

        public ServerTlsCertificate Certificate { get; }

        public SslStreamCertificateContext Context { get; }
    }
}
