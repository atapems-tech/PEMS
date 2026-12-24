using System.Globalization;
using System.Text.Json.Nodes;
using Hangfire;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1): the rows of a model as an e-mail outbox. A model keeps one row per message (address, name, subject, body, a state, the attempts, the last error, the time it
// was sent); earlier steps of the action write the rows (record.create, record.createFrom), and two steps hand them to the mail server of the organisation:
//   { "handler": "mail.check" }
//       refuses the action while the mail sender of the server is switched off (first step: nothing is read or written for a message that cannot leave).
//   { "handler": "record.mail", "as": "mail", "values": { "ownerId": "field:ownerId", "stamp": "step:v.stamp" },
//     "parameters": { "recordType": "shop.notice", "where": { "owner": "param:ownerId", "queued-at": "param:stamp" },
//                     "fields": { "to": "to-address", "toName": "to-name", "subject": "subject", "body": "body", "status": "state", "attempts": "attempts", "error": "last-error", "sentAt": "sent-at" },
//                     "states": { "queued": "Queued", "sent": "Sent", "failed": "Failed" }, "maxAttempts": 3 } }
//       queues one background job for each row the where keeps that is in the queued state (at most MaxRows; the where is the record where, "param:name" a value of the step). The jobs are
//       queued after the commit of the action (ActionAfterCommit), so a refused action sends nothing. The user needs the edit right of the record type and sees only the rows the row access
//       shows. toName and sentAt are optional. It returns count.
// The job (RecordMailJob, one class for every model) sends one row: a row that is no longer queued or failed is left alone (sent rows are never sent twice); attempts is raised; a sent
// row gets the sent state, the time and an empty error; a failure gets the failed state and the error text (cut to 1000 characters) and is given back to the job runner, which tries again
// while attempts is below maxAttempts (1 to 10, default 3). The result is written through the update pipeline of the model (rules, audit, stamps).

/// <summary>The mail fields and states of an outbox model, as the step names them.</summary>
public sealed record RecordMailSpec(string To, string? ToName, string Subject, string Body, string Status, string Attempts, string Error, string? SentAt, string Queued, string Sent, string Failed, int MaxAttempts)
{
    public const int DefaultAttempts = 3, MaxError = 1000;
    private static readonly CatalogInputs FieldKeys = CatalogInputs.Of("mail.fields");
    private static readonly CatalogInputs StateKeys = CatalogInputs.Of("mail.states");

    /// <summary>The spec of the parameters of the step (or of the text a job carries); null when a required part is missing.</summary>
    public static RecordMailSpec? Parse(JsonObject? p)
    {
        if (p?["fields"] is not JsonObject f || p["states"] is not JsonObject s) return null;
        string? F(string key) => EntityJson.Str(f[key]) is { Length: > 0 } name ? name : null;
        string? S(string key) => EntityJson.Str(s[key]) is { Length: > 0 } value ? value : null;
        if (F("to") is not { } to || F("subject") is not { } subject || F("body") is not { } body || F("status") is not { } status || F("attempts") is not { } attempts || F("error") is not { } error) return null;
        if (S("queued") is not { } queued || S("sent") is not { } sent || S("failed") is not { } failed) return null;
        var max = p["maxAttempts"] is JsonValue mv && mv.TryGetValue<int>(out var n) ? n : DefaultAttempts;
        return new RecordMailSpec(to, F("toName"), subject, body, status, attempts, error, F("sentAt"), queued, sent, failed, max);
    }

    /// <summary>What the job carries: the fields, the states and the attempts of the step, as text.</summary>
    public static string Carried(JsonObject p)
        => new JsonObject { ["fields"] = p["fields"]?.DeepClone(), ["states"] = p["states"]?.DeepClone(), ["maxAttempts"] = p["maxAttempts"]?.DeepClone() }.ToJsonString();

    public static void Check(JsonObject p, List<DefinitionFieldError> errors)
    {
        if (p["fields"] is not JsonObject fields) errors.Add(new("/fields", "required", "Def_Err_Required", "fields is { to, toName, subject, body, status, attempts, error, sentAt }: each a field of the record (toName and sentAt are optional)."));
        else
        {
            foreach (var (key, node) in fields)
            {
                if (!FieldKeys.Contains(key)) errors.Add(new("/fields/" + key, "unknown-property", "Def_Err_UnknownProperty", $"'{key}' is not a mail field."));
                else if (!RecordSql.IsName(EntityJson.Str(node))) errors.Add(new("/fields/" + key, "invalid-name", "Def_Err_Key", "A mail field names a field of the record."));
            }
            foreach (var key in FieldKeys.Where(k => k is not ("toName" or "sentAt") && fields[k] is null)) errors.Add(new("/fields/" + key, "required", "Def_Err_Required", $"fields.{key} is required."));
        }
        if (p["states"] is not JsonObject states) errors.Add(new("/states", "required", "Def_Err_Required", "states is { queued, sent, failed }: the values the status field holds."));
        else
        {
            foreach (var (key, node) in states)
            {
                if (!StateKeys.Contains(key)) errors.Add(new("/states/" + key, "unknown-property", "Def_Err_UnknownProperty", $"'{key}' is not a mail state."));
                else if (EntityJson.Str(node) is not { Length: > 0 and <= 50 }) errors.Add(new("/states/" + key, "wrong-type", "Def_Err_Type", "A mail state is a text of 1 to 50 characters."));
            }
            foreach (var key in StateKeys.Where(k => states[k] is null)) errors.Add(new("/states/" + key, "required", "Def_Err_Required", $"states.{key} is required."));
            if (StateKeys.Select(k => EntityJson.Str(states[k])).Where(v => v is not null).GroupBy(v => v, StringComparer.Ordinal).Any(g => g.Count() > 1))
                errors.Add(new("/states", "duplicate", "Def_Err_Duplicate", "The three mail states are different values."));
        }
        if (p["maxAttempts"] is { } max && !(max is JsonValue mv && mv.TryGetValue<int>(out var n) && n is >= 1 and <= 10)) errors.Add(new("/maxAttempts", "out-of-range", "Def_Err_Range", "maxAttempts is a whole number from 1 to 10."));
    }

    /// <summary>The mail fields the record type does not have as the kind the outbox needs (texts, a whole number of attempts, a date-time of sending); empty when the type fits.</summary>
    public IReadOnlyList<string> Misfits(RecordType type)
    {
        var bad = new List<string>();
        foreach (var name in new[] { To, ToName, Subject, Body, Status, Error }.OfType<string>())
            if (type.Field(name) is not { Type: "text" or "choice" or "status" }) bad.Add(name);
        if (type.Field(Attempts) is not { Type: "number" }) bad.Add(Attempts);
        if (SentAt is not null && type.Field(SentAt) is not { Type: "datetime" or "date" }) bad.Add(SentAt);
        return bad;
    }

    private static string Text(object? value) => EntityJson.Show(RecordValues.Shown(value)) ?? "";

    /// <summary>Whether the job sends the row: only a queued or a failed one (a sent row, or one in a state of the model's own such as "skipped", is never sent).</summary>
    public bool Sendable(IReadOnlyDictionary<string, object?> row) => Text(row.GetValueOrDefault(Status)) is var state && (state == Queued || state == Failed);

    /// <summary>The message of the row, as stored.</summary>
    public EmailMessage Message(IReadOnlyDictionary<string, object?> row)
        => new(Text(row.GetValueOrDefault(To)), ToName is null || Text(row.GetValueOrDefault(ToName)) is not { Length: > 0 } name ? null : name, Text(row.GetValueOrDefault(Subject)), Text(row.GetValueOrDefault(Body)));

    /// <summary>The attempts of the row with this one.</summary>
    public int NextAttempt(IReadOnlyDictionary<string, object?> row)
        => (int.TryParse(Text(row.GetValueOrDefault(Attempts)), NumberStyles.Integer, CultureInfo.InvariantCulture, out var made) ? made : 0) + 1;

    /// <summary>The field texts of a sent row: the sent state, the attempts, no error and the time.</summary>
    public Dictionary<string, string?> SentTexts(int attempt, DateTime now)
    {
        var texts = new Dictionary<string, string?>(StringComparer.Ordinal) { [Status] = Sent, [Attempts] = attempt.ToString(CultureInfo.InvariantCulture), [Error] = null };
        if (SentAt is not null) texts[SentAt] = now.ToString("s", CultureInfo.InvariantCulture);
        return texts;
    }

    /// <summary>The field texts of a failed attempt: the failed state, the attempts and the error, cut to <see cref="MaxError"/> characters.</summary>
    public Dictionary<string, string?> FailedTexts(int attempt, string error)
        => new(StringComparer.Ordinal) { [Status] = Failed, [Attempts] = attempt.ToString(CultureInfo.InvariantCulture), [Error] = error.Length <= MaxError ? error : error[..MaxError] };

    /// <summary>Whether the job runner tries again after a failed attempt.</summary>
    public bool Retries(int attempt) => attempt < MaxAttempts;
}

/// <summary><c>mail.check</c>: refuses the action while the mail sender of the server is switched off (see the head of the file).</summary>
public sealed class MailCheckStep(IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "mail.check";
    public static readonly TranslatableText Off = TranslatableText.Of(("en", "Email is switched off on this server."), ("fa", "ایمیل روی این سرور خاموش است."));

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
        => (parameters ?? []).Select(p => new DefinitionFieldError("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of mail.check (it has none).")).ToList();

    public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return Task.FromResult(scope.ServiceProvider.GetService<IEmailSender>() is { IsEnabled: true } ? ActionOutcome.Done() : ActionOutcome.Refused(Off));
    }
}

