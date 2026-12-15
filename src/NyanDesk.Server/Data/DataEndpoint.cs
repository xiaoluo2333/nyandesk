using System.Net.WebSockets;
using NyanDesk.Server.Http;
using NyanDesk.Server.Relay;
using NyanDesk.Server.Sessions;

namespace NyanDesk.Server.Data;

/// <summary>
/// Authenticated data-plane endpoint <c>/data</c>. It relays opaque nd/1 frames
/// between the two session peers when a direct QUIC path is unavailable; all
/// payloads are E2EE ciphertext and are never inspected.
/// </summary>
public static class DataEndpoint
{
    /// <summary>Data WebSocket path.</summary>
    public const string Path = "/data";

    private const int ReceiveBufferSize = 16 * 1024;
    private const string BearerPrefix = "Bearer ";

    /// <summary>Authenticates the session token and runs the forwarding loop.</summary>
    public static async Task<IResult> HandleAsync(
        HttpContext context,
        SessionTokenStore sessionTokens,
        SessionStore sessions,
        DataChannelHub hub,
        ILogger<DataChannelHub> logger)    {
        SessionToken? token = ResolveToken(context, sessionTokens);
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
        RelayJoinResult joined = hub.Join(token.SessionId, token.Role, socket);
        if (!joined.Joined)
        {
            await socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "data channel full", CancellationToken.None)
                .ConfigureAwait(false);
            return Results.Empty;
        }

        bool activated = false;
        try
        {
            activated = await RunAsync(socket, token, hub, sessions, logger, context.RequestAborted)
                .ConfigureAwait(false);
        }
        finally
        {
            hub.Leave(token.SessionId, token.Role);
        }

        if (activated)
        {
            sessions.MarkActive(token.SessionId, ServerTime.UtcNow);
        }

        return Results.Empty;
    }

    private static async Task<bool> RunAsync(
        WebSocket socket,
        SessionToken token,
        DataChannelHub hub,
        SessionStore sessions,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[ReceiveBufferSize];
        using var message = new MemoryStream();
        bool activated = false;

        while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            message.SetLength(0);
            WebSocketReceiveResult result;
            bool tooLarge = false;

            do
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken)
                    .ConfigureAwait(false);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await CloseAsync(socket, WebSocketCloseStatus.NormalClosure, "bye").ConfigureAwait(false);
                    return activated;
                }

                if (result.MessageType != WebSocketMessageType.Binary)
                {
                    await CloseAsync(socket, WebSocketCloseStatus.InvalidMessageType, "binary required")
                        .ConfigureAwait(false);
                    return activated;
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
                await CloseAsync(socket, WebSocketCloseStatus.MessageTooBig, "frame too large").ConfigureAwait(false);
                return activated;
            }

            RelayForwardResult forwarded = await hub
                .ForwardAsync(token.SessionId, token.Role, message.ToArray(), cancellationToken)
                .ConfigureAwait(false);

            if (forwarded == RelayForwardResult.Delivered)
            {
                if (!activated)
                {
                    activated = true;
                    sessions.MarkActive(token.SessionId, ServerTime.UtcNow);
                    logger.LogInformation(
                        "Data channel for session {SessionId} delivered its first encrypted frame.",
                        token.SessionId);
                }

                continue;
            }

            if (forwarded == RelayForwardResult.QuotaExceeded)
            {
                logger.LogInformation("Data channel quota exceeded for session {SessionId}.", token.SessionId);
                await CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "quota exceeded").ConfigureAwait(false);
                return activated;
            }

            if (forwarded == RelayForwardResult.TooLarge)
            {
                await CloseAsync(socket, WebSocketCloseStatus.MessageTooBig, "frame too large").ConfigureAwait(false);
                return activated;
            }
        }

        return activated;
    }

    private static SessionToken? ResolveToken(HttpContext context, SessionTokenStore tokens)
    {
        string authorization = context.Request.Headers.Authorization.ToString();
        string? value = authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
            ? authorization[BearerPrefix.Length..].Trim()
            : context.Request.Query["access_token"].ToString();

        return tokens.TryResolve(value, ServerTime.UtcNow, out SessionToken? token) ? token : null;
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
