using System.Text;
using System.Text.Json;
using NyanDesk.Core.Certificates;
using NyanDesk.Core.Servers;
using NyanDesk.Ipc;

namespace NyanDesk.Service;

/// <summary>
/// Executes server TLS management calls on behalf of the desktop client. The stored
/// server key never leaves the service: it is sent only in the
/// <c>X-NyanDesk-Server-Key</c> header over a TLS connection validated with the
/// client's private CA trust context (or loopback HTTP for local development).
/// </summary>
public sealed class ServiceServerTlsClient
{
    private const string ServerKeyHeader = "X-NyanDesk-Server-Key";
    private const string StatusPath = "/api/v1/tls";
    private const string ImportPath = "/api/v1/tls/import";
    private const string ModePath = "/api/v1/tls/mode";
    private const string Port80Path = "/api/v1/tls/port80";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _dataRoot;
    private readonly ServerLoginService _loginService;

    /// <summary>Creates the client for the service data root.</summary>
    public ServiceServerTlsClient(string dataRoot, ServerLoginService loginService)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentNullException.ThrowIfNull(loginService);
        _dataRoot = Path.GetFullPath(dataRoot);
        _loginService = loginService;
    }

    /// <summary>Executes one sanitized TLS management operation and returns the server JSON body.</summary>
    public async Task<ServerTlsResultPayload> ExecuteAsync(
        ServerTlsRequestPayload request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            return await _loginService.WithCredentialAsync(
                (serverUrl, serverKey, token) => SendAsync(serverUrl, serverKey, request, token),
                cancellationToken).ConfigureAwait(false);
        }
        catch (ServerLoginException ex)
        {
            return new ServerTlsResultPayload(
                false,
                0,
                string.Empty,
                ex.Error == ServerLoginError.NotLoggedIn ? "not_logged_in" : "server_login_unavailable",
                ex.Message);
        }
    }

    private async Task<ServerTlsResultPayload> SendAsync(
        Uri serverUrl,
        string serverKey,
        ServerTlsRequestPayload request,
        CancellationToken cancellationToken)
    {
        string operation = request.Operation.Trim().ToLowerInvariant();
        (HttpMethod method, string path, string? body) = operation switch
        {
            "status" => (HttpMethod.Get, StatusPath, null),
            "import" => (HttpMethod.Post, ImportPath, JsonSerializer.Serialize(new
            {
                mode = request.Mode,
                fileName = request.FileName,
                contentBase64 = request.ContentBase64,
                privateKeyFileName = request.PrivateKeyFileName,
                privateKeyContentBase64 = request.PrivateKeyContentBase64,
                password = request.Password,
            }, JsonOptions)),
            "mode" => (HttpMethod.Post, ModePath, JsonSerializer.Serialize(new { mode = request.Mode }, JsonOptions)),
            "port80" => (HttpMethod.Post, Port80Path, JsonSerializer.Serialize(new { policy = request.Policy }, JsonOptions)),
            _ => (HttpMethod.Get, string.Empty, null),
        };
        if (string.IsNullOrEmpty(path))
        {
            return new ServerTlsResultPayload(false, 0, string.Empty, "invalid_request", "未知的 TLS 操作。");
        }

        Uri endpoint = new(serverUrl, path);
        TlsTrustContext? trust = null;
        SocketsHttpHandler handler;
        try
        {
            if (string.Equals(endpoint.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                trust = new ClientCertificateStore(_dataRoot).CreateTrustContext();
                handler = new SocketsHttpHandler
                {
                    ConnectTimeout = TimeSpan.FromSeconds(10),
                    AllowAutoRedirect = false,
                    UseCookies = false,
                };
                string host = endpoint.Host;
                handler.SslOptions.RemoteCertificateValidationCallback =
                    (_, certificate, chain, errors) => trust.Validate(
                        certificate,
                        chain,
                        errors,
                        targetHost: host,
                        chainProvidedByRuntime: true);
            }
            else
            {
                handler = new SocketsHttpHandler
                {
                    ConnectTimeout = TimeSpan.FromSeconds(10),
                    AllowAutoRedirect = false,
                    UseCookies = false,
                };
            }
        }
        catch (CertificateException ex)
        {
            return new ServerTlsResultPayload(false, 0, string.Empty, "certificate_error", ex.Message);
        }

        try
        {
            using (trust)
            using (handler)
            using (var client = new HttpClient(handler, disposeHandler: false)
            {
                Timeout = TimeSpan.FromSeconds(20),
            })
            using (var httpRequest = new HttpRequestMessage(method, endpoint))
            {
                httpRequest.Headers.TryAddWithoutValidation(ServerKeyHeader, serverKey);
                if (body is not null)
                {
                    httpRequest.Content = new StringContent(body, Encoding.UTF8, "application/json");
                }

                using HttpResponseMessage response = await client.SendAsync(httpRequest, cancellationToken)
                    .ConfigureAwait(false);
                string responseBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return new ServerTlsResultPayload(
                        true,
                        (int)response.StatusCode,
                        responseBody,
                        null,
                        null);
                }

                (string code, string errorMessage) = ParseError(responseBody, (int)response.StatusCode);
                return new ServerTlsResultPayload(
                    false,
                    (int)response.StatusCode,
                    responseBody,
                    code,
                    errorMessage);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ServerTlsResultPayload(
                false,
                0,
                string.Empty,
                "timeout",
                trust?.LastFailureReason ?? "连接服务器超时。");
        }
        catch (HttpRequestException ex)
        {
            string detail = trust?.LastFailureReason
                ?? (ex.InnerException is not null ? ex.InnerException.Message : ex.Message);
            return new ServerTlsResultPayload(false, 0, string.Empty, "transport_error", detail);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ServerTlsResultPayload(false, 0, string.Empty, "transport_error", ex.Message);
        }
    }

    private static (string Code, string Message) ParseError(string body, int statusCode)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out JsonElement error) &&
                error.ValueKind == JsonValueKind.Object)
            {
                string code = error.TryGetProperty("code", out JsonElement codeElement)
                    ? codeElement.GetString() ?? "server_error"
                    : "server_error";
                string message = error.TryGetProperty("message", out JsonElement messageElement)
                    ? messageElement.GetString() ?? "服务器返回错误。"
                    : "服务器返回错误。";
                return (code, message);
            }
        }
        catch (JsonException)
        {
        }

        return ($"http_{statusCode}", $"服务器返回 HTTP {statusCode}。");
    }
}
