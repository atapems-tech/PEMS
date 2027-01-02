using System.Collections.Concurrent;

namespace PEMS.Web.Updates;

/// <summary>Who did something in the program in the last minutes: opened a page or sent something in. A page that only stands open and asks for news by itself
/// does not count. In memory only, and nothing but a number is told.</summary>
public sealed class PeopleAtWork
{
    private static readonly TimeSpan Lasts = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, DateTime> _seen = new(StringComparer.OrdinalIgnoreCase);

    public void Sees(HttpRequest request, string? user)
    {
        if (user is not null && (!HttpMethods.IsGet(request.Method) || request.Headers.Accept.ToString().Contains("text/html", StringComparison.Ordinal))) Sees(user, DateTime.UtcNow);
    }

    public void Sees(string user, DateTime atUtc) => _seen[user] = atUtc;

    /// <summary>How many besides <paramref name="user"/>.</summary>
    public int Others(string? user) => _seen.Count(p => DateTime.UtcNow - p.Value < Lasts && !p.Key.Equals(user, StringComparison.OrdinalIgnoreCase));
}
