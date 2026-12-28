using System.Net;
using PEMS.Web.Security;

namespace PEMS.Tests.Security;

/// <summary>SCRUM-1480: whose word on the scheme of a request is taken.</summary>
public sealed class TrustedProxiesTests
{
    [Theory]
    [InlineData(null, "203.0.113.9", true)]
    [InlineData(" ", "203.0.113.9", true)]
    [InlineData("10.0.0.5/32, 10.1.0.0/16", "10.0.0.5", true)]
    [InlineData("10.0.0.5/32, 10.1.0.0/16", "::ffff:10.1.2.3", true)]
    [InlineData("10.0.0.5/32, 10.1.0.0/16", "10.0.0.6", false)]
    [InlineData("10.0.0.5/32", "127.0.0.1", false)]
    public void Only_the_named_proxies_are_believed_and_everybody_when_none_is_named(string? setting, string sender, bool believed)
        => Assert.Equal(believed, TrustedProxies.Trusts(TrustedProxies.Read(setting), IPAddress.Parse(sender)));

    [Fact]
    public void A_sender_without_an_address_is_believed_only_when_no_proxy_is_named()
    {
        Assert.True(TrustedProxies.Trusts([], null));
        Assert.False(TrustedProxies.Trusts(TrustedProxies.Read("10.0.0.5/32"), null));
    }

    [Fact]
    public void A_network_that_cannot_be_read_stops_the_start()
        => Assert.Contains("10.0.0.5/99", Assert.Throws<InvalidOperationException>(() => TrustedProxies.Read("10.0.0.5/99")).Message);
}
