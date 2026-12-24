using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1070: the live statuses of a model's published flow, in the order the flow lists them, as grid data for an administration page:
/// <c>{ "kind": "grid", "provider": "flow-statuses", "permission": "Shop.Admin", "parameters": { "recordType": "shop.order", "responsible": true } }</c>. Rows: slug, order (1..n), title,
/// responsibilityKey (the responsibilities that own the status, the first that applies wins), condition (when each applies). <c>responsible</c>: only the statuses a responsibility owns.
/// No row while the model has no published flow.
/// </summary>
public sealed class FlowStatusesProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "flow-statuses";
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:flow-statuses");

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of flow-statuses."));
        if (!RecordSql.IsModelKey(EntityJson.Str(parameters?["recordType"]) ?? "", out _, out _)) errors.Add(new("/recordType", "required", "Def_Err_Required", "recordType is the model the flow belongs to (module.model)."));
        if (parameters?["responsible"] is { } only && !(only is JsonValue v && v.TryGetValue<bool>(out _))) errors.Add(new("/responsible", "wrong-type", "Def_Err_Type", "responsible is true or false."));
        return errors;
    }

    /// <summary>The rows of a flow in <paramref name="culture"/>. Pure.</summary>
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
        if (published.FirstOrDefault(p => p.Key == key) is not { } definition || ModelFlow.Parse(definition.Key, definition.PayloadJson) is not { } flow) return ([], 0);
        var rows = Rows(flow, request.Parameters.GetValueOrDefault("responsible") is "true", request.Culture);
        return (rows.Cast<object>().ToList(), rows.Count);
    }
}
