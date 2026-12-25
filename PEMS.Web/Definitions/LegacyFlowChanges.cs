using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Models;
using PEMS.Domain.Entities;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1399: what an installation changed in an old workflow on its administration page goes into the flow, before the running approvals do (<see cref="ModelFlowCutoverStep"/>): the version in
/// force there is laid over the flow that is delivered, and a difference is published as a version of the installation, as the definition editor would. Carried are the stages (their names, hours,
/// roles and rule of the votes; added ones too) and the steps (their target, name, permission and the bar for the initiator; added and removed ones too). A condition is written over facts a flow
/// does not know, and one named employee is no role: what has one stays in the old tables and is named in the log. A delivered step without an act is known by its status and its target.
/// </summary>
public static class LegacyFlowChanges
{
    private const string Actor = "system";

    /// <summary>Publishes the changes of the installation; the flow and its <c>legacy</c> block as they are then, or null when nothing was changed or it could not be published.</summary>
    public static async Task<(ModelFlow Flow, CutoverLegacy Legacy)?> PublishAsync(IServiceProvider services, PEMSDbContext db, PublishedDefinition published, CutoverLegacy legacy, ILogger logger, CancellationToken ct)
    {
        if (legacy.Workflow is null || await InForceAsync(db, legacy, ct) is not { } version || JsonNode.Parse(published.PayloadJson) is not JsonObject delivered) return null;
        var change = new Overlay(delivered, legacy, published.Key);
        change.Lay(version);
        foreach (var left in change.Left) logger.LogWarning("The flow {Flow}: {Left}; it was not carried over and stays readable in the old workflow tables.", published.Key, left);
        if (change.Changed() is not { } payload) return null;
        var workbench = services.GetRequiredService<IDefinitionWorkbench>();
        var saved = await workbench.SaveDraftAsync(SlugKinds.Workflow, published.Key, published.AppKey, payload.ToJsonString(), $"The changes of this installation in the workflow {legacy.Workflow}", Actor);
        var done = saved.Success ? await workbench.PublishAsync($"{published.AppKey}:{SlugKinds.Workflow}:{published.Key}", Actor) : saved;
        if (!done.Success)
        {
            logger.LogError("The changes this installation made in the workflow {Workflow} could not be published as {Flow}: {Error}. The delivered flow runs; the changes wait as a draft.", legacy.Workflow, published.Key, done.Error);
            return null;
        }
        logger.LogInformation("The changes this installation made in the workflow {Workflow} are a version of the flow {Flow} now.", legacy.Workflow, published.Key);
        return (ModelFlow.Parse(published.Key, payload.ToJsonString())!, CutoverLegacy.Of(payload)!);
    }

    /// <summary>The version of the old workflow new approvals ran on: the one its active binding names, else the newest published one; null when there is none.</summary>
    private static async Task<WorkflowVersion?> InForceAsync(PEMSDbContext db, CutoverLegacy legacy, CancellationToken ct)
    {
        var (module, context) = legacy.Workflow!.Value;
        var binding = await db.WorkflowBindings.AsNoTracking().Where(b => b.IsActive && b.Module == module && b.Context == context && legacy.ObjectTypes.Contains(b.EntityType))
            .OrderByDescending(b => b.WorkflowBindingId).FirstOrDefaultAsync(ct);
        return await db.WorkflowVersions.AsNoTracking().Include(v => v.Stages).Include(v => v.Transitions)
            .Where(v => v.Status == WorkflowVersionStatus.Published && (binding == null ? v.Definition!.IsActive && v.Definition.Module == module && v.Definition.Category == context
                : binding.PinnedVersionId == null ? v.WorkflowDefinitionId == binding.WorkflowDefinitionId : v.WorkflowVersionId == binding.PinnedVersionId))
            .OrderByDescending(v => v.VersionNumber).FirstOrDefaultAsync(ct);
    }

    /// <summary>One version of the old workflow laid over the delivered flow. Pure.</summary>
    public sealed class Overlay
    {
        private readonly JsonObject _delivered;
        private readonly JsonObject _flow;
        private readonly CutoverLegacy _legacy;
        private readonly ModelFlow? _known;
        private readonly Dictionary<int, (WorkflowStage Stage, string Slug)> _stages = [];
        private readonly HashSet<string> _kept = new(StringComparer.Ordinal);

        public Overlay(JsonObject delivered, CutoverLegacy legacy, string key)
        {
            (_delivered, _legacy) = (delivered, legacy);
            _flow = (JsonObject)delivered.DeepClone();
            _known = ModelFlow.Parse(key, delivered.ToJsonString());
        }

        /// <summary>What was not carried over, a line each.</summary>
        public List<string> Left { get; } = [];

