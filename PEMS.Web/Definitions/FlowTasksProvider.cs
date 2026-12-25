using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Localization;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Helpers;
using PEMS.Web.Resources;

namespace PEMS.Web.Definitions;

// SCRUM-1087: flow-tasks, a data source of the workflow steps waiting for the signed-in user, of every flow (IMyWorkService: the tasks of the workflow platform and those of the model flows).
//   { "kind": "grid", "provider": "flow-tasks" }
// Columns: workflowInstanceStageId, module, moduleLabel, type (the record type the step belongs to), stage, isPersonal, recordId, recordPath ("" when the record has no page), assignedDate,
// dueDate, isOverdue; overdue first, then the ones assigned to the user in person, then by due date. It has no parameters and asks no permission: the employee and the roles are always those of
// the request, so everyone reads their own steps only. Counts and groups of it are the work of rows-pipeline.
public sealed class FlowTasksProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public const string ProviderKey = "flow-tasks";
    public const int PageSize = 100, MaxPages = 50;

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
        => (parameters ?? []).Select(p => new DefinitionFieldError("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of flow-tasks; it has none.")).ToList();

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var tasks = services.GetRequiredService<IMyWorkService>();
        var localizer = services.GetRequiredService<IStringLocalizer<SharedResource>>();
        var targets = await ModuleSettings.MapAsync(services.GetRequiredService<IDefinitionStore>(), ModuleSettings.LinkTargets);
        var employee = SignedInUser.From(services, request.UserName).EmployeeId ?? 0;
        var rows = new List<Dictionary<string, object?>>();
        for (var page = 1; page <= MaxPages; page++)
        {
            var read = (await tasks.GetApprovalsAsync(employee, request.Roles.ToList(), null, false, false, page, PageSize)).Page;
            rows.AddRange(read.Items.Select(task => Row(task, targets, request.Culture, (key, fallback) => Label(localizer, key, fallback, request.Culture))));
            if (read.Items.Count == 0 || rows.Count >= read.TotalCount) break;
        }
        return GridRows.Page(rows, request.Grid, new HashSet<string>());
    }

    /// <summary>One step as a row: the module by its own title (else the text of its key), the stage by the name the flow gives in this language, the page of the record. Pure.</summary>
    public static Dictionary<string, object?> Row(MyApprovalItemDto task, IReadOnlyDictionary<string, string>? targets, string? culture, Func<string, string, string> label)
    {
        var fa = string.Equals(culture, "fa", StringComparison.OrdinalIgnoreCase);
        var title = fa ? task.ModuleTitleFa ?? task.ModuleTitle : task.ModuleTitle ?? task.ModuleTitleFa;
        return new(StringComparer.Ordinal)
        {
            ["workflowInstanceStageId"] = task.WorkflowInstanceStageId,
            ["module"] = task.Module,
            ["moduleLabel"] = title ?? label("MyWork_Module_" + task.Module, task.Module),
            ["type"] = task.BusinessObjectType,
            ["stage"] = !fa ? task.StageName : !string.IsNullOrWhiteSpace(task.StageNameFa) ? task.StageNameFa : label(WorkflowStageLabels.ResourceKey(task.StageName), task.StageName),
            ["isPersonal"] = task.IsPersonal,
            ["recordId"] = task.BusinessObjectId,
            ["recordPath"] = task.RecordPath ?? WorkflowTaskLinks.TryGetPath(task.BusinessObjectType, task.BusinessObjectId, targets, task.Flow) ?? "",
            ["assignedDate"] = task.AssignedDate,
            ["dueDate"] = task.DueDate,
            ["isOverdue"] = task.IsOverdue,
        };
    }

    private static string Label(IStringLocalizer<SharedResource> localizer, string key, string fallback, string? culture)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            if (!string.IsNullOrWhiteSpace(culture)) CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var text = localizer[key];
            return text.ResourceNotFound ? fallback : text.Value;
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}
