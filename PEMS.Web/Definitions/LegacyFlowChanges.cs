using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Models;
using PEMS.Domain.Entities;

namespace PEMS.Web.Definitions;

/// <summary>
/// what an installation changed in an old workflow on its administration page goes into the flow, before the running approvals do
/// (<see cref="ModelFlowCutoverStep"/>), by the rule the install has for a customized container: the version in force is compared with the one shipped before
/// it, each stage that differs is put into the delivered flow (<see cref="LegacyFlowStages"/>), and the install publishes the result
/// (<see cref="IDefinitionShipper.CarryAsync"/>). Carried are the stages (their names, hours, roles and rule of the votes; added ones too) and their steps
/// (target, name, permission and the bar for the initiator; added and removed ones too). A condition is written over facts a flow does not know, and one named
/// employee is no role: what has one stays in the old tables and is named in the log. A delivered step without an act is known by its status and its target.
/// </summary>
public static class LegacyFlowChanges
{
    /// <summary>Publishes the changes of the installation; the flow and its <c>legacy</c> block as they are then, or null when nothing was changed or
    /// carried.</summary>
    public static async Task<(ModelFlow Flow, CutoverLegacy Legacy)?> PublishAsync(IServiceProvider services, PEMSDbContext db, PublishedDefinition published,
        CutoverLegacy legacy, ILogger logger, CancellationToken ct)
    {
        if (legacy.Workflow is not { } old || await InForceAsync(db, legacy, ct) is not { } version
            || JsonNode.Parse(published.PayloadJson) is not JsonObject delivered) return null;
        if (legacy.KeepsStatus)   // the steps are the record's own: a stage of the old workflow has no place of its own in them
        {
            if (version is { VersionNumber: > 1 } && version.ChangeSummary?.StartsWith("shipped:", StringComparison.Ordinal) != true)
                logger.LogWarning("The flow {Flow} took the place of the workflow {Module}/{Context}; the changes of this installation were not carried over "
                    + "and stay readable in the old workflow tables.",
                    published.Key, old.Module, old.Context);
            return null;
        }
        var mine = new Overlay(delivered, legacy, published.Key);
        mine.Lay(version);
        var was = new Overlay(delivered, legacy, published.Key);
        if (await ShippedBeforeAsync(db, version, ct) is { } before) was.Lay(before);
        var (flow, unfit) = LegacyFlowStages.Carry(delivered, was.Flow, mine.Flow, ProblemOf);
        foreach (var left in mine.Left.Concat(unfit))
            logger.LogWarning("The flow {Flow}: {Left}; it was not carried over and stays readable in the old workflow tables.", published.Key, left);
        if (flow?.ToJsonString() is not { } payload) return null;

        var done = await services.GetRequiredService<IDefinitionShipper>()
            .CarryAsync(new StoredContainer(SlugKinds.Workflow, $"{old.Module}/{old.Context}", published.AppKey, version.VersionNumber, "{}", null),
            new MovedMember(published.Kind, published.Key, new SectionedDefinition(published.Kind, published.Key, payload, null, null, null, ""),
                new HeldDefinition(published, DefinitionSections.Flow, published.Key, published.AppKey, null)), "system", ct);
        foreach (var left in done.Left) logger.LogWarning("The changes this installation made in {Left} They stay readable in the old workflow tables.", left);
        foreach (var carried in done.Carried) logger.LogInformation("The changes this installation made in {Carried} were carried over.", carried);
        return done.Carried.Count == 0 ? null : (ModelFlow.Parse(published.Key, payload)!, CutoverLegacy.Of(JsonNode.Parse(payload))!);
    }

    /// <summary>What is wrong with a flow, as its kind checks it; null when nothing is.</summary>
    public static string? ProblemOf(JsonObject flow)
        => new WorkflowDefinitionKind().Validate(flow.ToJsonString(), new DefinitionLimits()).Select(e => $"{e.Pointer} {e.Message}").FirstOrDefault();

    /// <summary>The version of the old workflow new approvals ran on: the one its active binding names, else the newest published one; null when there is
    /// none.</summary>
    private static async Task<WorkflowVersion?> InForceAsync(PEMSDbContext db, CutoverLegacy legacy, CancellationToken ct)
    {
        var (module, context) = legacy.Workflow!.Value;
        var binding = await db.WorkflowBindings.AsNoTracking()
            .Where(b => b.IsActive && b.Module == module && b.Context == context && legacy.ObjectTypes.Contains(b.EntityType))
            .OrderByDescending(b => b.WorkflowBindingId).FirstOrDefaultAsync(ct);
        return await Versions(db)
            .Where(v => v.Status == WorkflowVersionStatus.Published
                && (binding == null ? v.Definition!.IsActive && v.Definition.Module == module && v.Definition.Category == context
                : binding.PinnedVersionId == null ? v.WorkflowDefinitionId == binding.WorkflowDefinitionId : v.WorkflowVersionId == binding.PinnedVersionId))
            .OrderByDescending(v => v.VersionNumber).FirstOrDefaultAsync(ct);
    }

