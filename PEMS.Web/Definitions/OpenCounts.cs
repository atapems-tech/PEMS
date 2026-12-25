using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1087: <c>"openCounts": true</c> on <c>record-aggregate</c> and <c>entity-aggregate</c>: figures of a start page or a set-up page that every signed-in user may see. The read right and
/// the row access of the model (or entity) are not asked, and in return the source can give nothing but counts of a condition the definition fixes: every measure is a <c>count</c> (or an
/// <c>expr</c> over counts), no part of it reads the request, and the filters, search and rights inputs of the provider are refused (<see cref="Check"/>). The permission of the source
/// itself, when it names one, still counts. A group (<c>groupBy</c>) shows its values and labels, so group only by what every user may know, such as a status.
/// </summary>
public static class OpenCounts
{
    public const string Key = "openCounts";
    private static readonly string[] Refused = ["filterable", "allRows", "through", "with", RecordAccess.Permission, "rows"];

    /// <summary>Whether the source is one of open counts; false when its measures are not, whatever the definition says, so an unchecked definition opens nothing.</summary>
    public static bool On(IReadOnlyDictionary<string, string?> parameters)
        => string.Equals(parameters.GetValueOrDefault(Key), "true", StringComparison.OrdinalIgnoreCase)
           && Allowed(JsonNode.Parse(parameters.GetValueOrDefault("measures") ?? "null"), JsonNode.Parse(parameters.GetValueOrDefault("where") ?? "null"))
           && Refused.All(name => string.IsNullOrEmpty(parameters.GetValueOrDefault(name)));

    /// <summary>The type an aggregate of open counts reads: every row, and no field hidden by a role (only the condition of the definition reads one).</summary>
    public static async Task<(RecordType? Type, bool May)> GateAsync(IServiceProvider scope, IReadOnlyDictionary<string, string?> parameters, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (!On(parameters)) return await RecordFieldGrants.GateAsync(scope, parameters, roles, ct);   // SCRUM-1398
        var type = await scope.GetRequiredService<RecordTypeRegistry>().GetAsync(parameters.GetValueOrDefault("recordType"), ct);
        return (type is null ? null : RecordAccess.EveryRow(type), type is not { Fixed: true } || await RecordAccess.CanReadAsync(scope, type, roles, ct));
    }

    /// <summary>The filters of the request the source takes: none for open counts, so nobody can ask them a question of their own.</summary>
    public static IReadOnlyList<GridFilter> Filters(GridDataRequest request) => On(request.Parameters) ? [] : request.Grid.Filters;

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Key] is not { } node) return;
        if (!(node is JsonValue v && v.TryGetValue<bool>(out var on))) { errors.Add(new("/" + Key, "wrong-type", "Def_Err_Type", "openCounts is true or false.")); return; }
        if (!on) return;
        if (!Allowed(parameters["measures"], parameters["where"]))
            errors.Add(new("/" + Key, "wrong-type", "Def_Err_Type", "Open counts give counts of a fixed condition only: each measure is count (or expr over them), and no condition reads a parameter of the request."));
        foreach (var name in Refused.Where(parameters.ContainsKey)) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' does not go with {Key}."));
    }

    private static bool Allowed(JsonNode? measures, JsonNode? where)
        => measures is JsonArray { Count: > 0 } list && list.All(m => m is JsonObject measure && EntityJson.Str(measure["fn"]) is "count" or "expr" && !WhereWords.HasParam(measure["where"]) && !ReadsRequest(measure["where"]))
           && !WhereWords.HasParam(where) && !ReadsRequest(where);

    // the inputs of a where that read the request by a name of their own
    private static bool ReadsRequest(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(e => e.Key == "byParam" || e.Key == RecordPeriodWhere.Key || ReadsRequest(e.Value)),
        JsonArray a => a.Any(ReadsRequest),
        _ => false,
    };
}
