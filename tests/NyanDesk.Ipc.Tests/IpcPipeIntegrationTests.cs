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

    private static ServerLoginStatePayload LoggedOut() =>
        new(false, null, null, null, null, null, new string('d', 64));

    private sealed class FixedHandler(IdentityResultPayload payload) : IIpcRequestHandler
    {
        public int Calls { get; private set; }

        public ValueTask<IdentityResultPayload> GetIdentityAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult(payload);
        }

        public ValueTask<ServerLoginStatePayload> GetServerLoginStateAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(LoggedOut());

        public ValueTask<ServerLoginStatePayload> ServerKeyLoginAsync(
            ServerLoginRequestPayload request,
            CancellationToken cancellationToken)
        {
            if (request.ServerKey.Length < 32)
            {
                throw new IpcRemoteException(
                    IpcErrorCodes.ServerKeyInvalid,
                    "The server key is invalid.");
            }

            return ValueTask.FromResult(new ServerLoginStatePayload(
                true,
                request.ServerUrl,
                "example.com",
                "0123****CDEF",
                new string('a', 64),
                DateTimeOffset.UnixEpoch,
                new string('d', 64)));
        }

        public ValueTask<ServerLoginStatePayload> ServerLogoutAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(LoggedOut());
    }

    private sealed class ThrowingHandler : IIpcRequestHandler
    {
        public ValueTask<IdentityResultPayload> GetIdentityAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("identity store is unavailable");

        public ValueTask<ServerLoginStatePayload> GetServerLoginStateAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("server login store is unavailable");

        public ValueTask<ServerLoginStatePayload> ServerKeyLoginAsync(
            ServerLoginRequestPayload request,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("server login store is unavailable");

        public ValueTask<ServerLoginStatePayload> ServerLogoutAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("server login store is unavailable");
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
    public async Task Client_CanLoginAndLogout()
    {
        string pipeName = NewPipeName();
        await using var server = new IpcPipeServer(
            pipeName,
            new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(pipeName, ConnectTimeout);
        ServerLoginStatePayload loggedOut = await client.GetServerLoginStateAsync();
        ServerLoginStatePayload loggedIn = await client.ServerKeyLoginAsync(
            "https://example.com",
            new string('k', 32));
        ServerLoginStatePayload afterLogout = await client.ServerLogoutAsync();

        Assert.False(loggedOut.IsLoggedIn);
        Assert.True(loggedIn.IsLoggedIn);
        Assert.Equal("0123****CDEF", loggedIn.KeyMasked);
        Assert.False(afterLogout.IsLoggedIn);
    }

    [Fact]
    public async Task Client_ReceivesStructuredErrorForInvalidServerKey()
    {
        string pipeName = NewPipeName();
        await using var server = new IpcPipeServer(
            pipeName,
            new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(pipeName, ConnectTimeout);
        IpcRemoteException ex = await Assert.ThrowsAsync<IpcRemoteException>(() =>
            client.ServerKeyLoginAsync("https://example.com", "short"));

        Assert.Equal(IpcErrorCodes.ServerKeyInvalid, ex.Code);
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
    public async Task Client_ReceivesServerLoginUnavailableError()
    {
        string pipeName = NewPipeName();
        await using var server = new IpcPipeServer(pipeName, new ThrowingHandler());
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(pipeName, ConnectTimeout);
        IpcRemoteException ex = await Assert.ThrowsAsync<IpcRemoteException>(() =>
            client.GetServerLoginStateAsync());

        Assert.Equal(IpcErrorCodes.ServerLoginUnavailable, ex.Code);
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
