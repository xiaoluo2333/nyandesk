using System.Text.Json;
using Xunit.Abstractions;

namespace NyanDesk.Ipc.Tests;

/// <summary>
/// Transport-agnostic integration tests. Windows uses named pipes, Linux uses
/// Unix domain sockets; the framing, handshake and dispatch must behave the same.
/// </summary>
public sealed class IpcChannelIntegrationTests
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    private readonly ITestOutputHelper _output;

    public IpcChannelIntegrationTests(ITestOutputHelper output) => _output = output;

    private static IpcServerEndpoint NewEndpoint()
    {
        string name = "nyandesk-test-" + Guid.NewGuid().ToString("N");
        if (OperatingSystem.IsWindows())
        {
            return IpcServerEndpoint.ForNamedPipe(name);
        }

        string directory = Path.Combine(Path.GetTempPath(), "nyandesk-ipc-tests");
        return IpcServerEndpoint.ForUnixSocket(Path.Combine(directory, name + ".sock"));
    }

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

        public ValueTask<ServerTlsResultPayload> ServerTlsAsync(
            ServerTlsRequestPayload request,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(new ServerTlsResultPayload(
                true,
                200,
                "{\"mode\":\"self_signed\",\"port80Policy\":\"redirect\"}",
                null,
                null));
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

        public ValueTask<ServerTlsResultPayload> ServerTlsAsync(
            ServerTlsRequestPayload request,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("server TLS is unavailable");
    }

    [Fact]
    public async Task Client_CanQueryIdentityAndPing()
    {
        IpcServerEndpoint endpoint = NewEndpoint();
        var expected = new IdentityResultPayload("123456789", "cHVibGlj", new string('a', 64), 0);
        var handler = new FixedHandler(expected);

        await using var server = new IpcServer(endpoint, handler, _output.WriteLine);
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(endpoint, ConnectTimeout);
        IdentityResultPayload identity = await client.GetIdentityAsync();
        await client.PingAsync();

        Assert.Equal(expected, identity);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Client_CanLoginAndLogout()
    {
        IpcServerEndpoint endpoint = NewEndpoint();
        await using var server = new IpcServer(
            endpoint,
            new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(endpoint, ConnectTimeout);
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
        IpcServerEndpoint endpoint = NewEndpoint();
        await using var server = new IpcServer(
            endpoint,
            new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(endpoint, ConnectTimeout);
        IpcRemoteException ex = await Assert.ThrowsAsync<IpcRemoteException>(() =>
            client.ServerKeyLoginAsync("https://example.com", "short"));

        Assert.Equal(IpcErrorCodes.ServerKeyInvalid, ex.Code);
    }

    [Fact]
    public async Task Client_ReceivesStructuredErrorForUnknownType()
    {
        IpcServerEndpoint endpoint = NewEndpoint();
        await using var server = new IpcServer(
            endpoint,
            new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(endpoint, ConnectTimeout);
        IpcMessage response = await client.SendAsync((IpcMessageType)0x55, ReadOnlyMemory<byte>.Empty);

        Assert.Equal(IpcMessageType.Error, response.Type);
        IpcErrorPayload? error = JsonSerializer.Deserialize(
            response.Payload,
            IpcJsonContext.Default.IpcErrorPayload);
        Assert.NotNull(error);
        Assert.Equal(IpcErrorCodes.UnsupportedMessage, error.Code);
    }

    [Fact]
    public async Task Client_ReceivesIdentityUnavailableError()
    {
        IpcServerEndpoint endpoint = NewEndpoint();
        await using var server = new IpcServer(endpoint, new ThrowingHandler());
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(endpoint, ConnectTimeout);
        IpcRemoteException ex = await Assert.ThrowsAsync<IpcRemoteException>(() => client.GetIdentityAsync());

        Assert.Equal(IpcErrorCodes.IdentityUnavailable, ex.Code);
    }

    [Fact]
    public async Task Client_ReceivesServerLoginUnavailableError()
    {
        IpcServerEndpoint endpoint = NewEndpoint();
        await using var server = new IpcServer(endpoint, new ThrowingHandler());
        server.Start();

        await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(endpoint, ConnectTimeout);
        IpcRemoteException ex = await Assert.ThrowsAsync<IpcRemoteException>(() =>
            client.GetServerLoginStateAsync());

        Assert.Equal(IpcErrorCodes.ServerLoginUnavailable, ex.Code);
    }

    [Fact]
    public async Task Server_HandlesConcurrentClients()
    {
        IpcServerEndpoint endpoint = NewEndpoint();
        var expected = new IdentityResultPayload("987654321", "cHVi", new string('b', 64), 3);
        await using var server = new IpcServer(endpoint, new FixedHandler(expected));
        server.Start();

        await using IpcClientConnection first = await IpcClientConnection.ConnectAsync(endpoint, ConnectTimeout);
        await using IpcClientConnection second = await IpcClientConnection.ConnectAsync(endpoint, ConnectTimeout);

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
        IpcServerEndpoint endpoint = NewEndpoint();
        await Assert.ThrowsAnyAsync<Exception>(async () =>
            await IpcClientConnection.ConnectAsync(endpoint, TimeSpan.FromMilliseconds(250)));
    }

    [Fact]
    public async Task Server_StopAsyncIsIdempotent()
    {
        IpcServerEndpoint endpoint = NewEndpoint();
        var server = new IpcServer(endpoint, new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        server.Start();
        await server.StopAsync();
        await server.StopAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task Server_RemovesSocketOnStop()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        IpcServerEndpoint endpoint = NewEndpoint();
        var server = new IpcServer(endpoint, new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        server.Start();
        string socketPath = endpoint.UnixSocketPath!;
        Assert.True(File.Exists(socketPath));

        await server.DisposeAsync();
        Assert.False(File.Exists(socketPath));
    }

    [Fact]
    public async Task Server_RestrictsSocketPermissions()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        IpcServerEndpoint endpoint = NewEndpoint();
        await using var server = new IpcServer(
            endpoint,
            new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        server.Start();

        string socketPath = endpoint.UnixSocketPath!;
        UnixFileMode socketMode = File.GetUnixFileMode(socketPath);
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite,
            socketMode & (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead
                | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite));

        string? directory = Path.GetDirectoryName(socketPath);
        Assert.NotNull(directory);
        UnixFileMode directoryMode = File.GetUnixFileMode(directory);
        Assert.Equal(UnixFileMode.None, directoryMode & (UnixFileMode.OtherRead | UnixFileMode.OtherWrite
            | UnixFileMode.OtherExecute));
    }

    [Fact]
    public async Task Server_RejectsSecondInstanceOnSameSocket()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        IpcServerEndpoint endpoint = NewEndpoint();
        await using var server = new IpcServer(
            endpoint,
            new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        server.Start();

        var second = new IpcServer(
            endpoint,
            new FixedHandler(new IdentityResultPayload("1", "cA", "f", 0)));
        try
        {
            Assert.ThrowsAny<Exception>(second.Start);
        }
        finally
        {
            await second.DisposeAsync();
        }
    }
}
