using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// Workflow-rows, the flow of the records of a model as plain rows, for a pipeline or a page grid (model-workflow gives the parts of the workflow components
// instead). Texts are in the language of the reader; step and status are the words a definition compares with.
// rows: instance the flow of the record of the filter id.
public sealed class WorkflowRowsProvider(IServiceScopeFactory scopes) : DefinitionHandler(ProviderKey), IGridDataProvider, IAccessGate<GridDataRequest>,
    IReadsUnderPermission
{
    public const string ProviderKey = "workflow-rows", Instance = "instance", History = "history", Tasks = "tasks", Running = "Running";

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);
        FlowStep.CheckFlow(parameters, errors);
        if (Str(parameters?["rows"]) is not (Instance or History or Tasks)) errors.WrongType("/rows", $"rows is {Instance}, {History} or {Tasks}.");
    }

    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (gated, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);
        if (gated is null) throw new GridQueryException("unknown model");
        if (!may) throw new UnauthorizedAccessException();
        if (await FlowPlace.NamedAsync(services, gated, request.Parameters.GetValueOrDefault(FlowStep.Flow), ct) is not { } type
            || await ModelFlows.ForAsync(services, type, ct) is not { } flow) return ([], 0);
        var db = services.GetRequiredService<PEMSDbContext>();
        (IReadOnlyList<object>, int) Page(IEnumerable<Dictionary<string, object?>> rows, params string[] taken)
            => GridRows.Page(rows, request.Grid, taken.ToHashSet(StringComparer.OrdinalIgnoreCase));

        if (request.Parameters.GetValueOrDefault("rows") == Tasks)
        {
            if (await ModelFlowActors.EmployeeOfAsync(db, request.UserName, ct) is not { } employee) return ([], 0);   // a task is an employee's
            var waiting = await ModelInbox.PendingAsync(services, [(type, flow)], employee, request.Roles, request.UserName, ct);
            var persian = request.Culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);
            return Page(waiting.OrderBy(t => t.AssignedDate).ThenBy(t => t.BusinessObjectId)
                .Select(t => new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = t.BusinessObjectId,
                    ["stage"] = persian ? t.StageNameFa ?? t.StageName : t.StageName, ["since"] = t.AssignedDate }));
        }

        var asked = request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, "id", StringComparison.OrdinalIgnoreCase))?.Value;
        if (!int.TryParse(asked, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || !await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct)) return ([], 0);
        var history = SinceStart(await ModelFlows.HistoryAsync(db, type, id, ct));
        if (request.Parameters.GetValueOrDefault("rows") == History) return Page(HistoryRows(flow, history, request.Culture), "id");
        if (await ModelFlowActors.OpenTaskAsync(db, type, id, ct) is not { } task) return ([], 0);
        var slots = flow.Status(task.Status)?.Vote is null ? null : await ModelFlowActors.SlotsAsync(db, type, id, task.Status, ct);
        var started = history.Count > 0 ? history[0].GetValueOrDefault("created-at") as DateTime? : null;
        return Page([InstanceRow(flow, id, task, started, slots, request.Roles, request.Culture)], "id");
    }

    private static DateTime? Local(DateTime? utc) => utc is { } at ? Clock.Local(at) : null;

    private static string Name(ModelFlow flow, object? slug, string culture) => slug is string s ? flow.Status(s)?.Title(culture) ?? s : "";

    /// <summary>The row of the flow of a record that stands in <paramref name="task"/>; <paramref name="slots"/> are the votes of a status with a vote.
    /// Pure.</summary>
    public static Dictionary<string, object?> InstanceRow(ModelFlow flow, int id, FlowTask task, DateTime? started, IReadOnlyList<VoteSlot>? slots,
        IReadOnlyCollection<string> roles, string culture)
    {
        var ended = flow.Idle(task.Status);
        var asked = ended ? [] : slots is null
            ? flow.Leaving(task.Status).Where(t => t.Inbox).SelectMany(t => t.Roles).Distinct(StringComparer.Ordinal).ToList()
            : slots.Where(s => s.Decision == "Pending").Select(s => s.Participant[(s.Participant.IndexOf(':') + 1)..]).ToList();
        return new(StringComparer.Ordinal)
        {
            ["id"] = id, ["recordId"] = id, ["stage"] = ended ? "" : Name(flow, task.Status, culture),
                ["step"] = ended ? "" : task.Status, ["status"] = ended ? Name(flow, task.Status, "en") : Running,
            ["statusText"] = ended ? Name(flow, task.Status, culture) : EngineText("workflow.running").Resolve(CultureInfo.GetCultureInfo(culture)),
            ["owner"] = string.Join(" / ", asked),
            ["started"] = Local(started), ["completed"] = ended ? Local(task.EnteredAt)
                : null, ["mine"] = asked.Any(r => roles.Contains(r, StringComparer.Ordinal)),
        };
    }

    /// <summary>The history of the last run, the oldest first: from the newest row that starts the flow (of a history that has none, all of it).
    /// Pure.</summary>
    public static IReadOnlyList<Dictionary<string, object?>> SinceStart(IReadOnlyList<Dictionary<string, object?>> newestFirst)
    {
        var last = newestFirst.ToList().FindIndex(h => h.GetValueOrDefault("transition") is null && h.GetValueOrDefault("action") is null or StartAct);
        return newestFirst.Take(last < 0 ? newestFirst.Count : last + 1).Reverse().ToList();
    }

    private const string StartAct = "Start";

    public static IEnumerable<Dictionary<string, object?>> HistoryRows(ModelFlow flow, IReadOnlyList<Dictionary<string, object?>> history, string culture)
        => history.Select((h, i) =>
    {
        var step = h.GetValueOrDefault("transition") is string slug ? flow.Transitions.FirstOrDefault(t => t.Slug == slug) : null;
        var act = h.GetValueOrDefault("action") as string ?? step?.Action ?? h.GetValueOrDefault("transition") as string ?? StartAct;
        var said = DefaultTexts.FlowAct(act) is { } known ? DefaultTexts.Text("flowAct." + known.Key).Resolve(CultureInfo.GetCultureInfo(culture))
            : step?.Title(culture) ?? act;
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = i + 1, ["actionDate"] = Local(h.GetValueOrDefault("created-at") as DateTime?), ["actionType"] = said,
                ["fromStage"] = Name(flow, h.GetValueOrDefault("from-status"), culture),
            ["toStage"] = flow.Idle(h.GetValueOrDefault("to-status") as string) ? ""
                : Name(flow, h.GetValueOrDefault("to-status"), culture), ["decision"] = act == StartAct ? "" : said,
            ["role"] = h.GetValueOrDefault("role") as string ?? "", ["comment"] = h.GetValueOrDefault("comment") as string ?? "",
        };
    });
}
