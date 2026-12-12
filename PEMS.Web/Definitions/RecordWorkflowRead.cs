using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.Web.Models;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1012 (ADR-0017): the workflow of one record for a definition detail page. Data source:
/// <c>{ "kind": "grid", "provider": "record-workflow", "parameters": { "recordType": "km-article", "workflow": "km-article-review" } }</c>, read as
/// <c>/d/{key}?f.id={{params.id|url}}&amp;f.part=stages</c>. Every row has a <c>part</c>:
/// <list type="bullet">
/// <item><c>instance</c>: one row with instanceId, status, stage, started, completed.</item>
/// <item><c>stage</c>: key, label in the reader's language, state (done | current | upcoming | rejected), order. A <c>stepper</c> reads it through <c>bindings.steps</c>.</item>
/// <item><c>action</c>: actionType, label, tone, allowed, deniedReason, target, requireComment, confirm (mapped by <see cref="WorkflowComponents.Actions"/>, as the Razor screens do). These are the actions the engine offers the signed-in user; a <c>workflow-action-bar</c> reads them through <c>bindings.workflowActions</c>.</item>
/// <item><c>history</c>: title, detail (from → to), actor, comment, when, tone (<see cref="WorkflowComponents.History(IEnumerable{WorkflowHistorySummaryItem}, bool, Func{int?, string?}?, Func{string?, string?}?)"/>). A <c>workflow-history</c> reads it through <c>bindings.workflowHistory</c>, or a grid shows it.</item>
/// </list>
/// Without <c>f.part</c> all rows come. The user needs the read right of the record type and must see the row (row access, SCRUM-1005). A record without a workflow gives no rows.
/// No module key is in the code: the module comes from the workflow definition the data source names. The engine checks an action again when it runs (<c>workflow.execute</c>).
/// </summary>
public sealed class RecordWorkflowProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    /// <summary>SCRUM-1283: the read of the record type, as the run checks it once a record is named.</summary>
    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public string Key => "record-workflow";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>The values <c>f.part</c> may take.</summary>
    public static readonly IReadOnlySet<string> Parts = new HashSet<string>(StringComparer.Ordinal) { "instance", "stages", "actions", "history" };

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (EntityJson.Str(parameters?["workflow"]) is not { } key || !RecordSql.TypeKey.IsMatch(key))
            errors.Add(new("/workflow", "required", "Def_Err_Required", "parameters.workflow is the key of the workflow definition the record type runs."));
        return errors;
    }

    /// <summary>The stepper state of a stage status of the read model.</summary>
    public static string State(string? status) => status switch
    {
        "Completed" or "Skipped" => "done",
        "Current" => "current",
        "Rejected" or "Cancelled" => "rejected",
        _ => "upcoming",
    };

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        string? Filter(string name) => request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
        if (!int.TryParse(Filter("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return ([], 0);
        var part = Filter("part") is { Length: > 0 } p ? p : null;
        if (part is not null && !Parts.Contains(part)) throw new GridQueryException("part is instance, stages, actions or history.");
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (gated, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);   // SCRUM-1283: the gate MayAsync asks
        var type = gated ?? throw new GridQueryException("unknown record type");
        if (!may) throw new UnauthorizedAccessException();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await RecordFields.RowAsync(db, type, id, ct) is null || !await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct)) return ([], 0);
        var workflow = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("workflow", request.Parameters.GetValueOrDefault("workflow") ?? "", "core", ct);
        var module = workflow is null ? null : WorkflowDefinitionKind.Identity(workflow.PayloadJson).Module;
        if (module is null) return ([], 0);
        var employeeId = request.UserName is null ? null : await db.Users.Where(u => u.UserName == request.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
        var view = await services.GetRequiredService<IWorkflowReadModelService>().GetRuntimeViewForEntityAsync(module, type.Key, id, new WorkflowUserContext(employeeId, request.Roles.ToList()), ct);
        if (view is null) return ([], 0);
        var actors = new Dictionary<int, string>();
        if (part is null or "history")
        {
            var ids = view.HistorySummary.Where(h => h.UserId is not null).Select(h => h.UserId!.Value).Distinct().ToList();   // the history keeps the employee id of the actor
            if (ids.Count > 0)
                foreach (var e in await db.Employees.AsNoTracking().Where(e => ids.Contains(e.EmployeeId)).Select(e => new { e.EmployeeId, e.FirstName, e.LastName }).ToListAsync(ct))
                    actors[e.EmployeeId] = $"{e.FirstName} {e.LastName}".Trim();
        }
        var rows = Rows(view, request.Culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase), part, actors);
        return (rows, rows.Count);
    }

    /// <summary>The rows of a runtime view for one part (all parts when null); <paramref name="actors"/> names the employees of the history.</summary>
    public static List<object> Rows(WorkflowRuntimeViewModel view, bool fa, string? part, IReadOnlyDictionary<int, string>? actors = null)
    {
        var rows = new List<object>();
        if (part is null or "instance")
            rows.Add(new Dictionary<string, object?>
            {
                ["part"] = "instance", ["instanceId"] = view.WorkflowInstanceId, ["status"] = view.Status, ["stage"] = Stage(view.Stages.FirstOrDefault(s => s.StageId == view.CurrentStageId), fa) ?? view.CurrentStageName,
                ["started"] = view.StartDate, ["completed"] = view.CompletionDate,
            });
        if (part is null or "stages")
            foreach (var s in view.Stages.OrderBy(s => s.Order))
                rows.Add(new Dictionary<string, object?> { ["part"] = "stage", ["instanceId"] = view.WorkflowInstanceId, ["key"] = s.BusinessStatus, ["label"] = Stage(s, fa), ["state"] = State(s.Status), ["order"] = s.Order });
        string? StageOf(string? name) => name is null ? null : Stage(view.Stages.FirstOrDefault(s => s.Name == name), fa) ?? name;   // the engine keeps the English name
        if (part is null or "actions")
            foreach (var a in WorkflowComponents.Actions(view.Status == "Running" ? view.AvailableActions : [], fa, fa ? "این کار برگشت‌پذیر نیست. ادامه می‌دهید؟" : "This cannot be undone. Continue?", StageOf))
                rows.Add(new Dictionary<string, object?>
                {
                    ["part"] = "action", ["instanceId"] = view.WorkflowInstanceId, ["actionType"] = a.ActionType, ["label"] = a.Label, ["tone"] = a.Tone,
                    ["allowed"] = a.Allowed, ["deniedReason"] = a.DeniedReason, ["target"] = a.Target, ["requireComment"] = a.RequireComment, ["confirm"] = a.Confirm,
                });
        if (part is null or "history")
            foreach (var h in WorkflowComponents.History(view.HistorySummary.OrderByDescending(h => h.ActionDate), fa, id => id is { } uid && actors is not null && actors.TryGetValue(uid, out var name) ? name : null, StageOf))
                rows.Add(new Dictionary<string, object?>
                {
                    ["part"] = "history", ["instanceId"] = view.WorkflowInstanceId, ["title"] = h.Title, ["detail"] = h.Detail, ["actor"] = h.Actor, ["comment"] = h.Comment, ["when"] = h.When, ["tone"] = h.Tone,
                });
        return rows;
    }

    private static string? Stage(WorkflowStageView? s, bool fa) => s is null ? null : fa && !string.IsNullOrWhiteSpace(s.NameFa) ? s.NameFa : s.Name;
}
