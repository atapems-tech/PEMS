using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Workflow;

namespace PEMS.Web.Definitions;

/// <summary>The checks of the timers and the votes of a flow.</summary>
public static partial class SlugWorkflowShape
{
    /// <summary>
    /// the timers of a flow: after <c>afterHours</c> in <c>status</c> (and again every <c>repeatHours</c>), either <c>notify</c> roles or take
    /// <c>transition</c> (a step leaving the status) as the system, never both.
    /// </summary>
    private static void Timers(JsonNode node, Found found, List<DefinitionFieldError> errors)
    {
        if (node is not JsonArray { Count: > 0 and <= MaxTimers })
        {
            errors.WrongType("/timers", $"timers is a list of 1 to {MaxTimers} {{ status, afterHours, repeatHours, notify or transition }}.");
            return;
        }
        foreach (var (timer, at) in errors.EachObject(node, "/timers", "A timer is { status, afterHours, repeatHours, notify or transition }."))
        {
            KindChecks.UnknownProperties(timer, at, TimerProperties, errors);
            if (timer["where"] is { } rows) RowsTimer(timer, rows, at, found, errors);
            else StatusTimer(timer, at, found, errors);
        }
    }

    /// <summary>A timer over rows.</summary>
    private static void RowsTimer(JsonObject timer, JsonNode rows, string at, Found found, List<DefinitionFieldError> errors)
    {
        if (!RecordFilter.IsWhere(rows) || rows is JsonObject { Count: 0 }) errors.WrongType(at + "/where", RecordFilter.WhereShape);
        foreach (var name in new[] { "status", "afterHours", "repeatHours", "notify" })
            if (timer[name] is not null) errors.Overlap($"{at}/{name}", "A timer with a where has an age and a transition only.");
        var age = timer["age"] as JsonObject;
        if (age is null || CatalogInputs.Of("flow.timer.age").Unknown(age).Any() || Str(age["setting"]) is not { Length: > 0 and <= 100 }
            || Str(age["unit"]) is not ("years" or "months" or "days"))
            errors.Required(at + "/age", "age is { setting, unit }: an app setting with a whole number, and years, months or days.");
        if (Str(timer["transition"]) is not { } step || !found.Leaves.ContainsKey(step))
            UnknownStep(errors, at + "/transition", "transition is the slug of a transition of the flow.");
    }

    private static void StatusTimer(JsonObject timer, string at, Found found, List<DefinitionFieldError> errors)
    {
        if (timer["age"] is not null) errors.Required(at + "/age", "age belongs to a timer with a where.");
        var status = Str(timer["status"]);
        if (status is null || !found.Statuses.Contains(status)) UnknownStatus(errors, at + "/status", "status is the slug of a status of the workflow.");
        foreach (var name in new[] { "afterHours", "repeatHours" })
            if ((name == "afterHours" || timer[name] is not null) && !IsHours(timer[name]))
                errors.OutOfRange($"{at}/{name}", $"{name} is a whole number of hours from 1 to {MaxSlaHours}.");
        var (tells, moves) = (timer["notify"] is not null, timer["transition"] is not null);
        if (tells == moves) errors.Required(at + (tells ? "/transition" : "/notify"), "A timer has either notify or transition, not both.");
        if (timer["notify"] is { } node)
        {
            if (node is not JsonObject notify) { errors.WrongType(at + "/notify", "notify is { roles, text }."); return; }
            KindChecks.UnknownProperties(notify, at + "/notify", NotifyProperties, errors);
            if (notify["roles"] is null) errors.Required(at + "/notify/roles", "notify names the roles it tells.");
            Roles(notify["roles"], at + "/notify/roles", errors);
            errors.Expect(notify["text"], KindChecks.IsText, at + "/notify/text", "text is a text in fa and en.");
        }
        if (moves && status is not null && !(Str(timer["transition"]) is { } step && found.Leave(step, status)))
            UnknownStep(errors, at + "/transition", $"transition is the slug of a transition that leaves the status '{status}'.");
    }

    /// <summary>The strategy of a stage that is not parallel: the first vote that is cast is its outcome.</summary>
    public const string LastVote = "last";