/// <summary><c>record.mail</c>: queues the sending of the queued rows a where keeps (see the head of the file).</summary>
public sealed class RecordMailStep(IServiceScopeFactory scopes) : IActionHandler, IStepResultKeys, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.mail";
    public const int MaxRows = 500;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("action:record.mail");
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    private static ActionOutcome NotSetUp() => ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["count"];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return errors;
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of record.mail."));
        if (parameters["where"] is not JsonObject { Count: > 0 } where || !RecordFilter.IsWhere(where)) errors.Add(new("/where", "required", "Def_Err_Required", "where says which rows are sent (never every row). " + RecordFilter.WhereShape));
        RecordMailSpec.Check(parameters, errors);
        return errors;
    }

    /// <summary>SCRUM-1364: the rights part of the run (the edit right of the record type), no row read; the run and <see cref="MayAsync"/> ask this one check.</summary>
    private static async Task<(RecordType? Type, GateResult Gate)> GateAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(invocation.Parameters?["recordType"]), ct) is not { } type)
            return (null, GateResult.Stop(NotSetUp()));
        if (RecordWrites.ReadOnly(type) is { } readOnly) return (null, GateResult.Stop(readOnly));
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
        if (p?["where"] is not JsonObject where || RecordMailSpec.Parse(p) is not { } spec) return NotSetUp();
        var (gated, gate) = await GateAsync(services, invocation, ct);
        if (gate.Refusal is { } refused) return refused;
        var type = gated!;
        if (spec.Misfits(type).Count > 0) return NotSetUp();
        if (services.GetService<IEmailSender>() is not { IsEnabled: true }) return ActionOutcome.Refused(MailCheckStep.Off);
        if (services.GetService<IBackgroundJobClient>() is not { } jobs) return NotSetUp();
        type = await RecordRowAccess.BindAsync(services, type, invocation.Roles, ct);
        var db = services.GetRequiredService<PEMSDbContext>();

        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, invocation.Roles, invocation.UserName);
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, type, where, key => invocation.Values.GetValueOrDefault(key), ct), invocation.UserName);
        filter.Add(RecordSql.Column(type, spec.Status) + " = " + filter.Param(spec.Queued));   // only rows that wait: a sent, failed or skipped row is never queued by a where that is too wide
        var id = RecordSql.Sys(type, "id");
        var rows = await RecordDb.RowsAsync(db, $"SELECT TOP ({(MaxRows + 1).ToString(CultureInfo.InvariantCulture)}) {id} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {id};", parameters, ["id"], ct);
        if (rows.Count > MaxRows) return ActionOutcome.Refused(Msg($"This step would send more than {MaxRows} messages; it is refused.", $"این گام بیش از {MaxRows} پیام می‌فرستاد؛ پذیرفته نشد."));

        var carried = RecordMailSpec.Carried(p);
        var key = type.Key;
        foreach (var row in rows)
        {
            var rowId = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
            ActionAfterCommit.Run(db, () => jobs.Enqueue<RecordMailJob>(job => job.SendAsync(key, rowId, carried)));
        }
        return ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal) { ["count"] = rows.Count.ToString(CultureInfo.InvariantCulture) });
    }
}

