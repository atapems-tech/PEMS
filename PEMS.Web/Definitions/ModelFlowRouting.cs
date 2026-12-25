using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1069: what a flow needs when its approval route is worked out from the record and the organisation (all optional, none names a module or a model):
//
//   "facts": { "spare-review": { "lookup": "section", "field": "requires-spare-parts-review", "none": true }, "Region": { "field": "region" } }
//       values the flow reads besides the record's own fields: a field of the row a lookup points to, or a field of the record under another name; none: the value when there is nothing to read.
//       A responsible status's "when" reads record['spare-review'], and the actor resolution gets the fact under its name.
//   transition "route": { "otherwise": "block", "states": ["OrganizationResolutionRequired"], "reason": "block-reason", "explain": "Shop.Admin" }
//       before the move every responsible status of the flow whose "when" holds is resolved. One that no one can take refuses the step and names every such status (with the resolver's state for who
//       holds the permission explain). When the only failures are the named states, the transition "otherwise" (from the same status) is taken instead and the reason is written into the field; a
//       transition named by a route is never offered or taken by itself.
//       Without otherwise such a state refuses the step too, and the refusal names the reason.
//   transition "comment": "required"
//   transition "by": "gate"
//       who passes the transition's gate takes it, also from a status that has a responsible person (the requester who withdraws a request another person is looking at).
//   status "enter": [ effects ]
//       run when a record settles in the status (after its owner was found, not on a status it skips); posted.candidate is the employee id when exactly one person was selected.

/// <summary>A value the flow reads besides the record's own fields.</summary>
public sealed record FlowFact(string Name, string Field, string? Lookup, JsonNode? None);

/// <summary>The check of the whole route before a move, and the transition taken when only the named states stand in its way.</summary>
public sealed record FlowRoute(string? Otherwise, IReadOnlyList<string> States, string? Reason, string? Explain);

/// <summary>What the check of a route found: the statuses no one can take, and the reason of the first failure in one of the route's own states.</summary>
public sealed record FlowRouteAhead(IReadOnlyList<(FlowStatus Status, string State)> Failed, string? Blocked);

public static class ModelFlowRouting
{
    public const int MaxFacts = 20;
    /// <summary>The posted value an enter effect reads as <c>posted.candidate</c>.</summary>
    public const string Candidate = "candidate";
    public const string CommentRequired = "required";
    private static readonly Regex FactName = new("^[A-Za-z][A-Za-z0-9]*(-[A-Za-z0-9]+)*$", RegexOptions.Compiled);
    private static readonly CatalogInputs FactProperties = CatalogInputs.Of("flow.fact"), RouteProperties = CatalogInputs.Of("flow.route");

    public static TranslatableText CommentNeeded { get; } = TranslatableText.Of(("en", "A comment is required for this step."), ("fa", "برای این گام توضیح الزامی است."));

    // ---- reading

    public static IReadOnlyList<FlowFact> FactsOf(JsonNode? node)
        => (node as JsonObject ?? []).Where(f => f.Value is JsonObject o && EntityJson.Str(o["field"]) is not null)
            .Select(f => new FlowFact(f.Key, EntityJson.Str(f.Value!["field"])!, EntityJson.Str(f.Value!["lookup"]), f.Value!["none"]?.DeepClone())).ToList();

    public static FlowRoute? RouteOf(JsonNode? node)
        => node is JsonObject o ? new FlowRoute(EntityJson.Str(o["otherwise"]), EntityJson.Names(o["states"]), EntityJson.Str(o["reason"]), EntityJson.Str(o["explain"])) : null;

    /// <summary>Whether the transition is taken by who passes its gate, not by the candidates of the status it leaves.</summary>
    public static bool ByGate(JsonObject transition) => EntityJson.Str(transition["by"]) == "gate";

    /// <summary>SCRUM-1399: whether the transition is taken only by a step of an action that names it (<see cref="WorkflowCancelAction"/>), never offered to a user.</summary>
    public static bool ByStep(JsonObject transition) => EntityJson.Str(transition["by"]) == "step";

