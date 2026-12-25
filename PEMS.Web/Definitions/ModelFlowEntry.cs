using System.Globalization;
using PEMS.Application.ActorResolution;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.WorkflowPlatform.Entities;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Web.Definitions;

/// <summary>The entry of a record into a status.</summary>
public static partial class ModelFlows
{
    /// <summary>The entry into a status of a record on SQL (SCRUM-1304 B2, B10: its task, its owner's candidates, its skips).</summary>
    public sealed class FlowEntry(IServiceProvider services, PEMSDbContext db, RecordType type, Dictionary<string, object?> row, RecordField statusField, int? initiator,
        ActionInvocation invocation) : IFlowEntry
    {
        private int Id => Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
        /// <summary>SCRUM-1069: the flow, for its facts.</summary>
        public ModelFlow? Flow { get; init; }
        /// <summary>SCRUM-1386: an employee who may take the step besides those its rule finds.</summary>
        public int? Also { get; init; }
        private Dictionary<string, object?>? _facts;
        private int? _task;   // SCRUM-1304 (E1-B11): the task OpenAsync wrote, for the votes on it

        public async Task<IReadOnlyList<string>> VotersAsync(FlowStatus status, CancellationToken ct)
        {
            if (status.Vote is not { } vote) return [];
            if (vote.Each is { } each) return Listed(each.Field, FlowVoteEach.Prefix);   // SCRUM-1250 (G1): one voter group per value of the record's list field
            if (vote.Roles.Count > 0) return vote.Roles.Select(r => "role:" + r).ToList();
            if (vote.Field is { } field) return Listed(field, "user:");
            return await AskAsync(vote.Function, status, ct) is { Ok: true } result
                ? (result.Actors ?? []).Distinct().Select(e => "employee:" + e.ToString(CultureInfo.InvariantCulture)).ToList() : [];
        }

        /// <summary>The values a field of the record lists, each once behind the <paramref name="prefix"/> of a participant.</summary>
        private List<string> Listed(string field, string prefix)
            => (Convert.ToString(row.GetValueOrDefault(field), CultureInfo.InvariantCulture) ?? "").Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(v => prefix + v).ToList();

        /// <summary>What the named function <paramref name="name"/> says about the entry into the status, as a check (it writes nothing); null when there is no such function.</summary>
        private async Task<NamedFunctionResult?> AskAsync(string? name, FlowStatus status, CancellationToken ct)
            => Function(services, name) is not { } function ? null
                : await function.RunAsync(new NamedFunctionCall(type.Key, Id, new Dictionary<string, object?>(row, StringComparer.Ordinal), "", status.Slug, status.Slug, invocation.UserName,
                    invocation.Roles, services) { Check = true }, ct);

        public async Task OpenVoteAsync(FlowStatus status, IReadOnlyList<string> voters, CancellationToken ct)
        {
            if (_task is not { } task) return;
            RecordSql.IsModelKey(type.Key, out var module, out var model);
            foreach (var voter in voters)
                await RecordDb.ExecuteAsync(db, ModelFlowActors.VoteInsert, [task, module, model, Id, status.Slug, voter, invocation.UserName], ct);
        }

        public async Task<FlowResolution> ResolveAsync(FlowStatus status, CancellationToken ct) => (await ByRuleAsync(status, ct)).With(Also);

        private async Task<FlowResolution> ByRuleAsync(FlowStatus status, CancellationToken ct)
        {
            // SCRUM-1304 (E1-B10): the first entry whose when holds; none skips the status, as the old engine skipped a stage whose EntryCondition was false (WorkflowRuntimeService.cs:523-524)
            if (status.Actors.Count == 0) return new(FlowResolutionKind.Failed, ActorResolutionStates.NoConfiguration, []);
            // SCRUM-1250 (E5): a when may read user.employee and user.discipline (read only when one names them)
            var whenUser = await FlowUser.ForAsync(db, invocation.UserName, invocation.Roles, status.Actors.Select(a => a.When), ct);
            _facts ??= Flow is { Facts.Count: > 0 } ? await ModelFlowRouting.ValuesAsync(services, db, Flow, type, row, ct) : new Dictionary<string, object?>();   // SCRUM-1069
            if (ModelFlowActors.Pick(status.Actors, ModelFlowRouting.With(row, _facts), invocation.UserName, invocation.Roles, whenUser) is not { } owner)
                return new(FlowResolutionKind.Skipped, "EntryCondition", [], "EntryCondition", null, status.Actors[0].Skip);
            if (owner.Kind == SlugWorkflowShape.FunctionKind) return await FunctionAsync(status, owner, ct);
            // no resolver configured: fail closed, as the old engine (WorkflowRuntimeService.cs:513)
            if (services.GetService<IWorkflowActorResolutionHook>() is not { } hook)
                return new(FlowResolutionKind.Failed, ActorResolutionStates.NoConfiguration, []);
            RecordSql.IsModelKey(type.Key, out var module, out _);
            var facts = ModelFlowActors.Facts(type, row);
            foreach (var (name, value) in _facts) facts[name] = value is null ? null : EntityJson.Show(RecordValues.Shown(value));   // SCRUM-1069
            var outcome = await hook.ResolveAsync(new WorkflowActorResolutionContext(
                new WorkflowInstance { Module = module, BusinessObjectType = type.Key, BusinessObjectId = Id, InitiatedById = initiator },
                new WorkflowStage { Name = status.Slug, ResponsibilityKey = owner.Key }, facts, initiator), ct);
            return ModelFlowActors.From(outcome, owner.Skip);
        }

        /// <summary>SCRUM-1304 (E1-B10): a function owner's candidates (<see cref="NamedFunctionResult.Actors"/>), all selected; not registered or refused fails closed, none skips.</summary>
        private async Task<FlowResolution> FunctionAsync(FlowStatus status, FlowResponsible owner, CancellationToken ct)
        {
            if (await AskAsync(owner.Function, status, ct) is not { } result) return new(FlowResolutionKind.Failed, ActorResolutionStates.NoConfiguration, []);
            if (!result.Ok) return new(FlowResolutionKind.Failed, ModelFlowActors.FunctionRefused, [], null, result.ReasonEn ?? result.ReasonFa);
            var actors = (result.Actors ?? []).Distinct().ToList();
            return actors.Count == 0
                ? new(FlowResolutionKind.Skipped, ActorResolutionStates.NotApplicable, [], ActorResolutionStates.NotApplicable, null, owner.Skip)
                : new(FlowResolutionKind.Resolved, ActorResolutionStates.Resolved, actors.Select(a => new FlowCandidate(a, true, "Function")).ToList(), null, null, owner.Skip);
        }

        public Task CloseAsync(string left, CancellationToken ct)
        {
            RecordSql.IsModelKey(type.Key, out var module, out var model);
            return RecordDb.ExecuteAsync(db, ModelFlowActors.TaskClose, [module, model, Id, left, invocation.UserName], ct);
        }

        public async Task OpenAsync(FlowStatus status, FlowResolution? resolution, CancellationToken ct)
        {
            RecordSql.IsModelKey(type.Key, out var module, out var model);
            _task = ModelFlowActors.Employee(await RecordDb.ScalarAsync(db, ModelFlowActors.TaskInsert, [module, model, Id, status.Slug, resolution?.State, resolution?.Details, invocation.UserName], ct));
            if (resolution is null || _task is not { } task) return;
            foreach (var c in resolution.Candidates)   // written once, at entry, and never updated
                await RecordDb.ExecuteAsync(db, ModelFlowActors.CandidateInsert, [task, c.Employee, c.Selected, c.Reason, invocation.UserName], ct);
        }

        public async Task<ActionOutcome?> SkipAsync(FlowStatus status, FlowTransition skip, string reason, CancellationToken ct)
        {
            // the old AutoSkip: a history row with the reason and no actor, then the skip transition's move and effects
            await WriteHistoryAsync(db, type, Id, skip.Slug, status.Slug, skip.To, "auto-skip: " + reason, null, null, null, ct);
            var (skipColumn, skipStored) = ModelAdoptions.WriteColumn(type, statusField.Name, skip.To);   // SCRUM-1323 (G-WA): as the table stores it
            await RecordAudit.UpdateAsync(db, type, $"{skipColumn} = @p0", $"{RecordSql.Sys(type, "id")} = @p1", [skipStored, Id],   // SCRUM-1250: with its audit row
                new Dictionary<string, object?>(StringComparer.Ordinal) { [statusField.Name] = skip.To }, invocation.UserName, ct);
            row[statusField.Name] = skip.To;
            foreach (var effect in skip.Effects)
                if (await RunEffectAsync(services, db, type, Id, row, statusField, skip, status.Slug, effect, invocation, ct) is { } refused) return refused;
            return null;
        }
    }
}