        private IEnumerable<JsonObject> Statuses => ((JsonArray)_flow["statuses"]!).OfType<JsonObject>();
        private IEnumerable<JsonObject> Steps => ((JsonArray)_flow["transitions"]!).OfType<JsonObject>();
        private static string? Slug(JsonObject item) => EntityJson.Str(item["slug"]);
        private static bool Leaves(JsonObject step, string status) => (step["from"] as JsonArray ?? []).Any(f => EntityJson.Str(f) == status);
        private static string? Act(JsonObject step) => EntityJson.Str(step["action"]);
        private static bool OfPeople(JsonObject step) => EntityJson.Str(step["by"]) != "step";   // a step a page takes on its own was none of the old workflow

        /// <summary>The changed flow; null when the version says what the flow says, or leaves a status without a step.</summary>
        public JsonObject? Changed()
        {
            if (_stages.Values.Where(s => !Steps.Any(t => OfPeople(t) && Leaves(t, s.Slug))).Select(s => s.Stage.Name).FirstOrDefault() is { } stuck)
            {
                Left.Add($"without what is named here nobody could leave the stage '{stuck}', so none of the changes was taken");
                return null;
            }
            var written = JsonNode.Parse(_flow.ToJsonString());
            return JsonNode.DeepEquals(written, JsonNode.Parse(_delivered.ToJsonString())) ? null : (JsonObject)written!;
        }

        public void Lay(WorkflowVersion version)
        {
            if (_known is null) return;
            foreach (var stage in version.Stages.OrderBy(s => s.StageOrder).ThenBy(s => s.WorkflowStageId)) _stages[stage.WorkflowStageId] = (stage, StatusOf(stage));
            foreach (var step in version.Transitions.OrderBy(t => t.Priority).ThenBy(t => t.WorkflowTransitionId)) LayStep(step);
            foreach (var (_, slug) in _stages.Values)
                foreach (var gone in Steps.Where(t => Act(t) is not null && OfPeople(t) && Leaves(t, slug) && !_kept.Contains(Slug(t)!) && !Votes(slug).Contains(Slug(t))).ToList())
                    ((JsonArray)_flow["transitions"]!).Remove(gone);
            foreach (var (stage, slug) in _stages.Values) LayOwner(stage, slug);
            Order();
        }

        private IEnumerable<string?> Votes(string status)
            => Statuses.First(s => Slug(s) == status)["vote"] is JsonObject vote ? [EntityJson.Str(vote["approve"]), EntityJson.Str(vote["reject"])] : [];

        /// <summary>The status of a stage with what the version says of it; a new one for a stage the flow does not have.</summary>
        private string StatusOf(WorkflowStage stage)
        {
            var slug = _legacy.StatusOf(_known!, stage);
            if (slug is null)
            {
                slug = Free(Application.Definitions.Slug.FromName(stage.Name) is { Length: > 0 } name ? name : "stage-" + stage.StageOrder, Statuses);
                ((JsonArray)_flow["statuses"]!).Add((JsonNode)new JsonObject { ["slug"] = slug });
                (_flow["legacy"]!["stages"] as JsonObject)![stage.BusinessStatus ?? stage.Name] = slug;
            }
            var status = Statuses.First(s => Slug(s) == slug);
            Title(status, stage.Name, stage.NameFa);
            Set(status, "slaHours", stage.TimeoutHours);
            Set(status, "escalationRole", stage.EscalationRole);
            if (status["vote"] is JsonObject vote)
            {
                Set(vote, "strategy", stage.StageType != "Parallel" ? SlugWorkflowShape.LastVote : stage.ApprovalStrategy switch { "FirstResponse" => "any", "MinimumCount" => "minimum", _ => "all" });
                Set(vote, "minimum", stage.StageType == "Parallel" && stage.ApprovalStrategy == "MinimumCount" ? stage.MinimumApprovalCount : null);
            }
            if (!string.IsNullOrWhiteSpace(stage.EntryCondition)) Left.Add($"the stage '{stage.Name}' has an entry condition ({stage.EntryCondition})");
            if (stage.ResponsibleEmployeeId is { } employee) Left.Add($"the stage '{stage.Name}' names one employee ({employee})");
            return slug;
        }

        /// <summary>Who a stage belongs to: the responsibility it names, or the roles of its steps. An owner the flow already has stays as it is delivered.</summary>
        private void LayOwner(WorkflowStage stage, string slug)
        {
            var status = Statuses.First(s => Slug(s) == slug);
            if (string.IsNullOrWhiteSpace(stage.ResponsibilityKey)) { status.Remove("responsible"); return; }
            if (_known!.Status(slug) is { } known && known.Actors.Any(a => a.Key == stage.ResponsibilityKey)) return;
            var leaving = Steps.Where(t => OfPeople(t) && Leaves(t, slug)).ToList();
            if (leaving.FirstOrDefault(t => Act(t) == "Approve") is not { } skip || status["vote"] is not null || leaving.Any(t => t["from"] is JsonArray { Count: > 1 }))
            {
                Left.Add($"the stage '{stage.Name}' names a responsibility ({stage.ResponsibilityKey})");
                return;
            }
            status["responsible"] = new JsonObject { ["kind"] = SlugWorkflowShape.ResponsibilityKind, ["key"] = stage.ResponsibilityKey, ["skip"] = Slug(skip) };
            foreach (var step in leaving) step.Remove("roles");
        }

