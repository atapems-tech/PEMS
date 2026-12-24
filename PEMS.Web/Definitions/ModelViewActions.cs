using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1294 (IB1b): <c>workflow.move</c>, the move of a card on the board of a model's workflow (<c>m.x.move</c>). Parameters: <c>recordType</c> (the model <c>m.x</c>). Values: <c>id</c>, <c>to</c>
/// (the status the card was dropped on), <c>version</c> (the row version the board loaded) and an optional <c>comment</c>. The run is <see cref="ModelViews.WorkflowMoveAsync"/>.
/// </summary>
public sealed class WorkflowMoveAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public string Key => ScreenViews.WorkflowMoveHandler;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>
    /// SCRUM-1283: the rights part of the run's check (<see cref="ModelFlows.RefusalAsync"/>, which <see cref="ModelFlows.MoveAsync"/> asks first) without a row: false only when every live
    /// transition to the posted status is refused to these roles; true when none leads there (the run refuses that for another reason).
    /// </summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var to = invocation.Values.GetValueOrDefault("to")?.Trim();
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct);
        if (type is not { IsModel: true } || await ModelFlows.ForAsync(scope.ServiceProvider, type, ct) is not { } flow) return true;
        var leading = flow.Transitions.Where(t => !t.Retired && string.Equals(t.To, to, StringComparison.Ordinal)).ToList();
        if (leading.Count == 0) return true;
        foreach (var transition in leading)
            if (await ModelFlows.RefusalAsync(scope.ServiceProvider, type, transition, invocation.Roles, ct) is null) return true;
        return false;
    }

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (!RecordSql.IsModelKey(EntityJson.Str(parameters?["recordType"]), out _, out _))
            return [new("/recordType", "required", "Def_Err_Required", "parameters.recordType is the address of a model (module.model) whose workflow the board moves.")];
        return [];
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct);
        if (type is not { IsModel: true }) return ActionOutcome.Refused(ModelViews.NotSetUp);
        return await ModelViews.WorkflowMoveAsync(scope.ServiceProvider, type, invocation, ct);
    }
}

/// <summary>
/// SCRUM-1294 (E2 IB1c): <c>view.move</c>, a field move of a screen's view (<see cref="ScreenViews.MoveAction"/>): a calendar day (<c>mode: day</c>, posts <c>{ id, date, version }</c>; the time of
/// day and the duration kept), a timeline span (<c>span</c>, <c>{ id, start, end, version }</c>) or a lane (<c>lane</c>, <c>{ id, to, version }</c>). A record write (the edit permission before the
/// run), then the checks in the scheduler's order (<see cref="ModelViews.MoveSteps"/>, ruling 2): <c>phaseGuard</c> (PhaseGuard, as operation.invoke asks it, the phase access logging its
/// own refusal), the duration and the row, <c>deny</c>, <c>guards</c> (B5's shape through RecordRules), <c>check</c> (a B6 named check), then the write through
/// <see cref="RecordWrites.UpdateAsync"/> with the posted version (stale: refused, nothing written) and the log row of the phase access.
/// </summary>
public sealed class ViewMoveAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, ScreenViews.MoveHandler)
{
    protected override string? PermissionOf(RecordType t) => t.EditPermission;
    protected override bool NeedsMap => false;

    private static readonly string[] Modes = ["day", "span", "lane"];
    private static readonly TranslatableText MoveRefused = Msg("The move was refused.", "جابه‌جایی پذیرفته نشد.");

