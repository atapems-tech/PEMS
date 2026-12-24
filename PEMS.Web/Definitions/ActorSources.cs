using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1070: what the actor resolution (the owners of the responsible statuses of a flow) says about its own set-up, as grid data for an administration page. Both read through the one resolver the
// flows use, so a page never explains another rule than the one that runs. A definition that uses them names its permission: they show names of people.
//
//   { "kind": "grid", "provider": "actor-findings", "permission": "Shop.Admin" }
//       rows: severity, code, responsibilityKey, message (the data quality findings of every active responsibility)
//   { "kind": "grid", "provider": "actor-resolution", "permission": "Shop.Admin", "parameters": { "key": "key", "requester": "requesterId", "context": { "Region": "regionId" } } }
//       key, requester: the request parameters with the responsibility and the employee who asks; context: a fact of the resolver to the request parameter with its value.
//       rows: kind (State, Selected, Eligible, Excluded), name, detail; no row until a responsibility and an employee are given.

public sealed class ActorFindingsProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "actor-findings";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
        => (parameters ?? []).Select(p => new DefinitionFieldError("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of actor-findings (it has none).")).ToList();

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var rows = (await scope.ServiceProvider.GetRequiredService<IEnterpriseActorResolver>().GetDataQualityAsync(ct)).Select(f => (object)new Dictionary<string, object?>(StringComparer.Ordinal)
            { ["severity"] = f.Severity, ["code"] = f.Code, ["responsibilityKey"] = f.ResponsibilityKey, ["message"] = f.Message }).ToList();
        return (rows, rows.Count);
    }
}

public sealed class ActorResolutionProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "actor-resolution";
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:actor-resolution");

    private static bool IsParameter(JsonNode? node) => EntityJson.Str(node) is { } name && RecordLookups.ColumnName.IsMatch(name);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of actor-resolution."));
        foreach (var name in new[] { "key", "requester" })
            if (!IsParameter(parameters?[name])) errors.Add(new("/" + name, "required", "Def_Err_Required", $"{name} names the request parameter that carries it."));
        if (parameters?["context"] is { } context && !(context is JsonObject { Count: <= 10 } facts && facts.All(f => RecordLookups.ColumnName.IsMatch(f.Key) && IsParameter(f.Value))))
            errors.Add(new("/context", "wrong-type", "Def_Err_Type", "context is { fact of the resolver: the request parameter with its value }, at most 10."));
        return errors;
    }

    /// <summary>The lines of a result: its state with the reasons, the people it names (selected or only eligible), the people it leaves out and why. Pure.</summary>
    public static List<(string Kind, string Name, string Detail)> Lines(ActorResolutionResult result)
    {
        var lines = new List<(string, string, string)> { ("State", result.State, string.Join(" · ", new[] { result.Detail, result.SkipReason, result.OrganizationIssue }.Where(d => !string.IsNullOrWhiteSpace(d)))) };
        lines.AddRange(result.Candidates.Select(c => (result.SelectedEmployeeIds.Contains(c.EmployeeId) ? "Selected" : "Eligible", c.EmployeeName, c.Reason)));
        lines.AddRange(result.Excluded.Select(x => ("Excluded", x.EmployeeName, $"{x.Code}: {x.Detail}")));
        return lines;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        string? Asked(string? name) => name is null ? null
            : request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value ?? request.Query?.GetValueOrDefault(name);
        var key = Asked(request.Parameters.GetValueOrDefault("key"));
        if (string.IsNullOrWhiteSpace(key) || !int.TryParse(Asked(request.Parameters.GetValueOrDefault("requester")), NumberStyles.None, CultureInfo.InvariantCulture, out var requester) || requester <= 0) return ([], 0);
        var context = (request.Parameters.GetValueOrDefault("context") is { Length: > 0 } text ? JsonNode.Parse(text) as JsonObject : null) ?? [];
        using var scope = ActionScope.Open(scopes);
        var result = await scope.ServiceProvider.GetRequiredService<IEnterpriseActorResolver>().ResolveAsync(
            new ActorResolutionRequest(key, requester, context.ToDictionary(c => c.Key, c => Asked(EntityJson.Str(c.Value)), StringComparer.Ordinal)), ct);
        var rows = Lines(result).Select(l => (object)new Dictionary<string, object?>(StringComparer.Ordinal) { ["kind"] = l.Kind, ["name"] = l.Name, ["detail"] = l.Detail }).ToList();
        return (rows, rows.Count);
    }
}
