using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.Net.Http.Headers;

namespace PEMS.Web.Api;

/// <summary>ETag, If-Match and If-None-Match (guideline chapter 08, rule 6). The ETag of a write is the version of the row, <c>"version"</c>; the one of a
/// read also has the hash of the answer, <c>"version.hash"</c>, and a list only the hash.</summary>
public static class ApiETag
{
    private const int HashLength = 12;

    public static string Format(byte[]? rowVersion) => "\"" + (rowVersion is { Length: > 0 } ? Base64Url.EncodeToString(rowVersion) : "0") + "\"";

    /// <summary>The ETag of a read: <paramref name="version"/> is what <see cref="Format"/> gave, or empty.</summary>
    public static string OfRead(string version, byte[] answer)
        => "\"" + (version.Length > 0 ? version.Trim('"') + "." : "") + Base64Url.EncodeToString(SHA256.HashData(answer).AsSpan(0, HashLength)) + "\"";

    public enum Check { Missing, Matches, Stale }

    /// <summary>Compares the request's If-Match with the current row version. "*" always matches.</summary>
    public static Check Evaluate(HttpRequest request, byte[]? current)
    {
        var header = request.Headers[HeaderNames.IfMatch].ToString();
        if (string.IsNullOrWhiteSpace(header)) return Check.Missing;
        var wanted = Format(current);
        return header.Trim() == "*" || Tags(header).Any(tag => VersionOf(tag) == wanted) ? Check.Matches : Check.Stale;
    }

    /// <summary>Whether If-None-Match names <paramref name="etag"/>.</summary>
    public static bool IsKnown(HttpRequest request, string etag)
    {
        var header = request.Headers[HeaderNames.IfNoneMatch].ToString();
        return header.Trim() == "*" || Tags(header).Contains(etag);
    }

    private static IEnumerable<string> Tags(string header)
        => header.Split(',').Select(tag => tag.Trim()).Select(tag => tag.StartsWith("W/", StringComparison.Ordinal) ? tag[2..] : tag);

    private static string VersionOf(string tag) => tag.IndexOf('.') is > 0 and var dot ? tag[..dot] + "\"" : tag;
}