    /// <summary>The version the product shipped before <paramref name="version"/> and that was in force once; null when there is none (then every difference to
    /// the delivered flow is a change).</summary>
    private static Task<WorkflowVersion?> ShippedBeforeAsync(PEMSDbContext db, WorkflowVersion version, CancellationToken ct)
        => Versions(db).Where(v => v.WorkflowDefinitionId == version.WorkflowDefinitionId && v.VersionNumber < version.VersionNumber && v.ChangeSummary != null
            && v.ChangeSummary.StartsWith("shipped:")
            && (v.Status == WorkflowVersionStatus.Published || v.Status == WorkflowVersionStatus.Retired)).OrderByDescending(v => v.VersionNumber)
                .FirstOrDefaultAsync(ct);

    private static IQueryable<WorkflowVersion> Versions(PEMSDbContext db)
        => db.WorkflowVersions.AsNoTracking().Include(v => v.Stages).Include(v => v.Transitions);

    /// <summary>One version of the old workflow laid over the delivered flow. Pure.</summary>
    public sealed class Overlay
    {
        private readonly JsonObject _flow;
        private readonly CutoverLegacy _legacy;
        private readonly ModelFlow? _known;
        private readonly Dictionary<int, (WorkflowStage Stage, string Slug)> _stages = [];
        private readonly HashSet<string> _kept = new(StringComparer.Ordinal);
        // steps that stay as they are delivered: what the version says of them cannot be carried
        private readonly HashSet<string> _delivered = new(StringComparer.Ordinal);

        public Overlay(JsonObject delivered, CutoverLegacy legacy, string key)
        {
            _legacy = legacy;
            _flow = (JsonObject)delivered.DeepClone();
            _known = ModelFlow.Parse(key, delivered.ToJsonString());
        }

        /// <summary>What was not carried over, a line each.</summary>
        public List<string> Left { get; } = [];

        /// <summary>The flow as the version says it.</summary>
        public JsonObject Flow => (JsonObject)JsonNode.Parse(_flow.ToJsonString())!;

        private IEnumerable<JsonObject> Statuses => LegacyFlowStages.Items(_flow, "statuses");
        private IEnumerable<JsonObject> Steps => LegacyFlowStages.Items(_flow, "transitions");
        private static string? Slug(JsonObject item) => LegacyFlowStages.Slug(item);
        private static bool Leaves(JsonObject step, string status) => LegacyFlowStages.Leaves(step, status) && LegacyFlowStages.OfPeople(step);
        private static string? Act(JsonObject step) => Str(step["action"]);

        public void Lay(WorkflowVersion version)
        {
            if (_known is null) return;
            foreach (var stage in version.Stages.OrderBy(s => s.StageOrder).ThenBy(s => s.WorkflowStageId))
                _stages[stage.WorkflowStageId] = (stage, StatusOf(stage));
            foreach (var step in version.Transitions.OrderBy(t => t.Priority).ThenBy(t => t.WorkflowTransitionId)) LayStep(step);
            foreach (var (_, slug) in _stages.Values)
                foreach (var gone in Steps.Where(t => Act(t) is not null && Leaves(t, slug) && !_kept.Contains(Slug(t)!) && !_delivered.Contains(Slug(t)!)
                    && !Votes(slug).Contains(Slug(t))).ToList())
                    ((JsonArray)_flow["transitions"]!).Remove(gone);
            foreach (var (stage, slug) in _stages.Values) LayOwner(stage, slug);
            Order();
        }