/// <summary>The one background job of every outbox model: sends one row and writes the result (see the head of the file). The job runner makes it in a scope of its own.</summary>
public sealed class RecordMailJob(IServiceProvider services, IEmailSender email)
{
    public async Task SendAsync(string recordType, int id, string carried)
    {
        var ct = CancellationToken.None;
        if (RecordMailSpec.Parse(JsonNode.Parse(carried) as JsonObject) is not { } spec) return;
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(recordType, ct) is not { } type || spec.Misfits(type).Count > 0) return;
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } current || !spec.Sendable(current)) return;   // gone, sent already or not a row to send: nothing to do, however often the job runs

        var attempt = spec.NextAttempt(current);
        Exception? failure = null;
        Dictionary<string, string?> texts;
        try
        {
            await email.SendAsync(spec.Message(current), ct);
            texts = spec.SentTexts(attempt, DateTime.Now);
        }
        catch (Exception e)
        {
            failure = e;
            texts = spec.FailedTexts(attempt, e.Message);
        }

        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, text) in texts)
        {
            if (type.Field(name) is not { } field) continue;
            var value = RecordValues.Convert(field, text, null);
            if (value is not EntityJson.NotConvertible) changes[name] = value;
        }
        var refused = await RecordWrites.UpdateAsync(services, db, type, id, current, changes, null, ct);
        // a failed attempt goes back to the job runner while another one is allowed; after the last one the row stays failed (a person sends it again)
        if (failure is not null && spec.Retries(attempt)) throw new InvalidOperationException(failure.Message, failure);
        if (failure is null && refused is not null)
            services.GetService<ILogger<RecordMailJob>>()?.LogWarning("The message {RecordType}/{Id} was sent but its row could not be updated.", recordType, id);
    }
}
