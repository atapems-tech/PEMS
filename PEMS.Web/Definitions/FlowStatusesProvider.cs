using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The live statuses of a model's published flow, in the order the flow lists them, as grid data for an administration page.</summary>
public sealed class FlowStatusesProvider(IServiceScopeFactory scopes) : DefinitionHandler("flow-statuses", CatalogInputs.Of("source:flow-statuses")),
    IGridDataProvider
{
    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (!RecordSql.IsModelKey(Str(parameters?["recordType"]) ?? "", out _, out _))
            errors.Required("/recordType", "recordType is the model the flow belongs to (module.model).");
        errors.Expect(parameters?["responsible"], IsYesNo, "/responsible", "responsible is true or false.");
    }

    public static IReadOnlyList<Dictionary<string, object?>> Rows(ModelFlow flow, bool responsibleOnly, string? culture)
        => flow.Statuses.Where(s => !s.Retired && (!responsibleOnly || s.Responsible)).Select((s, i) => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["slug"] = s.Slug,
            ["order"] = i + 1,
            ["title"] = s.Title(culture),
            ["responsibilityKey"] = string.Join(", ", s.Actors.Select(a => a.Key).Distinct(StringComparer.Ordinal)),
            ["condition"] = string.Join(" | ", s.Actors.Select(a => a.When).OfType<string>().Distinct(StringComparer.Ordinal)),
        }).ToList();

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var key = request.Parameters.GetValueOrDefault("recordType") ?? "";
        var published = await scope.ServiceProvider.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Workflow, "core", ct);
        if (published.FirstOrDefault(p => p.Key == key) is not { } definition || ModelFlow.Parse(definition.Key, definition.PayloadJson) is not { } flow)
            return ([], 0);
        var rows = Rows(flow, request.Parameters.GetValueOrDefault("responsible") is "true", request.Culture);
        return (rows.Cast<object>().ToList(), rows.Count);
    }
}