    private static bool IsSource(string s) => s.StartsWith("field:", StringComparison.Ordinal) && s.Length > 6 || s.StartsWith("literal:", StringComparison.Ordinal)
        || s.StartsWith("context:", StringComparison.Ordinal) && s[8..] is "employeeId" or "roles" or "userName" or "culture";

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        var mode = EntityJson.Str(parameters?["mode"]);
        if (mode is null || !Modes.Contains(mode)) errors.Add(new("/mode", "required", "Def_Err_Required", "mode is day (a calendar day), span (a timeline span) or lane (a column or lane)."));
        foreach (var (name, needed) in new[] { ("start", mode is "day" or "span"), ("end", false), ("lane", mode == "lane") })
            if (parameters?[name] is { } node ? !Slug.IsValid(EntityJson.Str(node)) : needed)
                errors.Add(new("/" + name, "required", "Def_Err_Required", $"{name} is the slug of the field the move writes."));
        if (parameters?["guards"] is { } guards && RecordRules.Parse(guards) is null)
            errors.Add(new("/guards", "wrong-type", "Def_Err_Type", "guards is a list of rules { when, message }: one that holds refuses the move with its message."));
        if (parameters?["check"] is { } check && EntityJson.Str(check) is not { Length: > 0 })
            errors.Add(new("/check", "wrong-type", "Def_Err_Type", "check is the name of a named function (module.name) that decides the move."));
        errors.AddRange(PhaseGuard.Validate(parameters?[PhaseGuard.Setting], IsSource));
        return errors;
    }

    /// <summary>
    /// The B6 named check <paramref name="name"/> of a move: not registered is not set up; a refusal refuses with its reason; a function that fails refuses with the generic reason (fail closed,
    /// logged), as a transition's check does.
    /// </summary>
    public static async Task<TranslatableText?> NamedCheckAsync(IServiceProvider services, string name, NamedFunctionCall call, CancellationToken ct)
    {
        if (ModelFlows.Function(services, name) is not { } function) return ModelViews.NotSetUp;
        NamedFunctionResult result;
        try { result = await function.RunAsync(call with { Check = true }, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            services.GetService<ILoggerFactory>()?.CreateLogger("PEMS.Web.Definitions.ViewMoveAction").LogError(e, "The check {Function} of a view move failed; the move is refused.", name);
            return MoveRefused;
        }
        return result.Ok ? null : Msg(result.ReasonEn ?? result.ReasonFa ?? "The move was refused.", result.ReasonFa ?? result.ReasonEn ?? "جابه‌جایی پذیرفته نشد.");
    }

    /// <summary>The phase guard of the move: its refusal, else what the phase access writes after the move and for whom.</summary>
    private static async Task<(ActionOutcome? Refused, PhaseGuardPlan? Plan, PhaseCaller Caller)> PhaseAsync(IServiceProvider services, PEMSDbContext db, JsonObject guard, ActionInvocation invocation,
        CancellationToken ct)
    {
        var identity = invocation.UserName is null ? null
            : await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync(ct);
        var context = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            { ["employeeId"] = identity?.EmployeeId, ["roles"] = invocation.Roles.ToList(), ["userName"] = invocation.UserName, ["culture"] = invocation.Culture };
        string? Resolve(string? source) => source is null ? null : source.StartsWith("literal:", StringComparison.Ordinal) ? source[8..]
            : source.StartsWith("context:", StringComparison.Ordinal) ? EntityJson.Show(context.GetValueOrDefault(source[8..])) : invocation.Values.GetValueOrDefault(source[6..]);
        var caller = new PhaseCaller(identity?.Id, invocation.UserName, identity?.EmployeeId, invocation.Roles.ToList(), invocation.IpAddress);
        var (refused, plan) = await PhaseGuard.AuthorizeAsync(services, guard, Resolve, caller);
        return (refused, plan, caller);
    }

    /// <summary>The new start and end of a day or span move; a span of one field (<paramref name="endField"/> is the start) moves the posted start alone.</summary>
    private static ViewMove Moved(string? mode, IReadOnlyDictionary<string, object?>? row, string startField, string endField, IReadOnlyDictionary<string, string?> values)
    {
        if (mode == "day")
            return ModelViews.Time(values.GetValueOrDefault("date")) is { } date
                ? ModelViews.DayMove(ModelViews.Time(row!.GetValueOrDefault(startField)), ModelViews.Time(row!.GetValueOrDefault(endField)), date) : ViewMove.Refused(ModelViews.NoSpan);
        var start = ModelViews.Time(values.GetValueOrDefault("start"));
        if (endField != startField) return ModelViews.SpanMove(start, ModelViews.Time(values.GetValueOrDefault("end")));
        return start is null ? ViewMove.Refused(ModelViews.NoSpan) : new ViewMove(start, start, null);
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var mode = EntityJson.Str(p["mode"]);
        var steps = ModelViews.MoveSteps(mode);
        var startField = EntityJson.Str(p["start"]);
        var endField = EntityJson.Str(p["end"]) ?? startField;   // without an end the start alone moves
        var laneField = EntityJson.Str(p["lane"]);
        if (steps.Count == 0 || (mode != "lane" && (startField is null || type.Field(startField) is null || type.Field(endField!) is null))
            || (mode == "lane" && (laneField is null || type.Field(laneField) is null))) return NotSetUp();

        var values = invocation.Values;
        int id = 0;
        Dictionary<string, object?>? row = null;
        ViewMove? moved = null;
        ActionOutcome? stopped = null;
        PhaseGuardPlan? plan = null;
        PhaseCaller? caller = null;
        TranslatableText? Stop(ActionOutcome outcome) { stopped = outcome; return outcome.Reason ?? MoveRefused; }

        async Task<TranslatableText?> Step(string step)
        {
            switch (step)
            {
                case "phase-guard":
                    if (p[PhaseGuard.Setting] is not JsonObject phaseGuard) return null;
                    (var guardRefusal, plan, caller) = await PhaseAsync(services, db, phaseGuard, invocation, ct);
                    return guardRefusal is null ? null : Stop(guardRefusal);
                case "row":
                    if (Id(invocation) is not { } rowId || await RecordFields.RowAsync(db, type, rowId, ct) is not { } current
                        || !await RecordRowAccess.CanSeeAsync(db, type, rowId, invocation.Roles, invocation.UserName, ct)) return Stop(type.NotFound());
                    (id, row) = (rowId, current);
                    return await RecordGates.RefusalAsync(services, db, type, p, rowId, invocation, ct) is { } gated ? Stop(gated) : null;   // SCRUM-1350: the named gate, as record.update asks it
                case "duration":
                    moved = Moved(mode, row, startField!, endField!, values);
                    return moved.Refusal;
                case "deny":
                    return await RefusalTexts.DeniedAsync(services, db, type, p["deny"], row, invocation, ct);   // SCRUM-1350: with the user's employee, discipline and domain
                case "guards":
                    if (RecordRules.Parse(p["guards"]) is not { Count: > 0 } guards) return null;
                    return RefusalTexts.Join((await RecordRules.CheckAsync(services, db, type with { Rules = guards }, row!, id, invocation.UserName, ct)).Select(RecordRules.MessageOf));
                case "check":
                    if (EntityJson.Str(p["check"]) is not { } name) return null;
                    var status = ModelFlow.StatusField(type) is { } statusField ? row!.GetValueOrDefault(statusField.Name) as string : null;
                    return await NamedCheckAsync(services, name, new NamedFunctionCall(type.Key, id, new Dictionary<string, object?>(row!, StringComparer.Ordinal), ScreenViews.MoveHandler, status,
                        status ?? "", invocation.UserName, invocation.Roles, services), ct);
                default:
                    return null;   // the write runs after the checks
            }
        }

        var (_, refusal) = await ModelViews.RunStepsAsync(steps.Where(s => s != "write").ToList(), Step);
        if (refusal is not null) return stopped ?? ActionOutcome.Refused(refusal);

        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (mode != "lane")
        {
            changes[startField!] = moved!.Start;
            if (endField != startField) changes[endField!] = moved.End;
        }
        if (mode == "lane" || mode == "day" && laneField is not null && values.ContainsKey("to"))   // a calendar with lanes: the drop names the lane too
        {
            var lane = string.IsNullOrWhiteSpace(values.GetValueOrDefault("to")) ? null : RecordValues.Convert(RecordFields.Of(type, laneField!)!, values.GetValueOrDefault("to"), invocation.UserName);
            if (lane is EntityJson.NotConvertible) return ActionOutcome.Refused("to", ModelViews.NotValid);
            changes[laneField!] = lane;
        }
        var version = values.GetValueOrDefault("version") is { Length: > 0 } posted ? posted : null;
        if (await RecordWrites.UpdateAsync(services, db, type, id, row!, changes, invocation.UserName, ct, p, version) is { } unwritten) return unwritten;
        if (plan is not null && caller is not null)
            await PhaseGuard.RecordAsync(services, plan, caller, values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal));
        return ActionOutcome.Done();
    }
}

