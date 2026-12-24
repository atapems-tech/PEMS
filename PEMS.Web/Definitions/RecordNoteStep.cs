using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1): record.note (a step): one readable row in the audit trail of a record that says what an action of several steps did (how many messages were queued for a
// tender, how many rows an import added to an order). The rows the other steps write are audited by their own writes; this is the one line a person reads on the parent record.
//   { "handler": "record.note", "values": { "id": "field:orderId", "queued": "step:rows.count" },
//     "parameters": { "recordType": "shop.order", "action": "SendNotices", "text": "Queued: {queued}", "max": 1000 } }
// The value id names the record. action is the name of the audit row (1 to 50 characters); {name} in the text is a value of the step, each cut to max characters (1 to 4000, default
// 1000), as the note of a deactivation is filled (RecordAuditNote). The user needs the edit right of the record type and must see the row. It changes nothing on the record itself.

public sealed class RecordNoteStep(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.note";
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return errors;
        foreach (var p in parameters) if (!CatalogInputs.Of("action:record.note").Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of record.note."));
        if (EntityJson.Str(parameters["action"]) is not { Length: > 0 and <= 50 }) errors.Add(new("/action", "required", "Def_Err_Required", "action is the name of the audit row (1 to 50 characters)."));
        if (EntityJson.Str(parameters["text"]) is not { Length: > 0 and <= 500 }) errors.Add(new("/text", "required", "Def_Err_Required", "text is the line of the audit row (1 to 500 characters); {name} is a value of the step."));
        if (parameters["max"] is { } max && !(max is JsonValue mv && mv.TryGetValue<int>(out var n) && n is >= 1 and <= RecordAuditNote.MaxText))
            errors.Add(new("/max", "out-of-range", "Def_Err_Range", $"max is a whole number from 1 to {RecordAuditNote.MaxText}."));
        return errors;
    }

    /// <summary>SCRUM-1364: the rights part of the run (the edit right of the record type), no row read; the run and <see cref="MayAsync"/> ask this one check.</summary>
    private static async Task<(RecordType? Type, GateResult Gate)> GateAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct) is not { } type)
            return (null, GateResult.Stop(ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."))));
        return await RecordAccess.CanWriteAsync(services, type, type.EditPermission, invocation.Roles, ct) ? (type, GateResult.Pass)
            : (null, GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."))));
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return !(await GateAsync(scope.ServiceProvider, invocation, ct)).Gate.Denied;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var p = invocation.Parameters;
        var notSetUp = ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        if (p is null || EntityJson.Str(p["action"]) is not { Length: > 0 } action || EntityJson.Str(p["text"]) is not { Length: > 0 } text) return notSetUp;
        var (gated, gate) = await GateAsync(services, invocation, ct);
        if (gate.Refusal is { } refused) return refused;
        var type = await RecordRowAccess.BindAsync(services, gated!, invocation.Roles, ct);
        var db = services.GetRequiredService<PEMSDbContext>();
        var notFound = ActionOutcome.Refused(Msg("The record no longer exists.", "رکورد دیگر وجود ندارد."));
        if (!int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return notFound;
        if (await RecordFields.RowAsync(db, type, id, ct) is null || !await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return notFound;
        var max = p["max"] is JsonValue mv && mv.TryGetValue<int>(out var n) ? n : 1000;
        await RecordAudit.WriteAsync(db, [new RecordAuditRow(RecordAudit.EntityOf(type), id.ToString(CultureInfo.InvariantCulture), action, RecordAuditNote.Text(text, invocation.Values, max))], invocation.UserName, ct);
        return ActionOutcome.Done();
    }
}
