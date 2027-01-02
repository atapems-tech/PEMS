using System.Net;

namespace PEMS.Application.Common;

/// <summary>The break-glass settings of the server.</summary>
public sealed class BreakGlassOptions
{
    public string RequestFolder { get; init; } = string.Empty;

    public int WindowMinutes { get; init; } = BreakGlassRules.DefaultWindowMinutes;

    public IReadOnlyList<IPNetwork> ManagementNetworks { get; init; } = Array.Empty<IPNetwork>();

    public bool VendorRecoveryEnabled { get; init; }

    /// <summary>The vendor's public ECDSA P-256 key (SubjectPublicKeyInfo in Base64).</summary>
    public string? VendorPublicKey { get; init; }

    public string? MachineFingerprint { get; init; }
}

/// <summary>The break-glass rules: the time window of the request file and the limit to a network.</summary>
public static class BreakGlassRules
{
    public const string RequestFileName = "pems-recovery.request";

    public const string UsedVendorTokenPrefix = "used-vendor-";

    public const int DefaultWindowMinutes = 15;

    // the clocks of the server and of its file system may differ a little
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);

    public static DateTime WindowStart(DateTime creationUtc, DateTime lastWriteUtc) => creationUtc > lastWriteUtc ? creationUtc : lastWriteUtc;

    public static bool IsWithinWindow(DateTime windowStartUtc, DateTime nowUtc, int windowMinutes) =>
        nowUtc >= windowStartUtc - ClockSkew && nowUtc < windowStartUtc.AddMinutes(windowMinutes);

    public static IReadOnlyList<IPNetwork> ParseNetworks(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return Array.Empty<IPNetwork>();
        var list = new List<IPNetwork>();
        foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!IPNetwork.TryParse(part, out var network))
                throw new InvalidOperationException($"Security:BreakGlass:ManagementNetworks has an invalid network '{part}' (use CIDR, e.g. 192.0.2.0/24).");
            list.Add(network);
        }
        return list;
    }

    public static bool IsAddressAllowed(IPAddress? remote, IEnumerable<string> forwardedHeaderValues, IReadOnlyList<IPNetwork> networks)
    {
        if (!IsAllowed(remote, networks)) return false;
        foreach (var value in forwardedHeaderValues)
        {
            foreach (var hop in ForwardedAddresses(value))
            {
                if (!IPAddress.TryParse(hop, out var ip) || !IsAllowed(ip, networks)) return false;
            }
        }
        return true;
    }

    private static bool IsAllowed(IPAddress? ip, IReadOnlyList<IPNetwork> networks)
    {
        if (ip == null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return IPAddress.IsLoopback(ip) || networks.Any(n => n.Contains(ip));
    }

    public static IEnumerable<string> ForwardedAddresses(string? headerValue)
    {
        if (string.IsNullOrWhiteSpace(headerValue)) yield break;
        foreach (var element in headerValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var value = element;
            if (element.Contains('='))
            {
                var forPair = element.Split(';', StringSplitOptions.TrimEntries)
                    .FirstOrDefault(p => p.StartsWith("for=", StringComparison.OrdinalIgnoreCase));
                value = forPair?[4..] ?? "";   // a hop that does not say who it is has no address, so it is refused
            }
            yield return StripPort(value.Trim('"'));
        }
    }

    private static string StripPort(string value)
    {
        if (value.StartsWith('['))
        {
            var end = value.IndexOf(']');
            return end > 0 ? value[1..end] : value;
        }
        // IPv4 with a port ("1.2.3.4:80"); IPv6 without brackets has more than one ':' and stays as it is
        var colon = value.IndexOf(':');
        return colon > 0 && colon == value.LastIndexOf(':') ? value[..colon] : value;
    }
}