    /// <summary>
    /// a status's parallel vote: its participants (roles or a field of user names), its strategy and minimum, and the steps taken when the
    /// votes approve or reject.
    /// </summary>
    private static void Vote(JsonNode node, string at, string status, List<(string Status, string Step, string At)> steps, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject v) { errors.WrongType(at, "vote is { participants, strategy, minimum, approve, reject }."); return; }
        KindChecks.UnknownProperties(v, at, VoteProperties, errors);
        var roles = Participants(v["participants"], at + "/participants", errors);
        var strategy = Str(v["strategy"]);
        if (strategy is null || !VoteStrategies.Contains(strategy))
            errors.Add(new(at + "/strategy", "unknown-kind", "Def_Err_Type", "strategy is one of " + string.Join(", ", VoteStrategies) + "."));
        var minimum = WholeNumber(v["minimum"]);
        if (strategy == "minimum" && minimum is not (>= 1 and <= 100)) errors.OutOfRange(at + "/minimum", "minimum is a whole number from 1 to 100.");
        else if (minimum is { } min && roles is { } count && min > count) errors.OutOfRange(at + "/minimum", "minimum is at most the number of participants.");
        if (v["empty"] is { } empty && Str(empty) is not ("approve" or "refuse"))
            errors.WrongType(at + "/empty", "empty is approve (a vote with no participant takes its approve step at once) or refuse.");
        errors.Expect(v["choices"], IsVoteChoices, at + "/choices",
            "choices lists the decisions a voter may record: approve and reject, and optionally comment (a response that does not reject).");
        Flags(v, at, errors, "perRole", "eachVote");
        foreach (var name in new[] { "approve", "reject" })
            if (Str(v[name]) is { Length: > 0 } step) steps.Add((status, step, $"{at}/{name}"));
            else if (name == "approve" || strategy != LastVote) errors.Required($"{at}/{name}", $"{name} names the transition taken when the votes {name}.");
    }

    private static bool IsVoteChoices(JsonNode node)
    {
        var choices = (node as JsonArray ?? []).Select(Str).ToList();
        return choices.All(c => c is "approve" or "comment" or "reject") && choices.Distinct().Count() == choices.Count && choices.Contains("approve")
            && choices.Contains("reject");
    }

    /// <summary>Who votes; returns how many roles do when the participants are a list of roles.</summary>
    private static int? Participants(JsonNode? node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject p || p["each"] is null && p.Count != (p["given"] is not null && p["roles"] is not null ? 2 : 1))
            errors.Required(at, "participants is one of { roles }, { field }, { each, voters } or { given } (with the roles that vote when none are given).");
        else if (p["each"] is not null) VoteEach(p, at, errors);
        else if (p["roles"] is { } roles)
        {
            Roles(roles, at + "/roles", errors);
            return (roles as JsonArray)?.Count;
        }
        // given is named by the step that enters the status
        else if (!On(p["given"]) && !IsSlug(p["field"])) errors.InvalidName(at + "/field", "field is the slug of a field of user names.");
        return null;
    }

    /// <summary><c>participants: { each, voters: { entity, match, active }, title: { entity, label }, legacyRole }</c>, one voter group per value of the
    /// record's list field.</summary>
    private static void VoteEach(JsonObject p, string at, List<DefinitionFieldError> errors)
    {
        KindChecks.UnknownProperties(p, at, EachProperties, errors);
        if (!IsSlug(p["each"])) errors.InvalidName(at + "/each", "each is the slug of a field of the record: a link list or a comma list of values.");
        if (p["voters"] is not JsonObject voters || !IsProperty(voters["entity"]) || !IsProperty(voters["match"]) || voters["active"] is { } active
            && !IsProperty(active)
            || CatalogInputs.Of("flow.vote.voters").Unknown(voters).Any())
            errors.Required(at + "/voters",
                "voters is { entity, match, active? }: an employee of the entity whose match property equals the value may vote (and whose active property is "
                + "true).");
        errors.Expect(p["title"], title => title is JsonObject t && IsProperty(t["entity"])
            && IsProperty(t["label"]), at + "/title", "title is { entity, label }: the label property of the entity row whose key is the value.");
        errors.Expect(p["legacyRole"], role => Str(role) is { Length: > 0 and <= 200 } name && name.Contains("{value}", StringComparison.Ordinal),
            at + "/legacyRole", "legacyRole is the old line's role name with {value} for the value, for example Discipline:{value}.");

        static bool IsProperty(JsonNode? node) => RecordSql.IsProperty(Str(node));
    }
}
