using NEOS.Core.Sync;
using Xunit;

namespace NEOS.Tests;

public class PeerAddressTests
{
    [Theory]
    [InlineData("nr-arzt-01", "NR-ARZT-01")]
    [InlineData(@"\\NR-ARZT-01", "NR-ARZT-01")]
    [InlineData(" NR-Angio-01 ", "NR-ANGIO-01")]
    [InlineData("http://nr-arzt-01/", "NR-ARZT-01")]
    [InlineData("NR-ARZT-01.Klinik.Local.", "nr-arzt-01.klinik.local")]
    [InlineData("10.20.30.40", "10.20.30.40")]
    [InlineData("[fe80::1]", "fe80::1")]
    public void NormalizesPcNames(string input, string expected) => Assert.Equal(expected, PeerNode.NormalizeHost(input));

    [Theory]
    [InlineData("")]
    [InlineData("NR ARZT 01")]
    [InlineData("-start")]
    [InlineData("pc/name/pfad")]
    [InlineData("pc;rm")]
    public void RejectsInvalid(string input) => Assert.Throws<ArgumentException>(() => PeerNode.NormalizeHost(input));

    [Fact]
    public async Task ResolvesOwnPcName()
    {
        var ips = await PeerNode.Resolve(Environment.MachineName);
        Assert.NotEmpty(ips);
    }

    [Fact]
    public async Task UnknownPcNameGivesClearMessage()
    {
        var ex = await Assert.ThrowsAsync<PeerAddressException>(() => PeerNode.Resolve("neos-gibt-es-nicht-" + Guid.NewGuid().ToString("N")[..8] + ".invalid"));
        Assert.Contains("nicht auflösbar", ex.Message);
    }
}
