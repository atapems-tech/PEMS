using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1120: workflow-rows, the flow of the records of a model as plain rows, for a pipeline or a page grid (model-workflow gives the parts of the workflow components instead):
//   { "kind": "grid", "provider": "workflow-rows", "permission": "Module.View",
//     "parameters": { "recordType": "shop.order", "flow": "shop.order-approval", "rows": "instance" } }
// flow is a flow beside the record (FlowPlace); the flow of its status when left out. The names of the statuses are the English ones. rows:
//   instance  the flow of the record of the filter id: id and recordId (the record), stage (empty at the end), status (Running, or the final status), owner (who is asked now: the roles of the steps, or
//             the participants who have not voted, joined " / "), started, completed, mine (one of them is mine); no row for a record whose flow was never started
//   history   what happened since its last start, the oldest first: id (1..), actionDate, actionType, fromStage, toStage, decision, role, comment
//   tasks     what waits for the reader, over all records: id (the record), stage, since; the oldest first
// The rows of a record need the read right of the model (or permission) and the row access of the record; tasks are the reader's own.
public sealed class WorkflowRowsProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>, IReadsUnderPermission
{
    public const string ProviderKey = "workflow-rows", Instance = "instance", History = "history", Tasks = "tasks", Running = "Running";
    private static readonly CatalogInputs Parameters = CatalogInputs.Of("source:workflow-rows");

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        foreach (var name in Parameters.Unknown(parameters ?? [])) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of {ProviderKey}."));
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);
        FlowStep.CheckFlow(parameters, errors);
        if (EntityJson.Str(parameters?["rows"]) is not (Instance or History or Tasks)) errors.Add(new("/rows", "wrong-type", "Def_Err_Type", $"rows is {Instance}, {History} or {Tasks}."));
        return errors;
    }

    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (gated, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);
        if (gated is null) throw new GridQueryException("unknown record type");
        if (!may) throw new UnauthorizedAccessException();
        if (await FlowPlace.NamedAsync(services, gated, request.Parameters.GetValueOrDefault(FlowStep.Flow), ct) is not { } type || await ModelFlows.ForAsync(services, type, ct) is not { } flow) return ([], 0);
        var db = services.GetRequiredService<PEMSDbContext>();
        (IReadOnlyList<object>, int) Page(IEnumerable<Dictionary<string, object?>> rows, params string[] taken) => GridRows.Page(rows, request.Grid, taken.ToHashSet(StringComparer.OrdinalIgnoreCase));

        if (request.Parameters.GetValueOrDefault("rows") == Tasks)
        {
            if (await ModelFlowActors.EmployeeOfAsync(db, request.UserName, ct) is not { } employee) return ([], 0);   // a task is an employee's
            var waiting = await ModelInbox.PendingAsync(services, [(type, flow)], employee, request.Roles, request.UserName, ct);
            return Page(waiting.OrderBy(t => t.AssignedDate).ThenBy(t => t.BusinessObjectId).Select(t => new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = t.BusinessObjectId, ["stage"] = t.StageName, ["since"] = t.AssignedDate }));
        }

        var asked = request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, "id", StringComparison.OrdinalIgnoreCase))?.Value;
        if (!int.TryParse(asked, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || !await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct)) return ([], 0);
        var history = SinceStart(await ModelFlows.HistoryAsync(db, type, id, ct));
        if (request.Parameters.GetValueOrDefault("rows") == History) return Page(HistoryRows(flow, history), "id");
        if (await ModelFlowActors.OpenTaskAsync(db, type, id, ct) is not { } task) return ([], 0);
        var slots = flow.Status(task.Status)?.Vote is null ? null : await ModelFlowActors.SlotsAsync(db, type, id, task.Status, ct);
        return Page([InstanceRow(flow, id, task, history.Count > 0 ? history[0].GetValueOrDefault("created-at") as DateTime? : null, slots, request.Roles)], "id");
    }

    private static DateTime? Local(DateTime? utc) => utc is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc).ToLocalTime() : null;

    private static string Name(ModelFlow flow, object? slug) => slug is string s ? flow.Status(s)?.Title("en") ?? s : "";

    /// <summary>The row of the flow of a record that stands in <paramref name="task"/>; <paramref name="slots"/> are the votes of a status with a vote. Pure.</summary>
    public static Dictionary<string, object?> InstanceRow(ModelFlow flow, int id, FlowTask task, DateTime? started, IReadOnlyList<VoteSlot>? slots, IReadOnlyCollection<string> roles)
    {
        var ended = flow.Idle(task.Status);
        var asked = ended ? [] : slots is null ? flow.Leaving(task.Status).Where(t => t.Inbox).SelectMany(t => t.Roles).Distinct(StringComparer.Ordinal).ToList()
            : slots.Where(s => s.Decision == "Pending").Select(s => s.Participant[(s.Participant.IndexOf(':') + 1)..]).ToList();
        return new(StringComparer.Ordinal)
        {
            ["id"] = id, ["recordId"] = id, ["stage"] = ended ? "" : Name(flow, task.Status), ["status"] = ended ? Name(flow, task.Status) : Running, ["owner"] = string.Join(" / ", asked),
            ["started"] = Local(started), ["completed"] = ended ? Local(task.EnteredAt) : null, ["mine"] = asked.Any(r => roles.Contains(r, StringComparer.Ordinal)),
        };
    }

    /// <summary>The history of the last run, the oldest first: from the newest row that starts the flow (of a history that has none, all of it). Pure.</summary>
    public static IReadOnlyList<Dictionary<string, object?>> SinceStart(IReadOnlyList<Dictionary<string, object?>> newestFirst)
    {
        var last = newestFirst.ToList().FindIndex(h => h.GetValueOrDefault("transition") is null && h.GetValueOrDefault("action") is null or StartAct);
        return newestFirst.Take(last < 0 ? newestFirst.Count : last + 1).Reverse().ToList();
    }

    private const string StartAct = "Start";

    /// <summary>The rows of <paramref name="history"/> (the oldest first). Pure.</summary>
    public static IEnumerable<Dictionary<string, object?>> HistoryRows(ModelFlow flow, IReadOnlyList<Dictionary<string, object?>> history) => history.Select((h, i) =>
    {
        var transition = h.GetValueOrDefault("transition") as string;
        var act = h.GetValueOrDefault("action") as string ?? (transition is null ? StartAct : flow.Transitions.FirstOrDefault(t => t.Slug == transition)?.Action ?? transition);
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = i + 1, ["actionDate"] = Local(h.GetValueOrDefault("created-at") as DateTime?), ["actionType"] = act, ["fromStage"] = Name(flow, h.GetValueOrDefault("from-status")),
            ["toStage"] = flow.Idle(h.GetValueOrDefault("to-status") as string) ? "" : Name(flow, h.GetValueOrDefault("to-status")), ["decision"] = act == StartAct ? "" : act,
            ["role"] = h.GetValueOrDefault("role") as string ?? "", ["comment"] = h.GetValueOrDefault("comment") as string ?? "",
        };
    });
}
