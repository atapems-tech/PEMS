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
}