        private void LayStep(WorkflowTransition t)
        {
            if (t.FromStageId is not { } from || !_stages.TryGetValue(from, out var stage))
            {
                if (t.ToStageId is { } first && _stages.TryGetValue(first, out var entered)) foreach (var s in Statuses) Set(s, "initial", Slug(s) == entered.Slug ? true : null);
                return;
            }
            var to = t.ToStageId is { } next && _stages.TryGetValue(next, out var into) ? into.Slug : End(t.ActionType);
            var leaving = Steps.Where(x => OfPeople(x) && Leaves(x, stage.Slug)).ToList();
            var step = leaving.FirstOrDefault(x => Act(x) == t.ActionType) ?? leaving.FirstOrDefault(x => Act(x) is null && EntityJson.Str(x["to"]) == to);
            if (!string.IsNullOrWhiteSpace(t.ConditionExpression)) { Left.Add($"the step '{t.ActionType}' of the stage '{stage.Stage.Name}' has a condition ({t.ConditionExpression})"); return; }
            if (step is null)
            {
                if (leaving.Any(x => Act(x) is null)) { Left.Add($"the step '{t.ActionType}' of the stage '{stage.Stage.Name}' leads to '{to}'"); return; }
                step = new JsonObject { ["slug"] = Free(Application.Definitions.Slug.FromName($"{t.ActionType} {stage.Slug}"), Steps), ["title"] = Text(t.ActionType, t.ActionType), ["from"] = new JsonArray(stage.Slug), ["action"] = t.ActionType };
                ((JsonArray)_flow["transitions"]!).Add((JsonNode)step);
            }
            else if (_kept.Contains(Slug(step)!)) return;   // the first by priority was taken
            _kept.Add(Slug(step)!);
            Set(step, "to", to);
            if (t.Label is { Length: > 0 } label) Title(step, label, t.LabelFa);
            if (!_legacy.Permissions.Contains(t.RequiredPermission ?? "")) Set(step, "permission", string.IsNullOrWhiteSpace(t.RequiredPermission) ? null : t.RequiredPermission);
            Set(step, "forbidInitiator", t.ForbidInitiator ? true : null);
            var roles = (stage.Stage.ResponsibleRole ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (roles.Length > 0 && string.IsNullOrWhiteSpace(stage.Stage.ResponsibilityKey)) step["roles"] = new JsonArray(roles.Select(r => (JsonNode?)r).ToArray());
        }

        /// <summary>The status a run ends in by an act; one the delivered flow could not end in is added.</summary>
        private string End(string action)
        {
            if (_legacy.End(action) is { } known) return known;
            var name = action == "Cancel" ? "cancelled" : "rejected";
            if (Statuses.All(s => Slug(s) != name))
            {
                var (en, fa) = (WorkflowComponents.Taken(action, false).Title, WorkflowComponents.Taken(action, true).Title);
                ((JsonArray)_flow["statuses"]!).Add((JsonNode)new JsonObject { ["slug"] = name, ["title"] = Text(en, fa), ["final"] = true, ["aside"] = true });
                _flow["legacy"]![name] = name;
            }
            return name;
        }

        /// <summary>The stages in their order, then the ends and what the version does not have.</summary>
        private void Order()
        {
            var order = _stages.Values.Select(s => s.Slug).ToList();
            var sorted = Statuses.OrderBy(s => order.IndexOf(Slug(s)!) is >= 0 and var at ? at : int.MaxValue).Select(s => s.DeepClone()).ToArray();
            _flow["statuses"] = new JsonArray(sorted);
        }

        private static string Free(string wanted, IEnumerable<JsonObject> taken)
        {
            var slugs = taken.Select(Slug).ToHashSet();
            return Enumerable.Range(1, 1000).Select(n => n == 1 ? wanted : $"{wanted}-{n}").First(s => !slugs.Contains(s));
        }

        private static JsonObject Text(string en, string fa) => new() { ["fa"] = fa, ["en"] = en };

        private static void Title(JsonObject item, string en, string? fa)
            => item["title"] = Text(en, !string.IsNullOrWhiteSpace(fa) ? fa : item["title"] is { } now && EntityJson.Str(now["en"]) == en ? EntityJson.Str(now["fa"]) ?? en : en);

        /// <summary>Writes a property, or takes it away for null.</summary>
        private static void Set(JsonObject item, string name, JsonNode? value)
        {
            if (value is null) item.Remove(name);
            else item[name] = value;
        }
    }
}
