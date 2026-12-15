using System.Net.WebSockets;
using NyanDesk.Server.Auth;
using NyanDesk.Server.Http;
using NyanDesk.Server.Sessions;

namespace NyanDesk.Server.Signal;

/// <summary>Authenticates and upgrades <c>GET /signal</c> to the nd/1 signaling socket.</summary>
public static class SignalEndpoint
{
    private const string BearerPrefix = "Bearer ";

    /// <summary>Validates the token, upgrades the request and runs the connection.</summary>
    public static async Task<IResult> HandleAsync(
        HttpContext context,
        ServerOptions options,
        TokenStore tokens,
        SessionStore sessions,
        SignalHub hub,
        ILogger<SignalConnection> logger)
    {
        ServerToken? token = ResolveToken(context, tokens);
        if (token is null)
        {
            return ApiErrors.AuthenticationFailed();
        }

        if (!context.WebSockets.IsWebSocketRequest)
        {
            return ApiErrors.InvalidRequest("websocket upgrade required");
        }

        using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        var connection = new SignalConnection(socket, token, options, sessions, hub, logger);
        await connection.RunAsync(context.RequestAborted).ConfigureAwait(false);
        return Results.Empty;
    }

    private static ServerToken? ResolveToken(HttpContext context, TokenStore tokens)
    {
        string authorization = context.Request.Headers.Authorization.ToString();
        string? value = authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
            ? authorization[BearerPrefix.Length..].Trim()
            : context.Request.Query["token"].ToString();

        return tokens.TryResolve(value, ServerTime.UtcNow, out ServerToken? token) ? token : null;
    }
}
