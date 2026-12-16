using NyanDesk.Protocol.Transport;

namespace NyanDesk.Protocol.Tests;

public sealed class QuicSupportTests
{
    [Fact]
    public void Probe_IsCachedAndSelfConsistent()
    {
        QuicSupportInfo first = QuicSupport.Current;
        QuicSupportInfo second = QuicSupport.Current;

        Assert.Same(first, second);
        Assert.False(string.IsNullOrWhiteSpace(first.Reason));
        if (first.IsSupported)
        {
            Assert.Equal("msquic", first.Reason);
        }
        else
        {
            Assert.Contains("libmsquic", first.Reason, StringComparison.Ordinal);
        }
    }
}
