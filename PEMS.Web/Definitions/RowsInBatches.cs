using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1384: <c>"all": true</c> of a step that takes one row after another (<c>record.create-rows</c>, <c>record.bulk</c> with a source, <c>record.update-where</c>, <c>rows.read</c>), in place of <c>maxRows</c>: every row,
/// however many. Only the ids are held; the rows are read again 500 at a time, as they are when their turn comes, so a row an earlier one took out of the source is left out and no row is met twice.
/// Without it the step refuses more than its number, which keeps a wide condition from changing a whole table by mistake.
/// </summary>
public static class RowsInBatches
{
    public const string Parameter = "all";

    public static bool Asked(JsonObject? parameters) => parameters?[Parameter] is JsonValue v && v.TryGetValue<bool>(out var all) && all;

    public static void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters[Parameter] is { } all && !(all is JsonValue v && v.TryGetValue<bool>(out _))) errors.Add(new("/" + Parameter, "wrong-type", "Def_Err_Type", "all is true or false."));
        if (!Asked(parameters)) return;
        if (parameters["maxRows"] is not null) errors.Add(new("/maxRows", "overlap", "Def_Err_Type", "all takes every row; leave maxRows out."));
        if (parameters[RowsOfLines.Parameter] is not null) errors.Add(new("/" + Parameter, "overlap", "Def_Err_Type", "all is for the rows of a source, not for lines."));
        if ((parameters["args"] as JsonObject)?.ContainsKey("id") == true) errors.Add(new("/args/id", "overlap", "Def_Err_Type", "With all the rows are read by their id, so no argument of the source is called id."));
    }

    /// <summary>The rows of the step: all of them at once, or with <c>all</c> a batch at a time. A refusal ends the read.</summary>
    internal static async IAsyncEnumerable<(IReadOnlyList<Dictionary<string, object?>> Rows, ActionOutcome? Refused)> ReadAsync(IServiceProvider services, ActionInvocation invocation, int defaultRows,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var p = invocation.Parameters!;
        if (!Asked(p)) { yield return await RowsReadStep.RowsAsync(services, invocation, defaultRows, ct); yield break; }
        if (RowsPipelineProvider.Filters(p["args"] as JsonObject, invocation.Values) is not { } filters) yield break;
        var (executor, source) = (services.GetRequiredService<DataSourceExecutor>(), EntityJson.Str(p["source"])!);
        var (ids, refused) = await RowsReadStep.GuardedAsync(async () =>
        {
            var found = new List<int>();
            for (var page = 1; ; page++)
            {
                var (rows, total) = await RowsPipelineProvider.PageAsync(executor, source, filters, page, GridRequest.MaxPageSize, invocation.Culture, invocation.Roles, invocation.UserName, ct);
                found.AddRange(rows.Select(r => RecordLookups.Id(r.GetValueOrDefault("id")) ?? throw new GridQueryException($"The rows of '{source}' have no id.")));
                if (rows.Count == 0 || page * GridRequest.MaxPageSize >= total) return found;
            }
        });
        if (refused is not null) { yield return ([], refused); yield break; }
        foreach (var some in ids.Distinct().Chunk(GridRequest.MaxPageSize))
        {
            var asked = "in:" + string.Join(',', some.Select(id => id.ToString(CultureInfo.InvariantCulture)));
            var batch = await RowsReadStep.GuardedAsync(() => RowsPipelineProvider.ReadAsync(executor, source, [.. filters, new("f.id", asked)], some.Length, invocation.Culture, invocation.Roles, invocation.UserName, ct));
            yield return (batch.Rows, batch.Refused);
            if (batch.Refused is not null) yield break;
        }
    }
}
