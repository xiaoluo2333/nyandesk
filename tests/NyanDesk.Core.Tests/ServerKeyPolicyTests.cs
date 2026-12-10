using NyanDesk.Core.Servers;

namespace NyanDesk.Core.Tests;

public sealed class ServerKeyPolicyTests
{
    private const string Key32 = "0123456789abcdef0123456789ABCDEF";

    [Theory]
    [InlineData(Key32)]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("!\"#$%&'()*+,-./0123456789:;<=>?@")]
    public void Validate_AcceptsValidKeys(string key)
    {
        Assert.Equal(ServerKeyValidationError.None, ServerKeyPolicy.Validate(key));
    }

    [Fact]
    public void Validate_AcceptsMaximumLength()
    {
        Assert.Equal(
            ServerKeyValidationError.None,
            ServerKeyPolicy.Validate(new string('k', ServerKeyPolicy.MaximumLength)));
    }

    [Theory]
    [InlineData(null, ServerKeyValidationError.Empty)]
    [InlineData("", ServerKeyValidationError.Empty)]
    [InlineData("short", ServerKeyValidationError.TooShort)]
    public void Validate_RejectsMissingOrShortKeys(string? key, ServerKeyValidationError expected)
    {
        Assert.Equal(expected, ServerKeyPolicy.Validate(key));
    }

    [Fact]
    public void Validate_RejectsTooLongKey()
    {
        Assert.Equal(
            ServerKeyValidationError.TooLong,
            ServerKeyPolicy.Validate(new string('k', ServerKeyPolicy.MaximumLength + 1)));
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcde ")]
    [InlineData("0123456789abcdef0123456789abcde\n")]
    [InlineData("0123456789abcdef0123456789abcde中")]
    public void Validate_RejectsNonPrintableCharacters(string key)
    {
        Assert.Equal(ServerKeyValidationError.InvalidCharacter, ServerKeyPolicy.Validate(key));
    }

    [Fact]
    public void Mask_RevealsOnlyEdges()
    {
        Assert.Equal("0123****CDEF", ServerKeyPolicy.Mask(Key32));
        Assert.Equal("********", ServerKeyPolicy.Mask("12345678"));
        Assert.Equal("—", ServerKeyPolicy.Mask(string.Empty));
    }

    [Fact]
    public void ComputeFingerprint_IsLowercaseSha256()
    {
        string fingerprint = ServerKeyPolicy.ComputeFingerprint(Key32);
        Assert.Equal(64, fingerprint.Length);
        Assert.Equal(fingerprint.ToLowerInvariant(), fingerprint);
        Assert.NotEqual(fingerprint, ServerKeyPolicy.ComputeFingerprint(Key32 + "!"));
    }
}
