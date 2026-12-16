using System.Net.WebSockets;
using NyanDesk.Server.Http;
using NyanDesk.Server.Sessions;
using NyanDesk.Server.Storage;

namespace NyanDesk.Server.Relay;

/// <summary>
/// WebSocket relay endpoint used when a direct QUIC path is unavailable. Payloads
/// are end-to-end encrypted nd/1 frames; the relay forwards them byte-for-byte.
/// </summary>
public static class RelayEndpoint
{
    /// <summary>Relay WebSocket path.</summary>
    public const string Path = "/relay";

    private const int ReceiveBufferSize = 16 * 1024;
    private const string BearerPrefix = "Bearer ";

    /// <summary>Authenticates the relay token, upgrades and runs the forwarding loop.</summary>
    public static async Task<IResult> HandleAsync(
        HttpContext context,
        RelayTokenStore relayTokens,
        RelayHub relay,
        SessionStore sessions,
        AuditLog audit,
        ILogger<RelayHub> logger)
    {
        RelayAccessToken? token = ResolveToken(context, relayTokens);
        if (token is null)
        {
            return ApiErrors.AuthenticationFailed();
        }

        DateTimeOffset now = ServerTime.UtcNow;
        if (!sessions.TryGet(token.SessionId, now, out SessionRecord? session) || session is null ||
            session.State is not (SessionState.Approved or SessionState.Active))
        {
            return ApiErrors.SessionStateConflict();
        }

        if (!context.WebSockets.IsWebSocketRequest)
        {
            return ApiErrors.InvalidRequest("websocket upgrade required");
        }

        using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        RelayJoinResult joined = relay.Join(token.SessionId, token.Role, socket);
        if (!joined.Joined)
        {
            await socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "relay full", CancellationToken.None)
                .ConfigureAwait(false);
            return Results.Empty;
        }

        logger.LogInformation(
            "Relay peer {Role} joined session {SessionId}.",
            token.Role,
            token.SessionId);

        await audit.TryWriteAsync(
            new AuditEvent(AuditKinds.RelayJoined, now, token.SessionId, token.DeviceCode, token.Role.ToString()))
            .ConfigureAwait(false);

        try
        {
            await RunAsync(socket, token, relay, logger, context.RequestAborted).ConfigureAwait(false);
        }
        finally
        {
            relay.Leave(token.SessionId, token.Role);
            logger.LogInformation(
                "Relay peer {Role} left session {SessionId}.",
                token.Role,
                token.SessionId);
            await audit.TryWriteAsync(
                new AuditEvent(
                    AuditKinds.RelayLeft,
                    ServerTime.UtcNow,
                    token.SessionId,
                    token.DeviceCode,
                    token.Role.ToString())).ConfigureAwait(false);
        }

        return Results.Empty;
    }

    private static async Task RunAsync(
        WebSocket socket,
        RelayAccessToken token,
        RelayHub relay,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[ReceiveBufferSize];
        using var message = new MemoryStream();

        while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            message.SetLength(0);
            WebSocketReceiveResult result;
            bool tooLarge = false;

            do
            {
                result = await socket
                    .ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken)
                    .ConfigureAwait(false);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await CloseAsync(socket, WebSocketCloseStatus.NormalClosure, "bye").ConfigureAwait(false);
                    return;
                }

                if (result.MessageType != WebSocketMessageType.Binary)
                {
                    await CloseAsync(socket, WebSocketCloseStatus.InvalidMessageType, "binary required")
                        .ConfigureAwait(false);
                    return;
                }

                message.Write(buffer, 0, result.Count);
                if (message.Length > RelayHub.MaxMessageBytes)
                {
                    tooLarge = true;
                    break;
                }
            }
            while (!result.EndOfMessage);

            if (tooLarge)
            {
                logger.LogInformation("Relay dropped an oversized datagram in session {SessionId}.", token.SessionId);
                await CloseAsync(socket, WebSocketCloseStatus.MessageTooBig, "too large").ConfigureAwait(false);
                return;
            }

            RelayForwardResult forwarded = await relay
                .ForwardAsync(token.SessionId, token.Role, message.ToArray(), cancellationToken)
                .ConfigureAwait(false);

            if (forwarded == RelayForwardResult.QuotaExceeded)
            {
                logger.LogInformation("Relay quota exceeded for session {SessionId}.", token.SessionId);
                await CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "quota exceeded").ConfigureAwait(false);
                return;
            }

            if (forwarded == RelayForwardResult.TooLarge)
            {
                await CloseAsync(socket, WebSocketCloseStatus.MessageTooBig, "too large").ConfigureAwait(false);
                return;
            }
        }
    }

    private static RelayAccessToken? ResolveToken(HttpContext context, RelayTokenStore tokens)
    {
        string authorization = context.Request.Headers.Authorization.ToString();
        string? value = authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
            ? authorization[BearerPrefix.Length..].Trim()
            : context.Request.Query["token"].ToString();

        return tokens.TryResolve(value, ServerTime.UtcNow, out RelayAccessToken? token) ? token : null;
    }

    private static async Task CloseAsync(WebSocket socket, WebSocketCloseStatus status, string description)
    {
        if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
        {
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await socket.CloseOutputAsync(status, description, timeout.Token).ConfigureAwait(false);
        }
        catch (WebSocketException)
        {
        }
        catch (OperationCanceledException)
        {
            socket.Abort();
        }
    }
}
