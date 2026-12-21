using System.Security.Cryptography;
using System.Text.Json;
using NyanDesk.Core.Devices;
using NyanDesk.Server.Storage;

namespace NyanDesk.Server.Devices;

/// <summary>
/// JSON-backed registry of device public keys. The file is loaded once and
/// rewritten atomically on every registration; lookups are by compact device code.
/// </summary>
public sealed class DeviceRegistry : IDeviceStore, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _filePath;
    private readonly ILogger<DeviceRegistry> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<string, DeviceRecord>? _devices;
    private bool _disposed;

    /// <summary>Creates a registry that persists to <paramref name="filePath"/>.</summary>
    public DeviceRegistry(string filePath, ILogger<DeviceRegistry> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(logger);
        _filePath = filePath;
        _logger = logger;
    }

    /// <summary>Finds a device by its compact nine-digit code.</summary>
    public async Task<DeviceRecord?> FindAsync(string deviceCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceCode);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Dictionary<string, DeviceRecord> devices = await LoadAsync(cancellationToken).ConfigureAwait(false);
            return devices.GetValueOrDefault(deviceCode);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Returns every registered device ordered by compact device code.</summary>
    public async Task<IReadOnlyList<DeviceRecord>> ListAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Dictionary<string, DeviceRecord> devices = await LoadAsync(cancellationToken).ConfigureAwait(false);
            return [.. devices.Values.OrderBy(static device => device.DeviceCode, StringComparer.Ordinal)];
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Registers a public key. Repeated registration of the same key is idempotent
    /// and keeps the original registration time.
    /// </summary>
    public async Task<DeviceRegistrationResult> RegisterAsync(
        ReadOnlyMemory<byte> publicKey,
        uint collisionCounter,
        string deviceName,
        string platform,
        CancellationToken cancellationToken = default)
    {
        if (publicKey.Length != DeviceIdentity.PublicKeySize)
        {
            throw new ArgumentException("The public key must be 32 bytes.", nameof(publicKey));
        }

        ObjectDisposedException.ThrowIf(_disposed, this);

        string encodedKey = Base64Url.Encode(publicKey.Span);
        DeviceCode code = DeviceCode.Derive(publicKey.Span, collisionCounter);
        string compactCode = code.ToCompactString();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Dictionary<string, DeviceRecord> devices = await LoadAsync(cancellationToken).ConfigureAwait(false);

            if (devices.TryGetValue(compactCode, out DeviceRecord? existing))
            {
                if (string.Equals(existing.PublicKey, encodedKey, StringComparison.Ordinal))
                {
                    return new DeviceRegistrationResult(DeviceRegistrationStatus.Existing, existing);
                }

                _logger.LogInformation("Rejected registration for device code {DeviceCode}: key collision.", compactCode);
                return new DeviceRegistrationResult(DeviceRegistrationStatus.Collision, null);
            }

            var record = new DeviceRecord
            {
                DeviceCode = compactCode,
                PublicKey = encodedKey,
                Fingerprint = Convert.ToHexStringLower(SHA256.HashData(publicKey.Span)),
                CollisionCounter = collisionCounter,
                DeviceName = deviceName,
                Platform = platform,
                RegisteredAtUtc = DateTimeOffset.UtcNow,
            };

            devices[compactCode] = record;
            await SaveAsync(devices, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Registered device {DeviceCode}.", compactCode);
            return new DeviceRegistrationResult(DeviceRegistrationStatus.Created, record);
        }
        finally
        {
            _gate.Release();
        }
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

    private async Task<Dictionary<string, DeviceRecord>> LoadAsync(CancellationToken cancellationToken)
    {
        if (_devices is not null)
        {
            return _devices;
        }

        var devices = new Dictionary<string, DeviceRecord>(StringComparer.Ordinal);
        if (File.Exists(_filePath))
        {
            byte[] json = await File.ReadAllBytesAsync(_filePath, cancellationToken).ConfigureAwait(false);
            DeviceRegistryDocument? document = JsonSerializer.Deserialize<DeviceRegistryDocument>(json, SerializerOptions);
            if (document is not null)
            {
                foreach (DeviceRecord record in document.Devices)
                {
                    devices[record.DeviceCode] = record;
                }
            }
        }

        _devices = devices;
        return devices;
    }

    private Task SaveAsync(Dictionary<string, DeviceRecord> devices, CancellationToken cancellationToken)
    {
        var document = new DeviceRegistryDocument
        {
            Devices = [.. devices.Values.OrderBy(static device => device.DeviceCode, StringComparer.Ordinal)],
        };

        byte[] json = JsonSerializer.SerializeToUtf8Bytes(document, SerializerOptions);
        return ServerDataLayout.WriteFileAtomicAsync(_filePath, json, cancellationToken);
    }
}
