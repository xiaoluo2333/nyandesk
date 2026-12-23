using System.Security.Cryptography;
using System.Text;

namespace NyanDesk.Server.Crypto;

/// <summary>Outcome of server-key initialization.</summary>
/// <param name="Created">True when this call created the key.</param>
/// <param name="PlaintextKey">Plaintext key, returned only by the creating call.</param>
public sealed record ServerKeyInitialization(bool Created, string? PlaintextKey);

/// <summary>
/// Process-wide holder for the server key. The key lives encrypted in
/// <c>.xlkey</c> and is decrypted once at startup; the plaintext is kept in memory
/// and never written to disk or logged.
/// </summary>
public sealed class AdminKeyStore : IDisposable
{
    private readonly ServerOptions _options;
    private readonly ILogger<AdminKeyStore> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _serverKey;
    private bool _disposed;

    /// <summary>Creates the store for <paramref name="options"/>.</summary>
    public AdminKeyStore(ServerOptions options, ILogger<AdminKeyStore> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Ensures a key is present: loads and decrypts <c>.xlkey</c>, or installs a new
    /// key. A generated key is returned exactly once so the caller can print it.
    /// </summary>
    public async Task<ServerKeyInitialization> EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (Volatile.Read(ref _serverKey) is not null)
        {
            return new ServerKeyInitialization(false, null);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_serverKey is not null)
            {
                return new ServerKeyInitialization(false, null);
            }

            XlKeyContent? existing = await XlKeyStore
                .TryLoadAsync(_options.DataDirectory, cancellationToken)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                _serverKey = existing.ServerKey;
                _logger.LogInformation(
                    "Loaded the encrypted server key from {Path}.",
                    XlKeyStore.GetPath(_options.DataDirectory));
                return new ServerKeyInitialization(false, null);
            }

            if (File.Exists(ServerDataLayout.GetAdminKeyFilePath(_options.DataDirectory)))
            {
                throw new InvalidOperationException(
                    "A legacy admin-key.json was found without an encrypted .xlkey file. " +
                    "Run 'NyanDesk.Server secret reset --data-dir <path>' to install a new server key.");
            }

            string key = _options.ServerKey ?? ServerKeyGenerator.Generate();
            XlKeyContent created = await XlKeyStore
                .CreateAsync(_options.DataDirectory, key, cancellationToken)
                .ConfigureAwait(false);

            _serverKey = created.ServerKey;
            _logger.LogInformation(
                "Persisted an encrypted server key in {Path}.",
                XlKeyStore.GetPath(_options.DataDirectory));
            return new ServerKeyInitialization(true, key);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Rotates the server key: deletes the old encrypted container, installs a newly
    /// generated key and updates the in-memory copy. The plaintext is returned once
    /// for the caller to display; it is never logged.
    /// </summary>
    public async Task<XlKeyContent> ResetAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            XlKeyContent content = await XlKeyStore
                .ResetAsync(_options.DataDirectory, cancellationToken)
                .ConfigureAwait(false);
            Volatile.Write(ref _serverKey, content.ServerKey);
            _logger.LogWarning(
                "The server key was reset and persisted to {Path}.",
                XlKeyStore.GetPath(_options.DataDirectory));
            return content;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Compares a candidate key with the decrypted key in constant time.</summary>
    public async Task<bool> VerifyAsync(string? candidate, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        string? key = Volatile.Read(ref _serverKey);
        if (key is null)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(candidate),
            Encoding.UTF8.GetBytes(key));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }
}
