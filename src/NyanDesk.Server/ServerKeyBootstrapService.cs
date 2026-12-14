namespace NyanDesk.Server;

/// <summary>
/// Installs the server key on first start and prints it once. Later starts find the
/// persisted hash and print nothing.
/// </summary>
public sealed class ServerKeyBootstrapService : IHostedService
{
    private const string Rule = "================================================================";

    private readonly Crypto.AdminKeyStore _adminKeys;
    private readonly ILogger<ServerKeyBootstrapService> _logger;

    /// <summary>Creates the hosted service.</summary>
    public ServerKeyBootstrapService(Crypto.AdminKeyStore adminKeys, ILogger<ServerKeyBootstrapService> logger)
    {
        ArgumentNullException.ThrowIfNull(adminKeys);
        ArgumentNullException.ThrowIfNull(logger);
        _adminKeys = adminKeys;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        Crypto.ServerKeyInitialization initialization = await _adminKeys
            .EnsureInitializedAsync(cancellationToken)
            .ConfigureAwait(false);

        if (initialization.PlaintextKey is null)
        {
            _logger.LogInformation("Server key already initialized; it is not printed again.");
            return;
        }

        PrintKey(initialization.PlaintextKey);
        _logger.LogWarning(
            "A new server key was generated and printed once. Store it now; it cannot be recovered.");
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static void PrintKey(string key)
    {
        Console.Out.WriteLine(Rule);
        Console.Out.WriteLine(" NyanDesk server key - shown once, store it securely now");
        Console.Out.WriteLine(" " + key);
        Console.Out.WriteLine(Rule);
        Console.Out.Flush();
    }
}
