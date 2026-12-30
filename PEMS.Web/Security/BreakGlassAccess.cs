using PEMS.Application.Common;

namespace PEMS.Web.Security;

/// <summary>The break-glass page is only for localhost or the configured management network. The address of the connection and every address in
/// X-Forwarded-For and Forwarded must be allowed (the rule is <see cref="BreakGlassRules.IsAddressAllowed"/>).</summary>
public static class BreakGlassAccess
{
    public static bool IsAllowed(HttpContext context, BreakGlassOptions options)
    {
        var forwarded = context.Request.Headers["X-Forwarded-For"].Concat(context.Request.Headers["Forwarded"])
            .Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!);
        return BreakGlassRules.IsAddressAllowed(context.Connection.RemoteIpAddress, forwarded, options.ManagementNetworks);
    }
}
