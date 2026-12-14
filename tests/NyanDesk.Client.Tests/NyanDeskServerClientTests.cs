using System.Globalization;
using System.Net;
using System.Text;
using NyanDesk.Core.Devices;
using NyanDesk.Protocol;

namespace NyanDesk.Client.Tests;

/// <summary>
/// Verifies the signed request contract without a live server: every request must
/// carry a signature over the exact body that is sent.
/// </summary>
public sealed class NyanDeskServerClientTests
{
    private const string DeviceCode = "264058113";

    [Fact]
    public async Task GetHealthAsync_ParsesResponse()
    {
        using var fixture = new ClientFixture(HttpStatusCode.OK,
            """{"product":"NyanDesk","version":"0.0.1-alpha-test","protocol":"nd/1","serverTimeUtc":"2026-12-14T05:00:00Z"}""");

        ServerHealth health = await fixture.Client.GetHealthAsync();

        Assert.Equal("NyanDesk", health.Product);
        Assert.Equal("nd/1", health.Protocol);
        Assert.Equal(DateTimeOffset.Parse("2026-12-14T05:00:00Z", CultureInfo.InvariantCulture), health.ServerTimeUtc);
        Assert.Equal(HttpMethod.Get, fixture.Handler.LastMethod);
        Assert.Equal("/api/v1/health", fixture.Handler.LastPath);
    }

    [Fact]
    public async Task RegisterAsync_SendsVerifiableSignatureOverExactBody()
    {
        using var fixture = new ClientFixture(HttpStatusCode.OK,
            """{"deviceCode":"264058113","deviceCodeDisplay":"264-058-113","fingerprint":"abc","registeredAtUtc":"2026-12-14T05:00:00Z"}""");

        DeviceRegistration registration = await fixture.Client.RegisterAsync("cloud", "linux");

        Assert.Equal("264-058-113", registration.DeviceCodeDisplay);
        Assert.Equal(HttpMethod.Post, fixture.Handler.LastMethod);
        Assert.Equal("/api/v1/devices/register", fixture.Handler.LastPath);
        Assert.True(fixture.Handler.SignatureVerified, "the server-side signature check must pass");
        Assert.Contains("\"platform\":\"linux\"", fixture.Handler.LastBody);
    }

    [Fact]
    public async Task LoginWithServerKeyAsync_ParsesSession()
    {
        using var fixture = new ClientFixture(HttpStatusCode.OK,
            """{"token":"tok","expiresAtUtc":"2026-12-14T05:10:00Z","serverTimeUtc":"2026-12-14T05:00:00Z","serverVersion":"0.0.1-alpha-test"}""");

        ServerSession session = await fixture.Client.LoginWithServerKeyAsync(new string('k', 114), DeviceCode);

        Assert.Equal("tok", session.Token);
        Assert.True(session.IsValidAt(DateTimeOffset.Parse("2026-12-14T05:05:00Z", CultureInfo.InvariantCulture)));
        Assert.False(session.IsValidAt(DateTimeOffset.Parse("2026-12-14T05:11:00Z", CultureInfo.InvariantCulture)));
        Assert.True(fixture.Handler.SignatureVerified);
        Assert.Contains("\"deviceCode\":\"264058113\"", fixture.Handler.LastBody);
    }

    [Fact]
    public async Task Unauthorized_MapsToAuthFailedWithUniformMessage()
    {
        using var fixture = new ClientFixture(HttpStatusCode.Unauthorized,
            """{"error":{"code":1012,"message":"authentication failed"}}""");

        ServerRequestException ex = await Assert.ThrowsAsync<ServerRequestException>(() =>
            fixture.Client.LoginWithServerKeyAsync(new string('k', 114), DeviceCode));

        Assert.Equal(ProtocolErrorCode.AuthFailed, ex.Code);
        Assert.Equal(401, ex.HttpStatusCode);
        Assert.Equal("authentication failed", ex.Message);
    }

