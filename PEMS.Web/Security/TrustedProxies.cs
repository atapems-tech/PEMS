using System.Net;

namespace PEMS.Web.Security;

/// <summary>The scheme of a request behind a proxy that ends HTTPS. Without it the application would redirect for ever and refuse its own secure cookie.
/// Written by hand, because the middleware of the framework does not compile with the packages of this project.</summary>
public static class TrustedProxies
{
    /// <summary>The networks the proxies send from, as CIDR with commas (192.0.2.5/32, 198.51.100.0/24). Left empty, every sender is believed.</summary>
    public const string Setting = "Security:TrustedProxies";

    public static void UseForwardedScheme(this WebApplication app)
    {
        var proxies = Read(app.Configuration[Setting]);
        if (proxies.Count == 0) app.Logger.LogWarning("{Setting} names no proxy: X-Forwarded-Proto is believed from every sender.", Setting);
        app.Use((context, next) =>
        {
            if (context.Request.Headers.TryGetValue("X-Forwarded-Proto", out var scheme) && scheme.Count > 0
                && Trusts(proxies, context.Connection.RemoteIpAddress))
                context.Request.Scheme = scheme[0]!;
            return next(context);
        });
    }

    /// <summary>A network that cannot be read stops the start: a proxy left out by a typing error would be found only by its visitors.</summary>
    public static IReadOnlyList<IPNetwork> Read(string? setting)
        => (setting ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => IPNetwork.TryParse(part, out var network) ? network
                : throw new InvalidOperationException($"{Setting} has an invalid network '{part}' (use CIDR, e.g. 192.0.2.5/32).")).ToList();

    public static bool Trusts(IReadOnlyList<IPNetwork> proxies, IPAddress? sender)
    {
        if (proxies.Count == 0) return true;
        if (sender is null) return false;
        var address = sender.IsIPv4MappedToIPv6 ? sender.MapToIPv4() : sender;
        return proxies.Any(p => p.Contains(address));
    }
}
