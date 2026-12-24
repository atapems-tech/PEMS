using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Web.Definitions;

// SCRUM-1120: workflow-rows, the running approval workflow of the records of a model as plain rows, for a pipeline or a page grid (record-workflow gives the parts of the workflow components instead):
//   { "kind": "grid", "provider": "workflow-rows", "permission": "Module.View",
//     "parameters": { "recordType": "shop.order", "objectType": "Order", "rows": "instance" } }
// objectType is the name the runtime keeps the records under (the key of the model when left out). rows:
//   instance  the workflow of the record of the filter id: id (the instance), recordId, stage, status, owner (the roles that are asked now, joined " / "), started, completed, mine (one of them is mine)
//   history   its actions in the order the runtime gives them: id (1..), actionDate, actionType, fromStage, toStage, decision, role, comment
//   tasks     what waits for the reader, over all records: id (the record), stage, since; one row per record, the oldest first
//   outcomes  how the approvals of every record went: id (the record), runs, rejected (its decisions Reject over all runs), firstStatus (the status of its earliest run); for figures, so it needs permission
// The rows of a record need the read right of the model (or permission) and the row access of the record; tasks are the reader's own.
public sealed class WorkflowRowsProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>, IReadsUnderPermission
{
    public const string ProviderKey = "workflow-rows", Instance = "instance", History = "history", Tasks = "tasks", Outcomes = "outcomes";
    private static readonly CatalogInputs Parameters = CatalogInputs.Of("source:workflow-rows");

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        foreach (var name in Parameters.Unknown(parameters ?? [])) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of {ProviderKey}."));
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);
        if (EntityJson.Str(parameters?["rows"]) is not (Instance or History or Tasks or Outcomes)) errors.Add(new("/rows", "wrong-type", "Def_Err_Type", $"rows is {Instance}, {History}, {Tasks} or {Outcomes}."));
        if (EntityJson.Str(parameters?["rows"]) == Outcomes && parameters?[RecordAccess.Permission] is null) errors.Add(new("/permission", "required", "Def_Err_Required", $"{Outcomes} are read over every record, so they name the permission they are read under."));
        if (parameters?["objectType"] is { } named && string.IsNullOrWhiteSpace(EntityJson.Str(named))) errors.Add(new("/objectType", "wrong-type", "Def_Err_Type", "objectType is the name the runtime keeps the records under."));
        return errors;
    }

    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    /// <summary>Whether a list of assigned roles ("A, B") holds a role of the reader. Pure.</summary>
    public static bool Mine(string? assigned, IReadOnlyCollection<string> roles)
        => assigned?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(r => roles.Contains(r, StringComparer.Ordinal)) == true;

    /// <summary>The approvals of every record the runtime keeps under a name, one row per record in the order of their ids, in one query.</summary>
    internal static async Task<List<Dictionary<string, object?>>> OutcomesAsync(PEMSDbContext db, string kind, CancellationToken ct)
    {
        var runs = await db.WorkflowInstances.AsNoTracking().Where(i => i.BusinessObjectType == kind).OrderBy(i => i.StartDate).ThenBy(i => i.WorkflowInstanceId)
            .Select(i => new { i.BusinessObjectId, i.Status, Rejected = db.WorkflowHistories.Count(h => h.WorkflowInstanceId == i.WorkflowInstanceId && h.Decision == "Reject") }).ToListAsync(ct);
        return runs.GroupBy(r => r.BusinessObjectId).OrderBy(g => g.Key).Select(g => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = g.Key, ["runs"] = g.Count(), ["rejected"] = g.Sum(r => r.Rejected), ["firstStatus"] = g.First().Status,
        }).ToList();
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (type, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);
        if (type is null) throw new GridQueryException("unknown record type");
        if (!may) throw new UnauthorizedAccessException();
        var (db, runtime, kind) = (services.GetRequiredService<PEMSDbContext>(), services.GetRequiredService<IWorkflowRuntime>(), request.Parameters.GetValueOrDefault("objectType") ?? type.Key);
        (IReadOnlyList<object>, int) Page(IEnumerable<Dictionary<string, object?>> rows, params string[] taken) => GridRows.Page(rows, request.Grid, taken.ToHashSet(StringComparer.OrdinalIgnoreCase));

        if (request.Parameters.GetValueOrDefault("rows") == Outcomes) return Page(await OutcomesAsync(db, kind, ct));
        if (request.Parameters.GetValueOrDefault("rows") == Tasks)
        {
            var employee = await db.Users.AsNoTracking().Where(u => u.UserName == request.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
            if (employee is null) return ([], 0);   // a task is an employee's
            var waiting = (await runtime.GetPendingTasksAsync(employee.Value, request.Roles.ToList())).Where(t => t.BusinessObjectType == kind).GroupBy(t => t.BusinessObjectId).Select(g => g.First());
            return Page(waiting.OrderBy(t => t.AssignedDate).ThenBy(t => t.BusinessObjectId).Select(t => new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = t.BusinessObjectId, ["stage"] = t.StageName, ["since"] = t.AssignedDate }));
        }

        var asked = request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, "id", StringComparison.OrdinalIgnoreCase))?.Value;
        if (!int.TryParse(asked, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || !await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct)
            || await runtime.GetInstanceAsync(kind, id) is not { } instance) return ([], 0);
        if (request.Parameters.GetValueOrDefault("rows") == Instance)
        {
            var roles = instance.PendingStages.Select(s => s.AssignedToRole).Where(r => !string.IsNullOrWhiteSpace(r)).ToList();
            return Page([new(StringComparer.Ordinal)
            {
                ["id"] = instance.WorkflowInstanceId, ["recordId"] = id, ["stage"] = instance.CurrentStageName ?? "", ["status"] = instance.Status, ["owner"] = string.Join(" / ", roles),
                ["started"] = instance.StartDate, ["completed"] = instance.CompletionDate, ["mine"] = instance.Status == "Running" && roles.Any(r => Mine(r, request.Roles)),
            }], "id");
        }
        var history = await runtime.GetHistoryAsync(instance.WorkflowInstanceId);
        return Page(history.Select((h, i) => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = i + 1, ["actionDate"] = h.ActionDate, ["actionType"] = h.ActionType, ["fromStage"] = h.FromStageName ?? "", ["toStage"] = h.ToStageName ?? "", ["decision"] = h.Decision ?? "", ["role"] = h.Role ?? "",
            ["comment"] = h.Comment ?? "",
        }), "id");
    }
}