    [Fact]
    public async Task TooManyRequests_MapsToRateLimited()
    {
        using var fixture = new ClientFixture(HttpStatusCode.TooManyRequests,
            """{"error":{"code":1003,"message":"too many attempts"}}""");

        ServerRequestException ex = await Assert.ThrowsAsync<ServerRequestException>(() =>
            fixture.Client.LoginWithServerKeyAsync(new string('k', 114), DeviceCode));

        Assert.Equal(ProtocolErrorCode.RateLimited, ex.Code);
        Assert.Equal(429, ex.HttpStatusCode);
    }

    [Fact]
    public async Task Conflict_MapsToInvalidCodeSoCallerCanRetryWithNextCounter()
    {
        using var fixture = new ClientFixture(HttpStatusCode.Conflict,
            """{"error":{"code":1001,"message":"device code collision"}}""");

        ServerRequestException ex = await Assert.ThrowsAsync<ServerRequestException>(() =>
            fixture.Client.RegisterAsync("cloud", "linux"));

        Assert.Equal(ProtocolErrorCode.InvalidCode, ex.Code);
    }

    [Fact]
    public async Task NonEnvelopeFailure_FallsBackToStatusDerivedCode()
    {
        using var fixture = new ClientFixture(HttpStatusCode.InternalServerError, "boom");

        ServerRequestException ex = await Assert.ThrowsAsync<ServerRequestException>(() =>
            fixture.Client.GetHealthAsync());

        Assert.Equal(ProtocolErrorCode.Internal, ex.Code);
        Assert.Equal(500, ex.HttpStatusCode);
    }

    private sealed class ClientFixture : IDisposable
    {
        private readonly DeviceIdentityService _identityService;

        public ClientFixture(HttpStatusCode status, string json)
        {
            _identityService = new DeviceIdentityService(new InMemoryIdentityStore());
            Handler = new RecordingHandler(status, json);
            var http = new HttpClient(Handler) { BaseAddress = new Uri("http://127.0.0.1:9/") };
            Client = new NyanDeskServerClient(new Uri("http://127.0.0.1:9/"), _identityService, http);
        }

        public RecordingHandler Handler { get; }

        public NyanDeskServerClient Client { get; }

        public void Dispose()
        {
            Client.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _identityService.Dispose();
        }
    }

    private sealed class InMemoryIdentityStore : IDeviceIdentityStore
    {
        private DeviceIdentity? _identity;

        public Task<DeviceIdentity?> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_identity);

        public Task SaveAsync(DeviceIdentity identity, CancellationToken cancellationToken = default)
        {
            _identity = identity;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingHandler(HttpStatusCode status, string json) : HttpMessageHandler
    {
        public HttpMethod? LastMethod { get; private set; }

        public string? LastPath { get; private set; }

        public string LastBody { get; private set; } = string.Empty;

        public bool SignatureVerified { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastMethod = request.Method;
            LastPath = request.RequestUri?.AbsolutePath;
            LastBody = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (request.Content is not null)
            {
                SignatureVerified = VerifySignature(request, LastBody);
            }

            return new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }

        private static bool VerifySignature(HttpRequestMessage request, string body)
        {
            if (!request.Headers.TryGetValues(DeviceRequestSignature.DeviceHeader, out var deviceValues) ||
                !request.Headers.TryGetValues(DeviceRequestSignature.TimestampHeader, out var timestampValues) ||
                !request.Headers.TryGetValues(DeviceRequestSignature.SignatureHeader, out var signatureValues))
            {
                return false;
            }

            if (!DeviceRequestSignature.TryDecodePublicKey(deviceValues.FirstOrDefault(), out byte[] publicKey) ||
                !DeviceRequestSignature.TryDecodeSignature(signatureValues.FirstOrDefault(), out byte[] signature) ||
                !long.TryParse(timestampValues.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long timestamp))
            {
                return false;
            }

            return DeviceRequestSignature.Verify(
                publicKey,
                request.Method.Method,
                request.RequestUri!.AbsolutePath,
                timestamp,
                Encoding.UTF8.GetBytes(body),
                signature);
        }
    }
}
