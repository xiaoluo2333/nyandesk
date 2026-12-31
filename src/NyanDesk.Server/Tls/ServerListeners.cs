using System.Net;

namespace NyanDesk.Server.Tls;

/// <summary>Which certificate track a listener serves.</summary>
public enum ServerTlsTrack
{
    /// <summary>Browser HTTPS/WSS track (443 when present, otherwise the active track).</summary>
    Web,
    /// <summary>Private protocol track for native clients (always the self-signed certificate).</summary>
    Private,
}

/// <summary>One normalized listen endpoint.</summary>
public sealed record ServerListener(
    Uri Uri,
    bool IsHttps,
    bool IsPort80,
    ServerTlsTrack Track,
    string Host,
    int Port);

/// <summary>
/// Plans Kestrel listeners from configured URLs and the persisted port-80 policy.
/// Port 443 (when configured) is the browser/web certificate track; other HTTPS
/// listeners stay on the private self-signed track. Without a 443 listener the
/// configured HTTPS listeners serve the active web certificate.
/// </summary>
public static class ServerListenerPlanner
{
    /// <summary>Default HTTPS port reserved for browser traffic.</summary>
    public const int HttpsWebPort = 443;

    /// <summary>Plain HTTP port used only for the redirect/closed policy.</summary>
    public const int HttpRedirectPort = 80;

    /// <summary>Builds the effective listener list for the configured URLs and policy.</summary>
    public static IReadOnlyList<ServerListener> Plan(
        IReadOnlyList<string> configuredUrls,
        Port80Policy port80Policy)
    {
        ArgumentNullException.ThrowIfNull(configuredUrls);
        if (configuredUrls.Count == 0)
        {
            throw new ArgumentException("At least one listen URL is required.", nameof(configuredUrls));
        }

        List<Uri> parsed = [.. configuredUrls.Select(ParseUrl)];
        bool hasHttps443 = parsed.Any(static uri => IsHttps(uri) && uri.Port == HttpsWebPort);
        var listeners = new List<ServerListener>();
        bool hasPort80 = false;
        foreach (Uri uri in parsed)
        {
            bool https = IsHttps(uri);
            bool port80 = !https && uri.Port == HttpRedirectPort;
            if (port80)
            {
                if (port80Policy == Port80Policy.Off)
                {
                    continue;
                }

                hasPort80 = true;
            }

            ServerTlsTrack track = https && hasHttps443 && uri.Port != HttpsWebPort
                ? ServerTlsTrack.Private
                : ServerTlsTrack.Web;
            listeners.Add(new ServerListener(uri, https, port80, track, uri.Host, uri.Port));
        }

        if (port80Policy == Port80Policy.Redirect && hasHttps443 && !hasPort80)
        {
            Uri https443 = parsed.First(static uri => IsHttps(uri) && uri.Port == HttpsWebPort);
            string host = https443.Host;
            if (string.IsNullOrWhiteSpace(host) || host == "::")
            {
                host = "0.0.0.0";
            }

            string formattedHost = host.Contains(':') && !host.StartsWith('[')
                ? $"[{host}]"
                : host;
            var redirectUri = new Uri($"http://{formattedHost}:{HttpRedirectPort}/");
            listeners.Add(new ServerListener(
                redirectUri,
                IsHttps: false,
                IsPort80: true,
                ServerTlsTrack.Web,
                host,
                HttpRedirectPort));
        }

        if (listeners.Count == 0)
        {
            throw new ArgumentException("No listen URL remains after applying the port-80 policy.");
        }

        return listeners;
    }

    /// <summary>Parses a configured listen URL, accepting Kestrel's wildcard hosts.</summary>
    public static Uri ParseUrl(string raw)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raw);
        string trimmed = raw.Trim();
        int schemeSeparator = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparator > 0)
        {
            string scheme = trimmed[..schemeSeparator];
            string rest = trimmed[(schemeSeparator + 3)..];
            if (rest.StartsWith("//", StringComparison.Ordinal))
            {
                rest = rest[2..];
            }

            if (rest.StartsWith("*/", StringComparison.Ordinal) ||
                rest.StartsWith("+/", StringComparison.Ordinal) ||
                rest.StartsWith("*:", StringComparison.Ordinal) ||
                rest.StartsWith("+:", StringComparison.Ordinal))
            {
                rest = "0.0.0.0" + rest[1..];
                trimmed = $"{scheme}://{rest}";
            }
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"监听地址无效：{raw}");
        }

        return uri;
    }

    /// <summary>Resolves the IP address Kestrel should bind for a listener.</summary>
    public static IPAddress ResolveBindAddress(string host)
    {
        string value = host.Trim();
        if (value.StartsWith('[') && value.EndsWith(']'))
        {
            value = value[1..^1];
        }

        if (value is "*" or "+" or "0.0.0.0")
        {
            return IPAddress.Any;
        }

        if (value is "::" or "[::]")
        {
            return IPAddress.IPv6Any;
        }

        if (string.Equals(value, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return IPAddress.Loopback;
        }

        if (IPAddress.TryParse(value, out IPAddress? parsed))
        {
            return parsed;
        }

        IPAddress[] resolved;
        try
        {
            resolved = Dns.GetHostAddresses(value);
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ArgumentException)
        {
            throw new ArgumentException($"无法解析监听主机：{host}", nameof(host), ex);
        }

        return resolved.FirstOrDefault(static address => address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            ?? resolved.FirstOrDefault()
            ?? throw new ArgumentException($"无法解析监听主机：{host}", nameof(host));
    }

    private static bool IsHttps(Uri uri) =>
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
}