/// <summary>
/// SCRUM-1294 (E2 IB6b): <c>preview.pin</c>, the derived save of a comment pin of a preview (the action at the screen's key; <c>{ "recordType": "m.x", "file": {...}, "pins": {...} }</c>, posts
/// <c>{ id, fileId, page, x, y, note }</c>), in the order of the old pin saves: the write right of the record (owner-edit; the pin model's own right does not stand in for it), then the posted
/// file must be the previewed file of a record the user sees (<see cref="ScreenViews.PinSave"/>, ruling 4), then the pin is written through the record write (a new pin, or a pin of that record).
/// </summary>
public sealed class PreviewPinAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "preview.pin";

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static async Task<RecordType?> OwnerAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
        => await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct) is { IsModel: true } type ? type : null;

    /// <summary>SCRUM-1283: owner-edit, the write right of the record the file belongs to, the run's first check.</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return await OwnerAsync(scope.ServiceProvider, invocation, ct) is { } type && await RecordAccess.CanWriteAsync(scope.ServiceProvider, type, type.EditPermission, invocation.Roles, ct);
    }

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (!RecordSql.IsModelKey(EntityJson.Str(parameters?["recordType"]), out _, out _))
            errors.Add(new("/recordType", "required", "Def_Err_Required", "parameters.recordType is the address of the model whose records own the files."));
        var view = new JsonObject { ["kind"] = "preview", ["file"] = parameters?["file"]?.DeepClone(), ["pins"] = parameters?["pins"]?.DeepClone() };
        if (parameters?["pins"] is null) errors.Add(new("/pins", "required", "Def_Err_Required", "pins is the pin model of the preview."));
        errors.AddRange(ScreenFields.Validate(new JsonObject { ["view"] = view }).Where(e => e.Pointer.StartsWith("/view/", StringComparison.Ordinal))
            .Select(e => e with { Pointer = e.Pointer["/view".Length..] }));
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var p = invocation.Parameters;
        if (await OwnerAsync(services, invocation, ct) is not { } type || p?["file"] is not JsonObject file || p["pins"] is not JsonObject pins)
            return ActionOutcome.Refused(ModelViews.NotSetUp);
        var view = new JsonObject { ["file"] = file.DeepClone(), ["pins"] = pins.DeepClone() };
        var values = invocation.Values;
        if (!await RecordAccess.CanWriteAsync(services, type, type.EditPermission, invocation.Roles, ct)) return ActionOutcome.Refused(ScreenViews.PinNotAllowed);

        var db = services.GetRequiredService<PEMSDbContext>();
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        IReadOnlyDictionary<string, object?>? postedFile = null, previewed = null;
        int? ownerId = null;
        if (await registry.GetAsync(EntityJson.Str(file["model"]), ct) is { IsModel: true } fileType && RecordLookups.Id(values.GetValueOrDefault("fileId")) is { } fileId
            && await RecordFields.RowAsync(db, fileType, fileId, ct) is { } fileRow && await RecordRowAccess.CanSeeAsync(db, fileType, fileId, invocation.Roles, invocation.UserName, ct)
            && RecordLookups.Id(fileRow.GetValueOrDefault(EntityJson.Str(file["owner"]) ?? "")) is { } owner && await RecordRowAccess.CanSeeAsync(db, type, owner, invocation.Roles, invocation.UserName, ct))
        {
            postedFile = fileRow;
            ownerId = owner;
            var (_, files) = await ModelViews.OwnedRowsAsync(scopes, services, fileType.Key, EntityJson.Str(file["owner"])!, owner.ToString(CultureInfo.InvariantCulture),
                invocation.Culture, invocation.Roles, invocation.UserName, ct);
            previewed = ScreenViews.PreviewedFile(file, files);
        }
        var (row, refusal) = ScreenViews.PinSave(view, postedFile, previewed, true, values);
        if (refusal is not null) return ActionOutcome.Refused(refusal);
        if (await registry.GetAsync(EntityJson.Str(pins["model"]), ct) is not { IsModel: true } pinType) return ActionOutcome.Refused(ModelViews.NotSetUp);
        foreach (var (name, value) in row!.ToList())   // the posted text as the field's value (page, x, y as numbers)
            if (value is string text && RecordFields.Of(pinType, name) is { } field) row[name] = RecordValues.Convert(field, text, invocation.UserName);
        if (row.Values.Any(v => v is EntityJson.NotConvertible)) return ActionOutcome.Refused(ModelViews.NotValid);
        if (RecordLookups.Id(values.GetValueOrDefault("id")) is { } pinId)   // a pin moved or its note changed: only a pin of the same record
        {
            if (await RecordFields.RowAsync(db, pinType, pinId, ct) is not { } current || RecordLookups.Id(current.GetValueOrDefault(EntityJson.Str(pins["owner"]) ?? "")) != ownerId)
                return pinType.NotFound();
            return await RecordWrites.UpdateAsync(services, db, pinType, pinId, current, row, invocation.UserName, ct) ?? ActionOutcome.Done();
        }
        return await RecordWrites.CreateAsync(services, db, pinType, row, invocation.UserName, invocation.Roles, null, ct) ?? ActionOutcome.Done();
    }
}
