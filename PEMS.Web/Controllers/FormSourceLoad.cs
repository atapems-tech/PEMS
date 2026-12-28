using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Web.Controllers;

/// <summary>SCRUM-1250 (wave 2): the read of a form's <c>load.source</c>: the source is asked as its address asks it, each argument as the parameter
/// <c>f.name</c>.</summary>
public static class FormSourceLoad
{
    /// <summary>The query of the source: an argument <c>param:name</c> takes the request's value, any other text is the value itself; a missing value
    /// leaves the parameter out.</summary>
    public static List<KeyValuePair<string, string?>> Query(IReadOnlyDictionary<string, string>? args, IReadOnlyDictionary<string, string?> given)
    {
        var query = new List<KeyValuePair<string, string?>>();
        foreach (var (name, from) in args ?? new Dictionary<string, string> { ["id"] = "param:id" })
        {
            var value = from.StartsWith("param:", StringComparison.Ordinal) ? given.GetValueOrDefault(from["param:".Length..]) : from;
            if (!string.IsNullOrWhiteSpace(value)) query.Add(new("f." + name, value));
        }
        return query;
    }

    public static Task<DataResult> ReadAsync(IServiceProvider services, string source, IReadOnlyDictionary<string, string>? args,
        IReadOnlyDictionary<string, string?> given, string culture,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
        => services.GetRequiredService<DataSourceExecutor>().QueryAsync(source, Query(args, given), culture, roles, userName, "core", ct);

    public static IEnumerable<KeyValuePair<string, object?>>? FirstRow(DataResult result) => result.Items is { Count: > 0 } items
        ? items[0] as IEnumerable<KeyValuePair<string, object?>>
            ?? (items[0] as JsonObject)?.Select(p => new KeyValuePair<string, object?>(p.Key, p.Value is JsonValue v ? v.ToString() : null))
        : null;
}
