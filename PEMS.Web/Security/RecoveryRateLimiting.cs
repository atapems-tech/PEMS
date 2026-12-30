using System.Threading.RateLimiting;
using PEMS.Application.Common;

namespace PEMS.Web.Security;

/// <summary>The rate limit of the recovery pages without sign-in (recovery code and break-glass): a fixed window for each IP, only for POST, so opening the
/// form costs nothing. The account lock of Identity limits guessing for one account besides. A refusal is a 429 (the friendly error page comes from
/// UseStatusCodePagesWithReExecute).</summary>
public static class RecoveryRateLimiting
{
    public const string PolicyName = "admin-recovery";

    public static RateLimitPartition<string> Partition(HttpContext context, int permitLimit, TimeSpan window)
    {
        if (!HttpMethods.IsPost(context.Request.Method))
            return RateLimitPartition.GetNoLimiter("read");

        var ip = RecoveryEventRules.NormalizeIp(context.Connection.RemoteIpAddress?.ToString()) ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = window,
            QueueLimit = 0,
            AutoReplenishment = true
        });
    }
}
