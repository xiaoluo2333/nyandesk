using NyanDesk.Core.Servers;

namespace NyanDesk.Core.Tests;

public sealed class ServerEndpointTests
{
    [Theory]
    [InlineData("https://nyandesk.example.com")]
    [InlineData("https://nyandesk.example.com:8443/base")]
    [InlineData("http://127.0.0.1:8080")]
    [InlineData("http://localhost")]
    [InlineData("http://[::1]:5000")]
    public void Validate_AcceptsSupportedEndpoints(string text)
    {
        Assert.Equal(ServerEndpointError.None, ServerEndpoint.Validate(text, out Uri? endpoint));
        Assert.NotNull(endpoint);
    }

    [Theory]
    [InlineData("http://nyandesk.example.com", ServerEndpointError.UnsupportedScheme)]
    [InlineData("ftp://nyandesk.example.com", ServerEndpointError.UnsupportedScheme)]
    [InlineData("https://user:pass@example.com", ServerEndpointError.UserInfoNotAllowed)]
    [InlineData("https://example.com/?a=1", ServerEndpointError.QueryOrFragmentNotAllowed)]
    [InlineData("https://example.com/#frag", ServerEndpointError.QueryOrFragmentNotAllowed)]
    [InlineData("not a uri", ServerEndpointError.Invalid)]
    [InlineData("", ServerEndpointError.Empty)]
    public void Validate_RejectsUnsafeOrInvalidEndpoints(string text, ServerEndpointError expected)
    {
        Assert.Equal(expected, ServerEndpoint.Validate(text, out _));
    }

    [Fact]
    public void GetDisplayHost_IncludesNonDefaultPort()
    {
        Assert.Equal(
            "example.com",
            ServerEndpoint.GetDisplayHost(new Uri("https://example.com/")));
        Assert.Equal(
            "example.com:8443",
            ServerEndpoint.GetDisplayHost(new Uri("https://example.com:8443/")));
    }
}
