using System.Runtime.Versioning;
using Xunit.Abstractions;

namespace NyanDesk.Ipc.Tests;

[SupportedOSPlatform("windows")]
public sealed class IpcPipeIntegrationTests
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    private readonly ITestOutputHelper _output;

    public IpcPipeIntegrationTests(ITestOutputHelper output) => _output = output;

    private static string NewPipeName() => "nyandesk-test-" + Guid.NewGuid().ToString("N");

    private sealed class FixedHandler(IdentityResultPayload payload) : IIpcRequestHandler
    {
        public int Calls { get; private set; }

        public ValueTask<IdentityResultPayload> GetIdentityAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult(payload);
        }
    }

    private sealed class ThrowingHandler : IIpcRequestHandler
    {
        public ValueTask<IdentityResultPayload> GetIdentityAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("identity store is unavailable");
    }

    [Fact]
    public async Task Client_CanQueryIdentityAndPing()
    {
        string pipeName = NewPipeName();
        var expected = new IdentityResultPayload("123456789", "cHVibGlj", new string('a', 64), 0);
        var handler = new FixedHandler(expected);

        await using var server = new IpcPipeServer(pipeName, handler, _output.WriteLine);
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(pipeName, ConnectTimeout);
        IdentityResultPayload identity = await client.GetIdentityAsync();
        await client.PingAsync();

        Assert.Equal(expected, identity);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Client_ReceivesStructuredErrorForUnknownType()
    {
        string pipeName = NewPipeName();
        await using var server = new IpcPipeServer(
            pipeName,
            new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(pipeName, ConnectTimeout);
        IpcMessage response = await client.SendAsync((IpcMessageType)0x55, ReadOnlyMemory<byte>.Empty);

        Assert.Equal(IpcMessageType.Error, response.Type);
        IpcErrorPayload? error = System.Text.Json.JsonSerializer.Deserialize(
            response.Payload,
            IpcJsonContext.Default.IpcErrorPayload);
        Assert.NotNull(error);
        Assert.Equal(IpcErrorCodes.UnsupportedMessage, error.Code);
    }

    [Fact]
    public async Task Client_ReceivesIdentityUnavailableError()
    {
        string pipeName = NewPipeName();
        await using var server = new IpcPipeServer(pipeName, new ThrowingHandler());
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(pipeName, ConnectTimeout);
        IpcRemoteException ex = await Assert.ThrowsAsync<IpcRemoteException>(() => client.GetIdentityAsync());

        Assert.Equal(IpcErrorCodes.IdentityUnavailable, ex.Code);
    }

    [Fact]
    public async Task Server_HandlesConcurrentClients()
    {
        string pipeName = NewPipeName();
        var expected = new IdentityResultPayload("987654321", "cHVi", new string('b', 64), 3);
        await using var server = new IpcPipeServer(pipeName, new FixedHandler(expected));
        server.Start();

        await using IpcClientConnection first = await IpcClientConnection.ConnectAsync(pipeName, ConnectTimeout);
        await using IpcClientConnection second = await IpcClientConnection.ConnectAsync(pipeName, ConnectTimeout);

        Task<IdentityResultPayload>[] queries =
        [
            first.GetIdentityAsync(),
            second.GetIdentityAsync(),
        ];
        IdentityResultPayload[] results = await Task.WhenAll(queries);

        Assert.All(results, result => Assert.Equal(expected, result));
    }

    [Fact]
    public async Task Client_ConnectFailsWhenServerIsNotRunning()
    {
        string pipeName = NewPipeName();
        await Assert.ThrowsAnyAsync<Exception>(async () =>
            await IpcClientConnection.ConnectAsync(pipeName, TimeSpan.FromMilliseconds(250)));
    }

    [Fact]
    public async Task Server_StopAsyncIsIdempotent()
    {
        string pipeName = NewPipeName();
        var server = new IpcPipeServer(pipeName, new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        server.Start();
        await server.StopAsync();
        await server.StopAsync();
        await server.DisposeAsync();
    }
}
