using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NyanDesk.Ipc;

namespace NyanDesk.Service;

/// <summary>Starts and stops the local IPC channel with the service lifetime.</summary>
public sealed class IpcServerHostedService : IHostedService
{
    private readonly IpcServer _server;
    private readonly ILogger<IpcServerHostedService> _logger;

    public IpcServerHostedService(IpcServer server, ILogger<IpcServerHostedService> logger)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(logger);
        _server = server;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _server.Start();
        _logger.LogInformation(
            "Local IPC channel started ({Transport}).",
            _server.Endpoint.UnixSocketPath ?? _server.Endpoint.Name);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _server.StopAsync().ConfigureAwait(false);
        _logger.LogInformation("Local IPC channel stopped.");
    }
}
