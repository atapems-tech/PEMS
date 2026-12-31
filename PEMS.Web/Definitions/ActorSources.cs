using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// What the actor resolution says about its own set-up, as grid data for an administration page. Both read through the one resolver the flows use, so a page
// never explains another rule than the one that runs.

public sealed class ActorFindingsProvider(IServiceScopeFactory scopes) : DefinitionHandler("actor-findings"), IGridDataProvider
{

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var rows = (await scope.ServiceProvider.GetRequiredService<IEnterpriseActorResolver>().GetDataQualityAsync(ct))
            .Select(f => new Dictionary<string, object?>(StringComparer.Ordinal)
            { ["severity"] = f.Severity, ["code"] = f.Code, ["responsibilityKey"] = f.ResponsibilityKey, ["message"] = f.Message });
        return GridRows.Answer(rows, request.Grid);
    }
}

public sealed class ActorResolutionProvider(IServiceScopeFactory scopes) : DefinitionHandler("actor-resolution"),
    IGridDataProvider
{
    private static bool IsParameter(JsonNode? node) => Str(node) is { } name && RecordLookups.ColumnName.IsMatch(name);

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        foreach (var name in new[] { "key", "requester" })
            if (!IsParameter(parameters?[name])) errors.Required("/" + name, $"{name} names the request parameter that carries it.");
        if (parameters?["context"] is { } context
            && !(context is JsonObject { Count: <= 10 } facts && facts.All(f => RecordLookups.ColumnName.IsMatch(f.Key) && IsParameter(f.Value))))
            errors.WrongType("/context", "context is { fact of the resolver: the request parameter with its value }, at most 10.");
    }

    /// <summary>The lines of a result: its state with the reasons, the people it names (selected or only eligible), the people it leaves out and why.
    /// Pure.</summary>
    public static List<(string Kind, string Name, string Detail)> Lines(ActorResolutionResult result)
    {
        var lines = new List<(string, string, string)> { ("State", result.State,
            string.Join(" · ", new[] { result.Detail, result.SkipReason, result.OrganizationIssue }.Where(d => !string.IsNullOrWhiteSpace(d)))) };
        lines.AddRange(result.Candidates.Select(c => (result.SelectedEmployeeIds.Contains(c.EmployeeId) ? "Selected" : "Eligible", c.EmployeeName, c.Reason)));
        lines.AddRange(result.Excluded.Select(x => ("Excluded", x.EmployeeName, $"{x.Code}: {x.Detail}")));
        return lines;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        string? Asked(string? name) => name is null ? null
            : request.Grid.Filters.FirstOrDefault(f => f.Op is "eq" or "" && string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value
                ?? request.Query?.GetValueOrDefault(name);
        var key = Asked(request.Parameters.GetValueOrDefault("key"));
        if (string.IsNullOrWhiteSpace(key)
            || !int.TryParse(Asked(request.Parameters.GetValueOrDefault("requester")), NumberStyles.None, CultureInfo.InvariantCulture, out var requester)
            || requester <= 0) return ([], 0);
        var context = (request.Parameters.GetValueOrDefault("context") is { Length: > 0 } text ? JsonNode.Parse(text) as JsonObject : null) ?? [];
        using var scope = ActionScope.Open(scopes);
        var result = await scope.ServiceProvider.GetRequiredService<IEnterpriseActorResolver>().ResolveAsync(
            new ActorResolutionRequest(key, requester, context.ToDictionary(c => c.Key, c => Asked(Str(c.Value)), StringComparer.Ordinal)), ct);
        var rows = Lines(result).Select(l => new Dictionary<string, object?>(StringComparer.Ordinal) { ["kind"] = l.Kind, ["name"] = l.Name,
            ["detail"] = l.Detail });
        var asked = context.Select(c => Str(c.Value)).Append(request.Parameters.GetValueOrDefault("key"))
            .Append(request.Parameters.GetValueOrDefault("requester")).OfType<string>();
        return GridRows.Page(rows, request.Grid, asked.ToHashSet(StringComparer.OrdinalIgnoreCase));
    }
}
