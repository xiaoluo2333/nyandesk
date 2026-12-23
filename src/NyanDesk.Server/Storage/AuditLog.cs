using Npgsql;
using NyanDesk.Server.Admin;

namespace NyanDesk.Server.Storage;

/// <summary>
/// Wraps <see cref="IAuditStore"/> so a failing database can never turn a
/// successful control-plane request into an error. Failures are logged and the
/// request continues.
/// </summary>
public sealed class AuditLog
{
    private readonly IAuditStore _store;
    private readonly AdminLogHub _hub;
    private readonly ILogger<AuditLog> _logger;

    /// <summary>Creates the wrapper over <paramref name="store"/>.</summary>
    public AuditLog(IAuditStore store, AdminLogHub hub, ILogger<AuditLog> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(logger);
        _store = store;
        _hub = hub;
        _logger = logger;
    }

    /// <summary>Appends an event, logging and swallowing sink failures, then pushes it to admin log pages.</summary>
    public async Task TryWriteAsync(AuditEvent auditEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);

        try
        {
            await _store.WriteAsync(auditEvent, cancellationToken).ConfigureAwait(false);
            _hub.Publish(auditEvent);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or NpgsqlException or TimeoutException or
            InvalidOperationException or OperationCanceledException)
        {
            _logger.LogWarning(ex, "Audit event {Kind} could not be persisted.", auditEvent.Kind);
        }
    }
}