        private IEnumerable<string?> Votes(string status)
            => Statuses.First(s => Slug(s) == status)["vote"] is JsonObject vote ? [Str(vote["approve"]), Str(vote["reject"])] : [];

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
                Set(vote, "strategy", stage.StageType != "Parallel" ? SlugWorkflowShape.LastVote
                    : stage.ApprovalStrategy switch { "FirstResponse" => "any", "MinimumCount" => "minimum", _ => "all" });
                Set(vote, "minimum", stage.StageType == "Parallel" && stage.ApprovalStrategy == "MinimumCount" ? stage.MinimumApprovalCount : null);
            }
            if (!string.IsNullOrWhiteSpace(stage.EntryCondition)) Left.Add($"the stage '{stage.Name}' has an entry condition ({stage.EntryCondition})");
            if (stage.ResponsibleEmployeeId is { } employee) Left.Add($"the stage '{stage.Name}' names one employee ({employee})");
            return slug;
        }

        /// <summary>Who a stage belongs to: the responsibility it names, or the roles of its steps. An owner the flow already has stays as it is
        /// delivered.</summary>
        private void LayOwner(WorkflowStage stage, string slug)
        {
            var status = Statuses.First(s => Slug(s) == slug);
            if (string.IsNullOrWhiteSpace(stage.ResponsibilityKey)) { status.Remove("responsible"); return; }
            if (_known!.Status(slug) is { } known && known.Actors.Any(a => a.Key == stage.ResponsibilityKey)) return;
            var leaving = Steps.Where(t => Leaves(t, slug)).ToList();
            if (leaving.FirstOrDefault(t => Act(t) == "Approve") is not { } skip || status["vote"] is not null
                || leaving.Any(t => t["from"] is JsonArray { Count: > 1 }))
            {
                Left.Add($"the stage '{stage.Name}' names a responsibility ({stage.ResponsibilityKey})");
                return;
            }
            status["responsible"] = new JsonObject { ["kind"] = SlugWorkflowShape.ResponsibilityKind, ["key"] = stage.ResponsibilityKey,
                ["skip"] = Slug(skip) };
            foreach (var step in leaving) step.Remove("roles");
        }

        private void LayStep(WorkflowTransition t)
        {
            if (t.FromStageId is not { } from || !_stages.TryGetValue(from, out var stage))
            {
                if (t.ToStageId is { } first && _stages.TryGetValue(first, out var entered))
                    foreach (var s in Statuses) Set(s, "initial", Slug(s) == entered.Slug ? true : null);
                return;
            }
            var to = t.ToStageId is { } next && _stages.TryGetValue(next, out var into) ? into.Slug : End(t.ActionType);
            var leaving = Steps.Where(x => Leaves(x, stage.Slug)).ToList();
            var step = leaving.FirstOrDefault(x => Act(x) == t.ActionType) ?? leaving.FirstOrDefault(x => Act(x) is null && Str(x["to"]) == to);
            if (!string.IsNullOrWhiteSpace(t.ConditionExpression))
            {
                Left.Add($"the step '{t.ActionType}' of the stage '{stage.Stage.Name}' has a condition ({t.ConditionExpression})");
                if (step is not null) _delivered.Add(Slug(step)!);
                return;
            }
            if (step is null)
            {
                if (leaving.Any(x => Act(x) is null)) { Left.Add($"the step '{t.ActionType}' of the stage '{stage.Stage.Name}' leads to '{to}'"); return; }
                step = new JsonObject { ["slug"] = Free(Application.Definitions.Slug.FromName($"{t.ActionType} {stage.Slug}"), Steps),
                    ["title"] = Text(t.ActionType, t.ActionType), ["from"] = new JsonArray(stage.Slug), ["action"] = t.ActionType };
                ((JsonArray)_flow["transitions"]!).Add((JsonNode)step);
            }
            else if (_kept.Contains(Slug(step)!)) return;   // the first by priority was taken
            _kept.Add(Slug(step)!);
            Set(step, "to", to);
            if (t.Label is { Length: > 0 } label) Title(step, label, t.LabelFa);
            if (!_legacy.Permissions.Contains(t.RequiredPermission ?? ""))
                Set(step, "permission", string.IsNullOrWhiteSpace(t.RequiredPermission) ? null : t.RequiredPermission);
            Set(step, "forbidInitiator", t.ForbidInitiator ? true : null);
            var roles = (stage.Stage.ResponsibleRole ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (roles.Length > 0 && string.IsNullOrWhiteSpace(stage.Stage.ResponsibilityKey))
                step["roles"] = new JsonArray(roles.Select(r => (JsonNode?)r).ToArray());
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
            => item["title"] = Text(en, !string.IsNullOrWhiteSpace(fa) ? fa : item["title"] is { } now && Str(now["en"]) == en ? Str(now["fa"]) ?? en : en);

        /// <summary>Writes a property, or takes it away for null.</summary>
        private static void Set(JsonObject item, string name, JsonNode? value)
        {
            if (value is null) item.Remove(name);
            else item[name] = value;
        }
    }
}
