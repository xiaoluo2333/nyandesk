using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol;
using NyanDesk.Server.Endpoints;
using NyanDesk.Server.Http;

namespace NyanDesk.Server.Tests;

/// <summary>In-process server host used by the tests.</summary>
internal sealed class ServerTestHost : IAsyncDisposable
{
    internal const string LoopbackEphemeralUrl = "http://127.0.0.1:0";

    internal static readonly string TestServerKey =
        "NyanDesk@Test-2026-" + new string('x', 114 - "NyanDesk@Test-2026-".Length);

    private ServerTestHost(WebApplication app, HttpClient client, string baseAddress, ServerOptions options)
    {
        App = app;
        Client = client;
        BaseAddress = baseAddress;
        Options = options;
    }

    internal WebApplication App { get; }

    internal HttpClient Client { get; }

    internal string BaseAddress { get; }

    internal ServerOptions Options { get; }

    internal string DataDirectory => Options.DataDirectory;

    internal static ServerOptions CreateOptions(string dataDirectory) => new()
    {
        DataDirectory = dataDirectory,
        Version = "0.0.0-test",
        Urls = [LoopbackEphemeralUrl],
        ServerKey = TestServerKey,
    };

    internal static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "nyandesk-server-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    internal static async Task<ServerTestHost> StartAsync(ServerOptions? options = null)
    {
        ServerOptions effective = options ?? CreateOptions(CreateTempDirectory());
        WebApplication app = NyanDeskServer.Build(effective);
        await app.StartAsync();

        string baseAddress = app.Urls.First();
        var client = new HttpClient(new HttpClientHandler { UseCookies = false })
        {
            BaseAddress = new Uri(baseAddress),
            Timeout = TimeSpan.FromSeconds(60),
        };

        return new ServerTestHost(app, client, baseAddress, effective);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.StopAsync().ConfigureAwait(false);
        await App.DisposeAsync().ConfigureAwait(false);

        try
        {
            if (Directory.Exists(DataDirectory))
            {
                Directory.Delete(DataDirectory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Helpers that build signed control requests and nd/1 frames.</summary>
internal static class TestProtocol
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static HttpRequestMessage CreateSignedRequest(
        HttpMethod method,
        string path,
        DeviceIdentity identity,
        object body,
        long? timestampOverride = null)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(body, Json);
        long timestamp = timestampOverride ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        byte[] signature = DeviceRequestSignature.Sign(identity, method.Method, path, timestamp, payload);

        var content = new ByteArrayContent(payload);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

        var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Add(
            DeviceRequestSignature.DeviceHeader,
            DeviceRequestSignature.EncodePublicKey(identity.PublicKey));
        request.Headers.Add(
            DeviceRequestSignature.TimestampHeader,
            timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.Add(
            DeviceRequestSignature.SignatureHeader,
            DeviceRequestSignature.EncodeSignature(signature));
        return request;
    }

    internal static Task<HttpResponseMessage> RegisterAsync(HttpClient client, DeviceIdentity identity) =>
        client.SendAsync(CreateSignedRequest(
            HttpMethod.Post,
            DeviceEndpoints.RegisterPath,
            identity,
            new { collisionCounter = identity.CollisionCounter, deviceName = "office-pc", platform = "linux" }));

    internal static Task<HttpResponseMessage> LoginAsync(
        HttpClient client,
        DeviceIdentity identity,
        string deviceCode,
        string serverKey) =>
        client.SendAsync(CreateSignedRequest(
            HttpMethod.Post,
            DeviceEndpoints.ServerKeyPath,
            identity,
            new { serverKey, deviceCode }));

    internal static async Task<DeviceRegistrationResponse> ReadRegistrationAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        DeviceRegistrationResponse? body = await response.Content.ReadFromJsonAsync<DeviceRegistrationResponse>(Json);
        Assert.NotNull(body);
        return body;
    }

    internal static async Task<ErrorEnvelope> ReadErrorAsync(HttpResponseMessage response)
    {
        ErrorEnvelope? body = await response.Content.ReadFromJsonAsync<ErrorEnvelope>(Json);
        Assert.NotNull(body);
        return body;
    }

    internal static async Task<(DeviceIdentity Identity, string DeviceCode, string Token)> CreateLoggedInDeviceAsync(
        ServerTestHost host,
        CancellationToken cancellationToken = default)
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        using HttpResponseMessage registration = await RegisterAsync(host.Client, identity).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        string deviceCode = identity.DeviceCode.ToCompactString();
        using HttpResponseMessage login = await LoginAsync(
            host.Client,
            identity,
            deviceCode,
            ServerTestHost.TestServerKey).ConfigureAwait(false);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        ServerKeyLoginResponse? body = await login.Content
            .ReadFromJsonAsync<ServerKeyLoginResponse>(Json, cancellationToken)
            .ConfigureAwait(false);

        Assert.NotNull(body);
        return (identity, deviceCode, body.Token);
    }

    internal static async Task<ClientWebSocket> ConnectSignalAsync(
        ServerTestHost host,
        string token,
        bool useHeader,
        CancellationToken cancellationToken = default)
    {
        string socketUri = string.Concat(
            host.BaseAddress.Replace("http://", "ws://", StringComparison.Ordinal),
            ProtocolConstants.SignalPath);

        var socket = new ClientWebSocket();
        if (useHeader)
        {
            socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
        }
        else
        {
            socketUri = string.Concat(socketUri, "?token=", Uri.EscapeDataString(token));
        }

        await socket.ConnectAsync(new Uri(socketUri), cancellationToken).ConfigureAwait(false);
        return socket;
    }

    internal static async Task SendHelloAsync(
        ClientWebSocket socket,
        string deviceCode,
        string protocol = ProtocolConstants.VersionLabel,
        string role = "controller",
        CancellationToken cancellationToken = default)
    {
        var hello = new SignalHelloPayload(protocol, deviceCode, role, "unused");
        await SendFrameAsync(
            socket,
            FrameType.Hello,
            ControlMessageCodec.Create(ControlMessageTypes.SignalHello, hello),
            cancellationToken).ConfigureAwait(false);
    }

    internal static async Task SendFrameAsync(
        ClientWebSocket socket,
        FrameType type,
        ControlMessage message,
        CancellationToken cancellationToken = default)
    {
        byte[] payload = ControlMessageCodec.Serialize(message);
        byte[] frame = ProtocolFrameCodec.Encode(type, payload, sessionId: 0, sequence: 1);
        await socket
            .SendAsync(new ArraySegment<byte>(frame), WebSocketMessageType.Binary, endOfMessage: true, cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task<ProtocolFrame> ReceiveFrameAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken = default)
    {
        byte[] buffer = new byte[16 * 1024];
        using var message = new MemoryStream();

        while (true)
        {
            WebSocketReceiveResult result = await socket
                .ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken)
                .ConfigureAwait(false);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new InvalidOperationException("The server closed the socket before sending a frame.");
            }

            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return ProtocolFrameCodec.Decode(message.ToArray());
            }
        }
    }

    internal static async Task<ControlMessage> ReceiveControlAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken = default)
    {
        ProtocolFrame frame = await ReceiveFrameAsync(socket, cancellationToken).ConfigureAwait(false);
        return ControlMessageCodec.Deserialize(frame.Payload);
    }
}
