using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary><c>workflow.move</c>, the move of a card on the board of a model's workflow (<c>m.x.move</c>).</summary>
public sealed class WorkflowMoveAction(IServiceScopeFactory scopes) : DefinitionHandler(ScreenViews.WorkflowMoveHandler), IActionHandler,
    IAccessGate<ActionInvocation>
{
    /// <summary>The rights part of the run's check (<see cref="ModelFlows.RefusalAsync"/>, which <see cref="ModelFlows.MoveAsync"/> asks first) without a row:
    /// false only when every live transition to the posted status is refused to these roles.</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var to = invocation.Values.GetValueOrDefault("to")?.Trim();
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordModelRegistry>().GetAsync(Str(invocation.Parameters?["model"]), ct);
        if (type is not { } || await ModelFlows.ForAsync(scope.ServiceProvider, type, ct) is not { } flow) return true;
        var leading = flow.Transitions.Where(t => !t.Retired && string.Equals(t.To, to, StringComparison.Ordinal)).ToList();
        if (leading.Count == 0) return true;
        foreach (var transition in leading)
            if (await ModelFlows.RefusalAsync(scope.ServiceProvider, type, transition, invocation.Roles, ct) is null) return true;
        return false;
    }

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (!RecordSql.IsModelKey(Str(parameters?["model"]), out _, out _))
            errors.Required("/model", "parameters.model is the address of a model (module.model) whose workflow the board moves.");
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordModelRegistry>().GetAsync(Str(invocation.Parameters?["model"]), ct);
        if (type is null) return ActionOutcome.NotSetUp;
        return await ModelViews.WorkflowMoveAsync(scope.ServiceProvider, type, invocation, ct);
    }
}

/// <summary><c>view.move</c>, a field move of a screen's view (<see cref="ScreenViews.MoveAction"/>).</summary>
public sealed class ViewMoveAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, ScreenViews.MoveHandler)
{
    protected override string? PermissionOf(RecordModel t) => t.EditPermission;
    protected override bool NeedsMap => false;

    private static readonly CatalogInputs Known = CatalogInputs.Of("action:" + ScreenViews.MoveHandler);
    private static readonly string[] Modes = ["day", "span", "group"];
    private static TranslatableText MoveRefused => EngineText("model.moveRefused");

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        base.Check(parameters, errors);
        var mode = Str(parameters?["mode"]);
        if (mode is null || !Modes.Contains(mode)) errors.Required("/mode", "mode is day (a calendar day), span (a timeline span) or group (a column of a board).");
        foreach (var (name, needed) in new[] { ("start", mode is "day" or "span"), ("end", false), ("group", mode == "group") })
            if (parameters?[name] is { } node ? !IsSlug(node) : needed)
                errors.Required("/" + name, $"{name} is the slug of the field the move writes.");
    }

    private static ViewMove Moved(string? mode, IReadOnlyDictionary<string, object?>? row, string startField, string endField,
        IReadOnlyDictionary<string, string?> values)
    {
        if (mode == "day")
            return ModelViews.Time(values.GetValueOrDefault("date")) is { } date
                ? ModelViews.DayMove(ModelViews.Time(row!.GetValueOrDefault(startField)), ModelViews.Time(row!.GetValueOrDefault(endField)), date)
                    : ViewMove.Refused(ModelViews.NoSpan);
        var start = ModelViews.Time(values.GetValueOrDefault("start"));
        if (endField != startField) return ModelViews.SpanMove(start, ModelViews.Time(values.GetValueOrDefault("end")));
        return start is null ? ViewMove.Refused(ModelViews.NoSpan) : new ViewMove(start, start, null);
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, JsonObject p,
        ActionInvocation invocation, CancellationToken ct)
    {
        var mode = Str(p["mode"]);
        var steps = ModelViews.MoveSteps(mode);
        if (steps.Count == 0 || !IsSetUp(type, p, mode)) return ActionOutcome.NotSetUp;
        var (startField, endField, _) = MoveFields(p);

        var (values, id) = (invocation.Values, 0);
        Dictionary<string, object?>? row = null;
        ViewMove? moved = null;
        ActionOutcome? stopped = null;
        TranslatableText? Stop(ActionOutcome outcome) { stopped = outcome; return outcome.Reason ?? MoveRefused; }

        async Task<TranslatableText?> Step(string step)
        {
            switch (step)
            {
                case "row":
                    if (Id(invocation) is not { } rowId || await RecordFields.RowAsync(db, type, rowId, ct) is not { } current
                        || !await RecordRowAccess.CanSeeAsync(db, type, rowId, invocation.Roles, invocation.UserName, ct)) return Stop(type.NotFound());
                    (id, row) = (rowId, current);
                    // the named gate, as record.update asks it
                    return await RecordGates.RefusalAsync(services, db, type, p, rowId, invocation, ct) is { } gated ? Stop(gated) : null;
                case "duration":
                    moved = Moved(mode, row, startField!, endField!, values);
                    return moved.Refusal;
                case "deny":
                    // with the user's employee, discipline and domain
                    return await RefusalTexts.DeniedAsync(services, db, type, p["deny"], row, invocation, ct);
                default:
                    return null;   // the write runs after the checks
            }
        }

        var (_, refusal) = await ModelViews.RunStepsAsync(steps.Where(s => s != "write").ToList(), Step);
        if (refusal is not null) return stopped ?? ActionOutcome.Refused(refusal);

        return await SaveMoveAsync(services, db, type, id, row!, moved, p, invocation, ct);
    }

    // the fields a move writes; without an end the start alone moves
    private static (string? Start, string? End, string? Group) MoveFields(JsonObject p) => (Str(p["start"]), Str(p["end"]) ?? Str(p["start"]), Str(p["group"]));

    private static bool IsSetUp(RecordModel type, JsonObject p, string? mode)
    {
        var (start, end, group) = MoveFields(p);
        if (Known.Unknown(p).Any()) return false;
        return mode == "group" ? type.Field(group) is not null : type.Field(start) is not null && type.Field(end) is not null;
    }

    // the write of a move that passed its checks
    private static async Task<ActionOutcome> SaveMoveAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, int id,
        Dictionary<string, object?> row, ViewMove? moved, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var (startField, endField, groupField) = MoveFields(p);
        var (mode, values) = (Str(p["mode"]), invocation.Values);
        var changes = moved is null ? [] : new Dictionary<string, object?>(StringComparer.Ordinal) { [startField!] = moved.Start, [endField!] = moved.End };
        // a calendar with lanes: the drop names the group too
        if (groupField is not null && (mode == "group" || mode == "day" && values.ContainsKey("to"))
            && (changes[groupField] = GroupOf(RecordFields.Of(type, groupField)!, invocation)) is EntityJson.NotConvertible)
            return ActionOutcome.Refused("to", RefusalTexts.NotValid);
        var version = values.GetValueOrDefault("version") is { Length: > 0 } posted ? posted : null;
        return await RecordWrites.UpdateAsync(services, db, type, id, row, changes, invocation.UserName, ct, p, version) ?? ActionOutcome.Done();
    }

    private static object? GroupOf(RecordField field, ActionInvocation invocation)
        => string.IsNullOrWhiteSpace(invocation.Values.GetValueOrDefault("to")) ? null
            : RecordValues.Convert(field, invocation.Values.GetValueOrDefault("to"), invocation.UserName);
}
