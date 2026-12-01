using Microsoft.AspNetCore.Http;
using PEMS.Web.Security;
using Xunit;

namespace PEMS.Tests.Web;

/// <summary>SCRUM-845: the token the page scripts send as RequestVerificationToken reaches the header the antiforgery service validates.</summary>
public class AntiforgeryHeaderAliasTests
{
    [Fact]
    public void The_script_header_is_copied_to_the_validated_header()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["RequestVerificationToken"] = "t-1";

        AntiforgeryHeaderAlias.Apply(context.Request);

        Assert.Equal("t-1", context.Request.Headers["X-CSRF-TOKEN"].ToString());
    }

    [Fact]
    public void A_request_that_already_carries_the_validated_header_is_left_as_it_is()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["RequestVerificationToken"] = "script";
        context.Request.Headers["X-CSRF-TOKEN"] = "api";

        AntiforgeryHeaderAlias.Apply(context.Request);

        Assert.Equal("api", context.Request.Headers["X-CSRF-TOKEN"].ToString());
    }

    [Fact]
    public void A_request_without_a_token_gets_none()
    {
        var context = new DefaultHttpContext();

        AntiforgeryHeaderAlias.Apply(context.Request);

        Assert.False(context.Request.Headers.ContainsKey("X-CSRF-TOKEN"));
    }
}
