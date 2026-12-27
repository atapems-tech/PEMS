using System.Security.Claims;
using System.Text.RegularExpressions;

namespace PEMS.Web.Controllers;

/// <summary>What the definition hosts (<c>/p</c>, <c>/f</c>, <c>/a</c>, <c>/d</c>, <c>/x</c>) read from a request in one way.</summary>
internal static class HostRequests
{
    private static readonly Regex KeyShape = new("^[a-z0-9][a-z0-9._-]{0,80}$", RegexOptions.Compiled);

    /// <summary>Whether the text can be the key of a definition; anything else is not looked up.</summary>
    public static bool IsKey(string key) => KeyShape.IsMatch(key);

    public static List<string> Roles(this ClaimsPrincipal user) => user.Claims.Where(c => c.Type == ClaimTypes.Role).Select(c => c.Value).ToList();

    public static Dictionary<string, string?> Values(this IQueryCollection query, StringComparer? names = null)
        => query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), names ?? StringComparer.Ordinal);
}
