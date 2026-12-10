namespace NyanDesk.Core.Servers;

/// <summary>Validation result for a server endpoint.</summary>
public enum ServerEndpointError
{
    None,
    Empty,
    Invalid,
    UnsupportedScheme,
    UserInfoNotAllowed,
    QueryOrFragmentNotAllowed,
}

/// <summary>
/// Validates the self-hosted server base URL. HTTPS is required outside loopback;
/// plain HTTP is accepted only for local development on the loopback interface.
/// </summary>
public static class ServerEndpoint
{
    /// <summary>Validates and normalizes a server base URL.</summary>
    public static ServerEndpointError Validate(string? text, out Uri? endpoint)
    {
        endpoint = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return ServerEndpointError.Empty;
        }

        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return ServerEndpointError.Invalid;
        }

        bool isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        bool isLoopbackHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                              uri.IsLoopback;
        if (!isHttps && !isLoopbackHttp)
        {
            return ServerEndpointError.UnsupportedScheme;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return ServerEndpointError.UserInfoNotAllowed;
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return ServerEndpointError.QueryOrFragmentNotAllowed;
        }

        if (string.IsNullOrEmpty(uri.Host))
        {
            return ServerEndpointError.Invalid;
        }

        endpoint = uri;
        return ServerEndpointError.None;
    }

    /// <summary>Returns the host and non-default port for display.</summary>
    public static string GetDisplayHost(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return endpoint.IsDefaultPort ? endpoint.Host : $"{endpoint.Host}:{endpoint.Port}";
    }
}