    /// <summary>The checks of the inputs of this file in a flow (called by the flow's own check; the enter effects are checked there, as any effect).</summary>
    public static void Check(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root["facts"] is { } facts)
        {
            if (facts is not JsonObject { Count: >= 1 and <= MaxFacts } named) errors.Add(new("/facts", "wrong-type", "Def_Err_Type", $"facts is an object of 1 to {MaxFacts} names: {{ name: {{ field, lookup, none }} }}."));
            else foreach (var (name, node) in named)
            {
                var at = "/facts/" + name;
                if (!FactName.IsMatch(name)) errors.Add(new(at, "invalid-name", "Def_Err_Key", "A fact name has letters, digits and -."));
                if (node is not JsonObject fact) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A fact is { field, lookup, none }.")); continue; }
                KindChecks.UnknownProperties(fact, at, FactProperties, errors);
                if (!Slug.IsValid(EntityJson.Str(fact["field"]))) errors.Add(new(at + "/field", "required", "Def_Err_Required", "field is the field that holds the value."));
                if (fact["lookup"] is { } lookup && !Slug.IsValid(EntityJson.Str(lookup))) errors.Add(new(at + "/lookup", "invalid-name", "Def_Err_Key", "lookup is a lookup field of the model."));
                if (fact["none"] is { } none && none is not JsonValue) errors.Add(new(at + "/none", "wrong-type", "Def_Err_Type", "none is a text, a number, true or false."));
            }
        }
        var transitions = (root["transitions"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        for (var i = 0; i < transitions.Count; i++)
        {
            var at = $"/transitions/{i}";
            if (transitions[i]["comment"] is { } comment && EntityJson.Str(comment) != CommentRequired) errors.Add(new(at + "/comment", "wrong-type", "Def_Err_Type", "comment is \"required\"."));
            if (transitions[i]["by"] is not null && !ByStep(transitions[i]) && (!ByGate(transitions[i]) || transitions[i]["gate"] is null)) errors.Add(new(at + "/by", "wrong-type", "Def_Err_Type", "by is \"gate\", on a transition that names its gate, or \"step\"."));
            if (transitions[i]["route"] is not { } route) continue;
            if (route is not JsonObject r) { errors.Add(new(at + "/route", "wrong-type", "Def_Err_Type", "route is { otherwise, states, reason, explain }.")); continue; }
            KindChecks.UnknownProperties(r, at + "/route", RouteProperties, errors);
            var leaves = EntityJson.Names(transitions[i]["from"]);
            if (r["otherwise"] is not null && (transitions.FirstOrDefault(t => EntityJson.Str(t["slug"]) == EntityJson.Str(r["otherwise"])) is not { } other || leaves.Except(EntityJson.Names(other["from"])).Any()))
                errors.Add(new(at + "/route/otherwise", "unknown-transition", "Def_Err_UnknownField", "otherwise is the slug of a transition that leaves the same statuses."));
            if (EntityJson.Names(r["states"]).Count == 0) errors.Add(new(at + "/route/states", "required", "Def_Err_Required", "states lists the resolver's states that lead to otherwise."));
            if (r["reason"] is not null && r["otherwise"] is null) errors.Add(new(at + "/route/reason", "unused", "Def_Err_Type", "reason is written when otherwise is taken."));
            if (r["reason"] is { } reason && !Slug.IsValid(EntityJson.Str(reason))) errors.Add(new(at + "/route/reason", "invalid-name", "Def_Err_Key", "reason is the field the reason is written into."));
            if (r["explain"] is { } explain && EntityJson.Str(explain) is not { Length: > 0 and <= 200 }) errors.Add(new(at + "/route/explain", "wrong-type", "Def_Err_Type", "explain is the permission of who sees the resolver's state."));
        }
    }

    // ---- running

    /// <summary>The values of the flow's facts for <paramref name="row"/>: null for a value that cannot be read and has no <c>none</c>.</summary>
    public static async Task<Dictionary<string, object?>> ValuesAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordType type, IReadOnlyDictionary<string, object?> row, CancellationToken ct)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var facts in flow.Facts.GroupBy(f => f.Lookup))
        {
            var source = facts.Key is null ? row : null;
            if (facts.Key is { } lookup && RecordLookups.Id(row.GetValueOrDefault(lookup)) is { } id && type.Field(lookup)?.Target is { } target
                && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(target, ct) is { } pointed)
                source = await RecordFields.RowAsync(db, pointed, id, ct);
            foreach (var fact in facts) values[fact.Name] = source?.GetValueOrDefault(fact.Field) is { } found and not DBNull ? found : Plain(fact.None);
        }
        return values;
    }

    /// <summary>The value of a <c>none</c>.</summary>
    public static object? Plain(JsonNode? node) => node is not JsonValue v ? null : v.TryGetValue<bool>(out var flag) ? flag : v.TryGetValue<decimal>(out var number) ? number : v.TryGetValue<string>(out var text) ? text : null;

    /// <summary>The row with the facts beside its own fields (a fact never hides a field).</summary>
    public static IReadOnlyDictionary<string, object?> With(IReadOnlyDictionary<string, object?> row, IReadOnlyDictionary<string, object?> facts)
    {
        if (facts.Count == 0) return row;
        var all = new Dictionary<string, object?>(facts, StringComparer.Ordinal);
        foreach (var (name, value) in row) all[name] = value;
        return all;
    }

    /// <summary>Resolves every live responsible status of the flow, in its order, without writing anything.</summary>
    public static async Task<FlowRouteAhead> AheadAsync(ModelFlow flow, FlowRoute route, IFlowEntry entry, CancellationToken ct)
    {
        var failed = new List<(FlowStatus, string)>();
        string? blocked = null;
        foreach (var status in flow.Statuses.Where(s => s.Responsible && !s.Retired))
        {
            var resolution = await entry.ResolveAsync(status, ct);
            if (resolution.Kind != FlowResolutionKind.Failed) continue;
            if (route.States.Contains(resolution.State, StringComparer.Ordinal)) blocked ??= Issue(resolution.Details) ?? resolution.State;
            else failed.Add((status, resolution.State));
        }
        return new FlowRouteAhead(failed, blocked);
    }

    /// <summary>The organisation issue in the details of a resolution, or null.</summary>
    public static string? Issue(string? details)
    {
        if (string.IsNullOrWhiteSpace(details)) return null;
        try { return EntityJson.Str((JsonNode.Parse(details) as JsonObject)?[nameof(ActorResolutionResult.OrganizationIssue)]) is { Length: > 0 } issue ? issue : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>The refusal that names every status no one can take, with the resolver's state when <paramref name="explain"/>.</summary>
    public static TranslatableText Refusal(IReadOnlyList<(FlowStatus Status, string State)> failed, bool explain)
    {
        string Names(string culture) => string.Join(culture == "fa" ? "، " : ", ", failed.Select(f => f.Status.Title(culture) + (explain ? $" ({f.State})" : "")));
        return TranslatableText.Of(("en", $"No one can take these steps: {Names("en")}."), ("fa", $"برای این گام‌ها فرد واجد شرایطی نیست: {Names("fa")}."));
    }

    /// <summary>
    /// The transition a move takes: <paramref name="transition"/> itself, or the route's otherwise with the reason written into the row; a refusal when a status has no one. In the move's
    /// transaction, before anything is written.
    /// </summary>
    public static async Task<(FlowTransition Transition, ActionOutcome? Refused)> ChooseAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordType type, int id,
        Dictionary<string, object?> row, FlowTransition transition, IFlowEntry entry, ActionInvocation invocation, CancellationToken ct)
    {
        if (transition.Route is not { } route) return (transition, null);
        var ahead = await AheadAsync(flow, route, entry, ct);
        if (ahead.Failed.Count > 0)
        {
            var explain = route.Explain is { } permission
                && await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(RecordAccess.KindOf(type), type.Key, permission, invocation.Roles, ct);
            return (transition, ActionOutcome.Refused(Refusal(ahead.Failed, explain)));
        }
        if (ahead.Blocked is not { } reason) return (transition, null);
        if (flow.Transitions.FirstOrDefault(t => t.Slug == route.Otherwise) is not { } otherwise)
            return (transition, ActionOutcome.Refused(ModelFlowActors.NoOneCanTakeThisStep(reason)));
        if (route.Reason is { } name && type.Field(name) is { } field)
        {
            var text = field.MaxLength is { } most && reason.Length > most ? reason[..most] : reason;
            var changes = new Dictionary<string, object?>(StringComparer.Ordinal) { [field.Name] = text };
            if (await RecordWrites.UpdateAsync(services, db, type, id, new Dictionary<string, object?>(row, StringComparer.Ordinal), changes, invocation.UserName, ct) is { } refused) return (otherwise, refused);
            foreach (var (changed, value) in changes) row[changed] = value;
        }
        return (otherwise, null);
    }

    /// <summary>The <c>enter</c> effects of the status the record settled in, with the one selected candidate as <c>posted.candidate</c>.</summary>
    public static async Task<ActionOutcome?> SettledAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordType type, Dictionary<string, object?> row, string? left, FlowTransition? by,
        ActionInvocation invocation, CancellationToken ct)
    {
        if (ModelFlow.StatusField(type) is not { } statusField || flow.Status(row.GetValueOrDefault(statusField.Name) as string) is not { Enter.Count: > 0 } status) return null;
        var id = Convert.ToInt32(row["id"], System.Globalization.CultureInfo.InvariantCulture);
        var selected = (await ModelFlowActors.OpenTaskAsync(db, type, id, ct))?.Candidates.Where(c => c.Selected).Select(c => c.Employee).Distinct().ToList() ?? [];
        var values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal)
            { [Candidate] = selected.Count == 1 ? selected[0].ToString(System.Globalization.CultureInfo.InvariantCulture) : null };
        var settled = invocation with { Values = values };
        var step = by ?? new FlowTransition("enter", null, null, [], status.Slug, [], null, [], false);
        foreach (var effect in status.Enter)
            if (await ModelFlows.RunEffectAsync(services, db, type, id, row, statusField, step, left, effect, settled, ct) is { } refused) return refused;
        return null;
    }
}
