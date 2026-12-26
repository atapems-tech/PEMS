using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Tests.Security;

/// <summary>SCRUM-1417: an account that is switched off loses its open sessions, by a new security stamp and by the validation of the cookie. Before, a signed-in user stayed signed in.</summary>
public sealed class SwitchedOffAccountTests
{
    private static ServiceProvider Services()
    {
        var services = new ServiceCollection();
        services.AddSingleton(PemsDbContextFactory.CreateInMemory("switched_off_" + Guid.NewGuid().ToString("N")));
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IStringLocalizer<SharedResource>>(new RecoveryTestWorld.PassThroughLocalizer());
        services.AddIdentityCore<ApplicationUser>().AddRoles<ApplicationRole>().AddEntityFrameworkStores<PEMSDbContext>().AddDefaultTokenProviders().AddUserManager<PemsUserManager>();
        return services.BuildServiceProvider();
    }

    private static PemsSignInManager SignIns(UserManager<ApplicationUser> users)
    {
        var options = Options.Create(new IdentityOptions());
        return new(users, new HttpContextAccessor { HttpContext = new DefaultHttpContext() }, new UserClaimsPrincipalFactory<ApplicationUser>(users, options), options,
            NullLogger<SignInManager<ApplicationUser>>.Instance, new AuthenticationSchemeProvider(Options.Create(new AuthenticationOptions())), new DefaultUserConfirmation<ApplicationUser>());
    }

    private static async Task<(UserManager<ApplicationUser> Users, ApplicationUser User, ClaimsPrincipal Cookie)> SignedInAsync(ServiceProvider services)
    {
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = "worker", Email = "worker@t.local", FullName = "Worker", IsActive = true };
        Assert.True((await users.CreateAsync(user, RecoveryTestWorld.OldPassword)).Succeeded);
        var cookie = await SignIns(users).CreateUserPrincipalAsync(user);
        Assert.NotNull(await SignIns(users).ValidateSecurityStampAsync(cookie));
        return (users, user, cookie);
    }

    [Fact]
    public async Task Switching_an_account_off_changes_its_security_stamp_and_no_other_save_does()
    {
        await using var services = Services();
        var (users, user, _) = await SignedInAsync(services);
        var stamp = user.SecurityStamp;
        user.FullName = "Another name";
        Assert.True((await users.UpdateAsync(user)).Succeeded);
        Assert.Equal(stamp, user.SecurityStamp);

        user.IsActive = false;
        Assert.True((await users.UpdateAsync(user)).Succeeded);
        Assert.NotEqual(stamp, user.SecurityStamp);
        stamp = user.SecurityStamp;
        user.IsActive = true;
        Assert.True((await users.UpdateAsync(user)).Succeeded);
        Assert.Equal(stamp, user.SecurityStamp);
    }

    [Fact]
    public async Task The_cookie_of_an_account_that_is_off_is_refused_whatever_switched_it_off()
    {
        await using var services = Services();
        var (users, user, cookie) = await SignedInAsync(services);
        user.IsActive = false;
        await services.GetRequiredService<PEMSDbContext>().SaveChangesAsync();   // not by the user manager: the stamp is the old one

        Assert.Null(await SignIns(users).ValidateSecurityStampAsync(cookie));
        Assert.False(await SignIns(users).CanSignInAsync(user));
    }
}
