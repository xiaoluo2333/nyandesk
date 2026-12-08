using NyanDesk.Core.Devices;

namespace NyanDesk.Core.Tests;

public sealed class DeviceQrPayloadTests
{
    [Fact]
    public void FromPublicIdentity_MatchesIdentityPayload()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        DeviceQrPayload fromIdentity = DeviceQrPayload.Create(identity);
        DeviceQrPayload fromPublic = DeviceQrPayload.FromPublicIdentity(identity.DeviceCode, identity.PublicKey);

        Assert.Equal(fromIdentity.ToUriString(), fromPublic.ToUriString());
        Assert.True(DeviceQrPayload.TryParse(fromPublic.ToUriString(), out DeviceQrPayload? parsed));
        Assert.NotNull(parsed);
        Assert.Equal(identity.DeviceCode, parsed.Code);
        Assert.Equal(identity.FingerprintHex, parsed.FingerprintHex);
    }

    [Fact]
    public void FromPublicIdentity_RejectsWrongKeyLength()
    {
        Assert.Throws<ArgumentException>(() =>
            DeviceQrPayload.FromPublicIdentity(DeviceCode.FromValue(1), new byte[31]));
    }

    [Fact]
    public void CreateAndParse_RoundTripsWithoutServer()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        DeviceQrPayload payload = DeviceQrPayload.Create(identity);
        string uri = payload.ToUriString();

        Assert.StartsWith("nyandesk://device?v=1&code=", uri, StringComparison.Ordinal);
        Assert.DoesNotContain("srv=", uri, StringComparison.Ordinal);

        DeviceQrPayload parsed = DeviceQrPayload.Parse(uri);
        Assert.Equal(identity.DeviceCode, parsed.Code);
        Assert.Equal(identity.FingerprintHex, parsed.FingerprintHex);
        Assert.Equal(identity.PublicKeyBase64Url, parsed.PublicKeyBase64Url);
        Assert.Null(parsed.Server);
    }

    [Fact]
    public void CreateAndParse_RoundTripsWithServer()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        var server = new Uri("https://nyandesk.example.com:8443/base");
        DeviceQrPayload payload = DeviceQrPayload.Create(identity, server);

        DeviceQrPayload parsed = DeviceQrPayload.Parse(payload.ToUriString());
        Assert.Equal(server, parsed.Server);
    }

    [Fact]
    public void Create_RejectsNonHttpsServer()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        Assert.Throws<ArgumentException>(() => DeviceQrPayload.Create(identity, new Uri("http://example.com")));
        Assert.Throws<ArgumentException>(() => DeviceQrPayload.Create(identity, new Uri("https://user:pass@example.com")));
    }

    [Fact]
    public void TryParse_IgnoresUnknownParameters()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        string uri = DeviceQrPayload.Create(identity).ToUriString() + "&future=1";

        Assert.True(DeviceQrPayload.TryParse(uri, out DeviceQrPayload? parsed));
        Assert.NotNull(parsed);
        Assert.Equal(identity.DeviceCode, parsed.Code);
    }

    [Fact]
    public void TryParse_NormalizesUppercaseFingerprint()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        string uri = DeviceQrPayload.Create(identity).ToUriString()
            .Replace(identity.FingerprintHex, identity.FingerprintHex.ToUpperInvariant(), StringComparison.Ordinal);

        Assert.True(DeviceQrPayload.TryParse(uri, out DeviceQrPayload? parsed));
        Assert.NotNull(parsed);
        Assert.Equal(identity.FingerprintHex, parsed.FingerprintHex);
    }

    [Theory]
    [InlineData("https://device?v=1")]
    [InlineData("nyandesk://other?v=1")]
    [InlineData("nyandesk://device")]
    [InlineData("nyandesk://device?v=2&code=123456789")]
    [InlineData("not a uri")]
    [InlineData("")]
    public void TryParse_RejectsInvalidUris(string input)
    {
        Assert.False(DeviceQrPayload.TryParse(input, out _));
    }

    [Fact]
    public void TryParse_RejectsFingerprintMismatch()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        string uri = DeviceQrPayload.Create(identity).ToUriString();
        string tampered = uri.Replace(identity.FingerprintHex, new string('a', 64), StringComparison.Ordinal);
        Assert.False(DeviceQrPayload.TryParse(tampered, out _));
    }

    [Fact]
    public void TryParse_RejectsMalformedFingerprint()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        string uri = DeviceQrPayload.Create(identity).ToUriString();
        string tampered = uri.Replace(identity.FingerprintHex, identity.FingerprintHex[..63], StringComparison.Ordinal);
        Assert.False(DeviceQrPayload.TryParse(tampered, out _));
    }

    [Fact]
    public void TryParse_RejectsInvalidPublicKey()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        string uri = DeviceQrPayload.Create(identity).ToUriString();
        string tampered = uri.Replace(identity.PublicKeyBase64Url, "AAAA", StringComparison.Ordinal);
        Assert.False(DeviceQrPayload.TryParse(tampered, out _));
    }

    [Fact]
    public void TryParse_RejectsDuplicateKeys()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        string uri = DeviceQrPayload.Create(identity).ToUriString() + "&v=1";
        Assert.False(DeviceQrPayload.TryParse(uri, out _));
    }

    [Fact]
    public void TryParse_RejectsInvalidDeviceCode()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        string uri = DeviceQrPayload.Create(identity).ToUriString();
        string tampered = uri.Replace(identity.DeviceCode.ToCompactString(), "1234", StringComparison.Ordinal);
        Assert.False(DeviceQrPayload.TryParse(tampered, out _));
    }

    [Fact]
    public void TryParse_RejectsHttpServer()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        string uri = DeviceQrPayload.Create(identity, new Uri("https://example.com")).ToUriString();
        string tampered = uri.Replace(
            Uri.EscapeDataString("https://example.com/"),
            Uri.EscapeDataString("http://example.com/"),
            StringComparison.Ordinal);
        Assert.False(DeviceQrPayload.TryParse(tampered, out _));
    }

    [Fact]
    public void Parse_ThrowsForInvalidPayload()
    {
        Assert.Throws<FormatException>(() => DeviceQrPayload.Parse("nyandesk://device"));
    }
}
