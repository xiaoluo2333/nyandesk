namespace NyanDesk.Server.Tls;

/// <summary>
/// Handles requests received on the plain HTTP port 80 listener. In redirect mode
/// it only answers <c>301 Moved Permanently</c> to the HTTPS URL and never invokes
/// the business pipeline; when disabled it drops requests without business logic.
/// </summary>
public sealed class Port80GateMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ServerTlsManager _manager;

    /// <summary>Creates the middleware.</summary>
    public Port80GateMiddleware(RequestDelegate next, ServerTlsManager manager)
    {
        _next = next;
        _manager = manager;
    }

    /// <summary>Returns whether the request arrived on the plain HTTP port 80 listener.</summary>
    public static bool IsPort80Request(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return !context.Request.IsHttps &&
            context.Connection.LocalPort == ServerListenerPlanner.HttpRedirectPort;
    }

    /// <summary>Strips the port from a Host header while preserving IPv6 brackets.</summary>
    public static string BuildRedirectHost(string? hostHeader)
    {
        if (string.IsNullOrWhiteSpace(hostHeader))
        {
            return "localhost";
        }

        string value = hostHeader.Trim();
        if (value.StartsWith('['))
        {
            int closing = value.IndexOf(']');
            return closing > 0 ? value[..(closing + 1)] : value;
        }

        int colon = value.LastIndexOf(':');
        return colon > 0 && value.IndexOf(':') == colon ? value[..colon] : value;
    }

    /// <summary>Executes the port-80 gate for one request.</summary>
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!IsPort80Request(context))
        {
            return _next(context);
        }

        context.Response.Headers.CacheControl = "no-store";
        if (_manager.Port80Policy == Port80Policy.Off)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers.Connection = "close";
            return Task.CompletedTask;
        }

        string host = BuildRedirectHost(context.Request.Host.Value);
        string path = context.Request.PathBase + context.Request.Path + context.Request.QueryString;
        string target = $"https://{host}{path}";
        context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
        context.Response.Headers.Location = target;
        return Task.CompletedTask;
    }
}
