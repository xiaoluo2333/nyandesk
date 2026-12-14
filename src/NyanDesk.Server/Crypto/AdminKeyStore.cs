namespace NyanDesk.Server.Crypto;

/// <summary>
/// Process-wide cache of the server key record. Loads it lazily, generates it on
/// first start and never stores or logs the plaintext beyond the single caller
/// that is allowed to print it.
/// </summary>
public sealed class AdminKeyStore : IDisposable
{
    private readonly ServerOptions _options;
    private readonly ILogger<AdminKeyStore> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AdminKeyRecord? _record;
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
    /// Ensures a key is present. The returned plaintext is non-null only for the
    /// call that generated the key.
    /// </summary>
    public async Task<ServerKeyInitialization> EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (await GetRecordAsync(cancellationToken).ConfigureAwait(false) is not null)
        {
            return new ServerKeyInitialization(false, null);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_record is not null)
            {
                return new ServerKeyInitialization(false, null);
            }

            AdminKeyRecord? existing = await ServerKeyBootstrap
                .TryLoadAsync(_options.DataDirectory, cancellationToken)
                .ConfigureAwait(false);

            if (existing is not null)
            {
                _record = existing;
                return new ServerKeyInitialization(false, null);
            }

            string key = _options.ServerKey ?? ServerKeyGenerator.Generate();
            AdminKeyRecord created = await ServerKeyBootstrap
                .CreateAsync(_options.DataDirectory, key, cancellationToken)
                .ConfigureAwait(false);

            _record = created;
            _logger.LogInformation("Persisted a new server key hash in {DataDirectory}.", _options.DataDirectory);
            return new ServerKeyInitialization(true, key);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Verifies a candidate key against the stored hash.</summary>
    public async Task<bool> VerifyAsync(string? candidate, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AdminKeyRecord? record = await GetRecordAsync(cancellationToken).ConfigureAwait(false);
        return record is not null && ServerKeyBootstrap.Verify(candidate, record);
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

    private async Task<AdminKeyRecord?> GetRecordAsync(CancellationToken cancellationToken)
    {
        AdminKeyRecord? cached = Volatile.Read(ref _record);
        if (cached is not null)
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_record is null)
            {
                _record = await ServerKeyBootstrap
                    .TryLoadAsync(_options.DataDirectory, cancellationToken)
                    .ConfigureAwait(false);
            }

            return _record;
        }
        finally
        {
            _gate.Release();
        }
    }
}
