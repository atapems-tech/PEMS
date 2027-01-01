using PEMS.UI.Abstractions;

namespace PEMS.Tests.Web;

/// <summary>SCRUM-1469: every part that follows or checks an address of this site asks this one rule.</summary>
public sealed class LocalAddressTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/p/x")]
    [InlineData("/p/x?id={id}&back=//x#top")]
    public void A_path_of_this_site_is_kept_as_it_is(string address)
    {
        Assert.True(LocalAddress.Is(address));
        Assert.Equal(address, LocalAddress.OrNull(address));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" /p/x")]
    [InlineData("p/x")]
    [InlineData("//other.example")]
    [InlineData("https://other.example/x")]
    [InlineData("/\\other.example")]
    [InlineData("/p\\x")]
    [InlineData("/\t/other.example")]
    public void Anything_else_is_no_address_of_this_site(string? address)
    {
        Assert.False(LocalAddress.Is(address));
        Assert.Null(LocalAddress.OrNull(address));
    }

    [Theory]
    [InlineData("/p/x", true)]
    [InlineData("#lines", true)]
    [InlineData("?tab=2", true)]
    [InlineData("https://other.example/x?a=1", true)]
    [InlineData("HTTPS://other.example", true)]
    [InlineData("http://other.example", false)]
    [InlineData("https://user@other.example", false)]
    [InlineData("//other.example", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("java\nscript:alert(1)", false)]
    [InlineData("data:text/html,x", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_page_links_to_this_site_and_to_https(string? address, bool kept)
        => Assert.Equal(kept ? address : null, LocalAddress.Link(address));
}
