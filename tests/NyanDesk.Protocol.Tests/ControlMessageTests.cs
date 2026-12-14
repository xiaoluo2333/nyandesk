using System.Text;
using NyanDesk.Core.Devices;

namespace NyanDesk.Protocol.Tests;

public sealed class ControlMessageTests
{
    [Fact]
    public void Create_AndRoundTrip_PreservesTypeAndPayload()
    {
        ControlMessage message = ControlMessageCodec.Create(
            ControlMessageTypes.SignalHello,
            new SignalHelloPayload("nd/1", "264058113", "controller", "cHVibGlj"),
            id: "req-1");

        byte[] json = ControlMessageCodec.Serialize(message);
        ControlMessage parsed = ControlMessageCodec.Deserialize(json);
        SignalHelloPayload payload = ControlMessageCodec.ReadPayload<SignalHelloPayload>(parsed);

        Assert.Equal(ControlMessageTypes.SignalHello, parsed.Type);
        Assert.Equal("req-1", parsed.Id);
        Assert.Equal("nd/1", payload.Protocol);
        Assert.Equal("264058113", payload.DeviceCode);
        Assert.Equal("controller", payload.Role);
    }

    [Fact]
    public void Deserialize_RejectsMalformedJson()
    {
        Assert.Throws<ProtocolException>(() =>
            ControlMessageCodec.Deserialize(Encoding.UTF8.GetBytes("{ not json")));
    }

    [Fact]
    public void Deserialize_RejectsMissingType()
    {
        Assert.Throws<ProtocolException>(() =>
            ControlMessageCodec.Deserialize(Encoding.UTF8.GetBytes("{\"payload\":{}}")));
    }

    [Fact]
    public void Deserialize_RejectsOversizedPayload()
    {
        byte[] huge = new byte[ProtocolConstants.MaxJsonMessageBytes + 1];
        Assert.Throws<ProtocolException>(() => ControlMessageCodec.Deserialize(huge));
    }

    [Fact]
    public void ReadPayload_RejectsWrongShape()
    {
        ControlMessage message = ControlMessageCodec.Create(
            ControlMessageTypes.SignalPing,
            new SignalPingPayload(1));

        Assert.Throws<ProtocolException>(() => ControlMessageCodec.ReadPayload<SignalHelloPayload>(message));
    }

    [Fact]
    public void ErrorPayload_UsesSpecCodes()
    {
        ControlMessage message = ControlMessageCodec.Create(
            ControlMessageTypes.SignalError,
            new ErrorPayload((int)ProtocolErrorCode.AuthFailed, "authentication failed", null));

        ErrorPayload payload = ControlMessageCodec.ReadPayload<ErrorPayload>(message);
        Assert.Equal(1012, payload.Code);
    }
}

public sealed class DeviceRequestSignatureTests
{
    private const string Method = "POST";
    private const string Path = "/api/v1/devices/register";

    [Fact]
    public void Sign_AndVerify_AcceptsExactRequest()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        byte[] body = Encoding.UTF8.GetBytes("{\"collisionCounter\":0}");
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        byte[] signature = DeviceRequestSignature.Sign(identity, Method, Path, timestamp, body);

        Assert.True(DeviceRequestSignature.Verify(
            identity.PublicKey, Method, Path, timestamp, body, signature));
    }

    [Fact]
    public void Verify_RejectsTamperedBody()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        byte[] body = Encoding.UTF8.GetBytes("{\"collisionCounter\":0}");
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        byte[] signature = DeviceRequestSignature.Sign(identity, Method, Path, timestamp, body);

        Assert.False(DeviceRequestSignature.Verify(
            identity.PublicKey, Method, Path, timestamp, Encoding.UTF8.GetBytes("{\"collisionCounter\":1}"), signature));
    }

    [Fact]
    public void Verify_RejectsDifferentPathOrMethod()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        byte[] body = [];
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        byte[] signature = DeviceRequestSignature.Sign(identity, Method, Path, timestamp, body);

        Assert.False(DeviceRequestSignature.Verify(
            identity.PublicKey, "GET", Path, timestamp, body, signature));
        Assert.False(DeviceRequestSignature.Verify(
            identity.PublicKey, Method, "/api/v1/auth/server-key", timestamp, body, signature));
    }

    [Fact]
    public void Verify_RejectsAnotherDeviceKey()
    {
        DeviceIdentity signer = DeviceIdentity.Create();
        DeviceIdentity other = DeviceIdentity.Create();
        byte[] body = [];
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        byte[] signature = DeviceRequestSignature.Sign(signer, Method, Path, timestamp, body);

        Assert.False(DeviceRequestSignature.Verify(
            other.PublicKey, Method, Path, timestamp, body, signature));
    }

    [Fact]
    public void Verify_RejectsWrongLengths()
    {
        Assert.False(DeviceRequestSignature.Verify([], Method, Path, 0, [], new byte[64]));
        Assert.False(DeviceRequestSignature.Verify(new byte[32], Method, Path, 0, [], new byte[63]));
    }

    [Fact]
    public void TimestampFreshness_UsesTwoMinuteWindow()
    {
        DateTimeOffset now = DateTimeOffset.UnixEpoch.AddHours(1);
        long current = now.ToUnixTimeSeconds();

        Assert.True(DeviceRequestSignature.IsTimestampFresh(current, now));
        Assert.True(DeviceRequestSignature.IsTimestampFresh(current - 90, now));
        Assert.False(DeviceRequestSignature.IsTimestampFresh(current - 121, now));
        Assert.False(DeviceRequestSignature.IsTimestampFresh(current + 121, now));
    }

    [Fact]
    public void HeaderEncodings_RoundTrip()
    {
        DeviceIdentity identity = DeviceIdentity.Create();
        byte[] signature = identity.Sign(Encoding.UTF8.GetBytes("x"));

        string encodedKey = DeviceRequestSignature.EncodePublicKey(identity.PublicKey);
        string encodedSignature = DeviceRequestSignature.EncodeSignature(signature);

        Assert.True(DeviceRequestSignature.TryDecodePublicKey(encodedKey, out byte[] decodedKey));
        Assert.True(DeviceRequestSignature.TryDecodeSignature(encodedSignature, out byte[] decodedSignature));
        Assert.Equal(identity.PublicKey.ToArray(), decodedKey);
        Assert.Equal(signature, decodedSignature);
        Assert.DoesNotContain('=', encodedKey);
        Assert.False(DeviceRequestSignature.TryDecodePublicKey("not base64!", out _));
        Assert.False(DeviceRequestSignature.TryDecodeSignature("short", out _));
    }
}
