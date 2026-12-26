using System.Globalization;
using PEMS.Application.ActorResolution;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;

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

        public Task<IReadOnlyList<string>> VotersAsync(FlowStatus status, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(status.Vote switch
        {
            { Each: { } each } => Listed(each.Field, FlowVoteEach.Prefix),   // SCRUM-1250 (G1): one voter group per value of the record's list field
            { Given: true } when WorkflowStartAction.ParticipantsOf(invocation.Values.GetValueOrDefault(WorkflowStartAction.Participants)) is { } given => given.Select(r => "role:" + r).ToList(),   // SCRUM-1399
            { Roles: { Count: > 0 } roles } => roles.Select(r => "role:" + r).ToList(),
            { Field: { } field } => Listed(field, "user:"),
            _ => [],
        });

        /// <summary>The values a field of the record lists, each once behind the <paramref name="prefix"/> of a participant.</summary>
        private List<string> Listed(string field, string prefix)
            => (Convert.ToString(row.GetValueOrDefault(field), CultureInfo.InvariantCulture) ?? "").Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(v => prefix + v).ToList();

        public async Task OpenVoteAsync(FlowStatus status, IReadOnlyList<string> voters, CancellationToken ct)
        {
            if (_task is not { } task) return;
            RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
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
            FlowResponsible? owner;
            try { owner = ModelFlowActors.Pick(status.Actors, ModelFlowRouting.With(row, _facts), invocation.UserName, invocation.Roles, whenUser); }
            catch (ExpressionException e)
            {
                // SCRUM-1417: never a skip: the status waits without an owner, as one that is not set up, so an approval is not passed over
                BrokenConditions.Log(services, e, $"the owners of the status {status.Slug} of the flow {type.FlowKey}", Id);
                return new(FlowResolutionKind.Failed, ActorResolutionStates.NoConfiguration, []);
            }
            if (owner is null)
                return new(FlowResolutionKind.Skipped, "EntryCondition", [], "EntryCondition", null, status.Actors[0].Skip);
            // no resolver configured: fail closed
            if (services.GetService<IEnterpriseActorResolver>() is not { } resolver)
                return new(FlowResolutionKind.Failed, ActorResolutionStates.NoConfiguration, []);
            var facts = ModelFlowActors.Facts(type, row);
            foreach (var (name, value) in _facts) facts[name] = value is null ? null : EntityJson.Show(RecordValues.Shown(value));   // SCRUM-1069
            return ModelFlowActors.From(await resolver.ResolveAsync(new ActorResolutionRequest(owner.Key, initiator ?? 0, facts), ct), owner.Skip);
        }

        public Task CloseAsync(string left, CancellationToken ct)
        {
            RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
            return RecordDb.ExecuteAsync(db, ModelFlowActors.TaskClose, [module, model, Id, left, invocation.UserName], ct);
        }

        public async Task OpenAsync(FlowStatus status, FlowResolution? resolution, CancellationToken ct)
        {
            RecordSql.IsModelKey(type.FlowKey, out var module, out var model);
            _task = ModelFlowActors.Employee(await RecordDb.ScalarAsync(db, ModelFlowActors.TaskInsert, [module, model, Id, status.Slug, resolution?.State, resolution?.Details, invocation.UserName], ct));
            if (resolution is null || _task is not { } task) return;
            foreach (var c in resolution.Candidates)   // written once, at entry, and never updated
                await RecordDb.ExecuteAsync(db, ModelFlowActors.CandidateInsert, [task, c.Employee, c.Selected, c.Reason, invocation.UserName], ct);
        }

        public async Task<ActionOutcome?> SkipAsync(FlowStatus status, FlowTransition skip, string reason, CancellationToken ct)
        {
            // the old AutoSkip: a history row with the reason and no actor, then the skip transition's move and effects
            await WriteHistoryAsync(db, type, Id, skip.Slug, status.Slug, skip.To, "auto-skip: " + reason, null, null, null, ct);
            if (type.Beside is null)
            {
                var (skipColumn, skipStored) = ModelAdoptions.WriteColumn(type, statusField.Name, skip.To);   // SCRUM-1323 (G-WA): as the table stores it
                await RecordAudit.UpdateAsync(db, type, $"{skipColumn} = @p0", $"{RecordSql.Sys(type, "id")} = @p1", [skipStored, Id],   // SCRUM-1250: with its audit row
                    new Dictionary<string, object?>(StringComparer.Ordinal) { [statusField.Name] = skip.To }, invocation.UserName, ct);
            }
            row[statusField.Name] = skip.To;
            foreach (var effect in skip.Effects)
                if (await RunEffectAsync(services, db, type, Id, row, statusField, skip, status.Slug, effect, invocation, ct) is { } refused) return refused;
            return null;
        }
    }
}
