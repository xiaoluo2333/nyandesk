using System.IO.Pipes;
using System.Text;

namespace NyanDesk.Desktop.Services;

/// <summary>
/// Single-instance guard for the desktop shell. The first instance owns a local
/// mutex and a current-user activation pipe; later instances forward their
/// protocol argument and exit.
/// </summary>
public sealed class SingleInstanceService : IAsyncDisposable
{
    private const string MutexName = @"Local\NyanDesk.Desktop.v1";
    private const string ActivationPipeName = "NyanDesk.Desktop.Activate.v1";

    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cts = new();
    private Task? _listener;
    private bool _disposed;

    private SingleInstanceService(Mutex mutex) => _mutex = mutex;

    /// <summary>Raised on a background thread when another instance requests activation.</summary>
    public event Action<string?>? ActivationReceived;

    /// <summary>Returns the guard when this is the first instance, otherwise <c>null</c>.</summary>
    public static SingleInstanceService? TryAcquire()
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            return null;
        }

        return new SingleInstanceService(mutex);
    }

    /// <summary>Notifies the already running instance. Failures are ignored.</summary>
    public static void SignalExisting(string? argument)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", ActivationPipeName, PipeDirection.Out);
            client.Connect(1000);
            using var writer = new StreamWriter(client, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            writer.WriteLine(argument ?? string.Empty);
            writer.Flush();
        }
        catch (IOException)
        {
        }
        catch (TimeoutException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Starts listening for activation requests.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _listener ??= Task.Run(() => ListenAsync(_cts.Token));
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    ActivationPipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8);
                string? line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                ActivationReceived?.Invoke(string.IsNullOrWhiteSpace(line) ? null : line);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();
        if (_listener is not null)
        {
            try
            {
                await _listener.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _cts.Dispose();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
