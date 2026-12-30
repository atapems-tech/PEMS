using Hangfire.Dashboard;
using PEMS.Persistence.Identity;

namespace PEMS.Web.Security;

/// <summary>The Hangfire dashboard (/hangfire) is only for SystemAdmin: it shows the queues of the AI work and the other background jobs.</summary>
public class HangfireDashboardAuthFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var httpContext = context.GetHttpContext();

        return httpContext.User.Identity?.IsAuthenticated == true
            && httpContext.User.IsInRole(SystemRoles.SystemAdmin);
    }
}
