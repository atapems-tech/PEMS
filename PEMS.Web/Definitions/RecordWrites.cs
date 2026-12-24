using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A5 of SCRUM-1250): the record write pipeline in one place. The steps of record.create, record.createFrom and record.update moved here from <see cref="RecordWriteAction"/>,
/// in the order they ran there, so a flow effect (B4), an import (IA6) or a board move (IB1) writes a row with the same defaults, computed fields, required, rules, unique, numbering,
/// history and rollups as a form does. The order is a pure plan (<see cref="CreateSteps"/>, <see cref="UpdateSteps"/>, <see cref="AfterStatusMoveSteps"/>) and the runs follow it step by step.
/// The actions keep what is theirs: the gate, <c>map</c> (<see cref="RecordWriteAction"/>'s Apply), <c>deny</c>, the action's <c>unique</c> and the redirect. <c>deny</c> stays where it sat:
/// on create it is the <c>gate</c> callback, after required and before the rules; on update the action runs it on the current row before Apply. <paramref name="parameters"/> of the steps
/// is the action's (its <c>defaults</c>, <c>required</c>, <c>unique</c> and <c>map</c>, which names the form field of a refusal); null for a write that has no action (a flow effect).
/// </summary>
public static class RecordWrites
{
    public const string Defaults = "defaults", InitialStatus = "initial-status", Compute = "compute", Required = "required", Gate = "gate", Rules = "rules", Unique = "unique",
        Insert = "insert", History = "history", Rollups = "rollups", StatusGuard = "status-guard", RequiredChangedOnly = "required-changed-only", Update = "update",
        LookupsExist = "lookups-exist", Html = "html", Rank = "rank", Numbering = "numbering", Next = "next", Codec = "codec", Index = "index", Scheme = "number-scheme";

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    /// <summary>The steps of a create, in the engine's order; <see cref="History"/> (the start in the workflow history) only for a model with a workflow.</summary>
    public static IReadOnlyList<string> CreateSteps(RecordType type, bool hasFlow)
        => [Defaults, .. Formats(type, Scheme), .. Formats(type, Next), InitialStatus, .. Formats(type, Html), .. Formats(type, Codec), Compute, Required, Gate, .. Integrity(type), Rules, Unique, .. Formats(type, Rank), .. Formats(type, Numbering), Insert, .. (hasFlow ? new[] { History } : Array.Empty<string>()), Rollups, .. Formats(type, Index)];

    /// <summary>The steps of an update, in the engine's order: required is checked for the changed fields only, and so are the lookups that require an active row.</summary>
    public static IReadOnlyList<string> UpdateSteps(RecordType type) => [StatusGuard, .. Formats(type, Html), .. Formats(type, Codec), RequiredChangedOnly, .. Integrity(type), Compute, Rules, Unique, .. Formats(type, Rank), Update, Rollups, .. Formats(type, Index)];

    /// <summary>
    /// SCRUM-1302 (A13): the steps of the field formats, only for a type that has such a field (the others keep their steps): <see cref="Html"/> cleans the rich text before required sees it
    /// (<see cref="RecordHtml"/>), <see cref="Rank"/> puts a new row, or one moved to another scope, last in its scope (<see cref="RecordRanks.Place"/>) just before the write.
    /// </summary>
    private static string[] Formats(RecordType type, string step) => step switch
    {
        Html when type.Fields.Any(f => RecordHtml.IsHtml(f.Format) || f.Sanitize is not null) => [Html],   // SCRUM-1250 (wave 2, P16): or a field cleaned on every write
        Next when type.Fields.Any(f => f.NextScope is not null) => [Next],   // SCRUM-1250 (wave 2, P13): the next order number of a scope
        Codec when type.Fields.Any(f => f.Codec is not null) => [Codec],   // SCRUM-1250 (wave 2, P15): the stored form of an edited text
        Rank when type.Fields.Any(f => f.Rank is not null) => [Rank],
        Index when type.Index is not null => [Index],   // SCRUM-1250 (wave 2f): the knowledge-base entry of the written row, last (the row is written and its rollups are done)
        Scheme when RecordNumberScheme.Any(type) => [Scheme],   // SCRUM-1250 (ERP round 1): the number of an admin scheme of a named document type, before required
        Numbering when type.IsModel && type.Fields.Any(f => f.Numbering is not null) => [Numbering],   // SCRUM-1302 (A9): an admin scheme, else the pattern's lookup tokens
        _ => [],
    };

    /// <summary>SCRUM-1302 (A13, E2 IB1): the refusal of an update whose expected row version is not the row's any more (the text of the workflow move).</summary>
    public static readonly TranslatableText Stale = Msg("The record was changed meanwhile; reload and try again.", "رکورد هم‌زمان تغییر کرد؛ دوباره بارگذاری کنید و دوباره تلاش کنید.");

    /// <summary>SCRUM-1302 (E1-A1): the <see cref="LookupsExist"/> step, only for a type with a lookup that requires an active row (the others keep their steps).</summary>
    private static string[] Integrity(RecordType type) => type.Fields.Any(f => f.RequireActive || f.MustExist is not null) ? [LookupsExist] : [];

    /// <summary>The steps after a workflow moved a record's status: the computed fields and the rollups follow; no save rule is checked (a move never ran them).</summary>
    public static IReadOnlyList<string> AfterStatusMoveSteps(RecordType type) => [Compute, Rollups];

    /// <summary>
    /// Creates one row (<paramref name="row"/>: the posted values; on success it also holds the new <c>id</c> and the number of a numbered field) with every step of <see cref="CreateSteps"/>.
    /// A model with a workflow starts in its initial status and writes the row and its start in the history in one transaction (the caller's, else its own). <paramref name="gate"/> runs after
    /// required and before the rules (the action's <c>deny</c>); null for none. Null when the row was written, else the refusal.
    /// </summary>
    public static async Task<ActionOutcome?> CreateAsync(IServiceProvider services, PEMSDbContext db, RecordType type, Dictionary<string, object?> row, string? userName, IReadOnlyCollection<string> roles,
        Func<ActionOutcome?>? gate, CancellationToken ct, JsonObject? parameters = null)
    {
        var flow = await ModelFlows.ForAsync(services, type, ct);
        Task<ActionOutcome?> Create() => CreateRowAsync(services, db, type, row, userName, roles, gate, flow, parameters, rollups: true, ct);
        return flow is null ? await Create() : await RecordTransaction.RunAsync(db, Create, refused => refused is null, ct);   // SCRUM-1264: the row and its start in the history together
    }

    /// <summary>
    /// The steps of <see cref="CreateSteps"/> for one row, in a transaction the caller holds when the type has a workflow (<paramref name="flow"/>). <paramref name="rollups"/> false leaves the
    /// rollups to the caller, which refreshes them once for many rows (record.createFrom).
    /// </summary>
    internal static async Task<ActionOutcome?> CreateRowAsync(IServiceProvider services, PEMSDbContext db, RecordType type, Dictionary<string, object?> row, string? userName, IReadOnlyCollection<string> roles,
        Func<ActionOutcome?>? gate, ModelFlow? flow, JsonObject? parameters, bool rollups, CancellationToken ct)
    {
        if (ReadOnly(type) is { } readOnly) return readOnly;   // SCRUM-1302 (A7)
        IReadOnlyDictionary<string, string>? tokens = null;
        ActionOutcome? broken = null;   // SCRUM-1383: what the save rules refuse, told with what the unique rules refuse
        foreach (var step in CreateSteps(type, flow is not null))
        {
            if (step == Numbering)   // SCRUM-1302 (A9)
            {
                var (numberRefusal, tokenValues) = await NumberingAsync(services, db, type, parameters, row, ct, userName);
                if (numberRefusal is not null) return numberRefusal;
                tokens = tokenValues;
                continue;
            }
            if (step == Rules) broken = await RulesAsync(services, db, type, parameters, row, null, userName, ct);
            var refused = step switch
            {
                Defaults => ApplyDefaults(type, parameters, row, userName, AsksEmployee(type, parameters) ? await ModelFlowActors.EmployeeOfAsync(db, userName, ct) : null,
                    AsksUserId(parameters) && !string.IsNullOrEmpty(userName) ? await db.Users.Where(u => u.UserName == userName).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct) : null,
                    AsksFullName(parameters) ? (await FlowUser.WithNameAsync(db, FlowUser.Of(userName, []), ct)).FullName ?? userName : null),   // SCRUM-1250 (E5)
                InitialStatus => SetInitial(flow, type, row) ?? (flow?.Rows is null ? null : await ModelFlowRows.SetInitialAsync(services, db, flow, type, row, userName, ct)),   // SCRUM-1250 (wave 2, P17)
                Compute => await ComputeAsync(services, db, type, row, userName, ct),
                Required => CheckRequired(type, parameters, row, onlyMapped: false),
                Html => CleanHtml(services, type, row),
                Next => await FieldNormalize.PlaceNextAsync(db, type, row, ct),
                Codec => FieldCodecs.Encode(services, type, parameters, row),
                Rank => await PlaceAsync(db, type, row, null, ct),
                Scheme => await RecordNumberScheme.ApplyAsync(services, type, row),
                Gate => gate?.Invoke(),
                LookupsExist => await LookupsExistAsync(services, db, type, parameters, row, null, ct),
                Rules => null,
                Unique => ActionOutcome.Both(broken, await CheckUniqueAsync(services, db, type, parameters, row, null, userName, ct)),
                Insert => await LinkedAsync(type, row, () => InsertAsync(db, type, row, userName, ct, tokens)),
                History => await HistoryAsync(services, db, flow!, type, row, userName, roles, ct),
                Rollups => rollups ? await RollupsAsync(services, db, type, [row], userName, ct) : null,
                Index => Indexed(services, db, type, row),
                _ => throw new InvalidOperationException(step),
            };
            if (refused is not null) return refused;
        }
        return null;
    }

    /// <summary>SCRUM-1070: a write of rows outside the record's own row (a link list, a side row) that names a row which does not exist (error 547) is refused with a text, not a failure. Null = written.</summary>
    private static async Task<ActionOutcome?> LinkedAsync(RecordType type, IReadOnlyDictionary<string, object?> written, Func<Task<ActionOutcome?>> write)
    {
        try { return await write(); }
        catch (Microsoft.Data.SqlClient.SqlException e) when (e.Number == 547 && RecordSideRows.Any(type, written))
        {
            return ActionOutcome.Refused(Msg("A linked row does not exist.", "ردیف پیوندی وجود ندارد."));
        }
    }

    /// <summary>SCRUM-1250 (wave 2f): the <see cref="Index"/> step: the knowledge-base entry of the written row (best effort, never a refusal).</summary>
    private static ActionOutcome? Indexed(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyDictionary<string, object?> row)
    {
        RecordIndex.Apply(services, db, type, row);   // queued, never awaited: a background service makes the entry after the commit
        return null;
    }

    /// <summary>
    /// Changes the row <paramref name="id"/> (<paramref name="current"/>: its stored values; <paramref name="changes"/>: the fields the write sets, the computed fields are added) with every step of
    /// <see cref="UpdateSteps"/>. Null when the row was written, else the refusal (the row no longer exists when no row was changed).
    /// </summary>
    public static async Task<ActionOutcome?> UpdateAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> current, Dictionary<string, object?> changes,
        string? userName, CancellationToken ct, JsonObject? parameters = null, string? expectedVersion = null)
    {
        if (ReadOnly(type) is { } readOnly) return readOnly;   // SCRUM-1302 (A7)
        var merged = new Dictionary<string, object?>(current, StringComparer.Ordinal);
        ActionOutcome? broken = null;   // SCRUM-1383, as in a create
        foreach (var step in UpdateSteps(type))
        {
            ActionOutcome? refused;
            switch (step)
            {
                case StatusGuard:
                    refused = await StatusGuardAsync(services, type, current, changes, ct);
                    break;
                case RequiredChangedOnly:
                    refused = CheckRequired(type, parameters, changes, onlyMapped: true);
                    if (refused is null) foreach (var (k, v) in changes) merged[k] = v;
                    break;
                case LookupsExist:
                    refused = await LookupsExistAsync(services, db, type, parameters, changes, current, ct);
                    break;
                case Html:
                    refused = CleanHtml(services, type, changes);
                    break;
                case Codec:
                    refused = FieldCodecs.Encode(services, type, parameters, changes);
                    break;
                case Rank:
                    refused = await PlaceAsync(db, type, merged, current, ct);
                    if (refused is null) foreach (var f in type.Fields.Where(f => f.Rank is not null && !RecordWriteAction.Same(merged.GetValueOrDefault(f.Name), current.GetValueOrDefault(f.Name)))) changes[f.Name] = merged[f.Name];
                    break;
                case Compute:
                    refused = await ComputeAsync(services, db, type, merged, userName, ct);   // SCRUM-35: the computed fields follow the changed values
                    if (refused is null) foreach (var f in type.Fields.Where(f => f.Compute is not null)) changes[f.Name] = merged[f.Name];
                    break;
                case Rules:
                    broken = await RulesAsync(services, db, type, parameters, merged, id, userName, ct, current);
                    refused = null;
                    break;
                case Unique:
                    refused = ActionOutcome.Both(broken, await CheckUniqueAsync(services, db, type, parameters, merged, id, userName, ct));
                    break;
                case Update:
                    refused = await WriteChangesAsync(db, type, id, current, changes, userName, parameters, expectedVersion, ct);
                    break;
                case Rollups:
                    refused = await RollupsAsync(services, db, type, [current, merged], userName, ct);   // SCRUM-35: the parent before and after
                    break;
                case Index:
                    refused = Indexed(services, db, type, new Dictionary<string, object?>(merged, StringComparer.Ordinal) { ["id"] = id });
                    break;
                default:
                    throw new InvalidOperationException(step);
            }
            if (refused is not null) return refused;
        }
        return null;
    }

    /// <summary>The write of an update: only the changed fields, and with an expected version only while the row still has it.</summary>
    private static async Task<ActionOutcome?> WriteChangesAsync(PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> current, Dictionary<string, object?> changes, string? userName,
        JsonObject? parameters, string? expectedVersion, CancellationToken ct)
    {
        // SCRUM-1302 (A13): with an expected row version (hex text, as the board sends it) the row is written only while it still has that version
        var version = expectedVersion is null ? null : Version(expectedVersion);
        // SCRUM-1080: a link list the save did not change keeps its rows, with what they hold besides the linked id (the decision of an approval step)
        foreach (var (slug, links) in type.Adopt?.Links ?? new Dictionary<string, AdoptedLinks>())
            if (links.Text is null && changes.Count > 1 && changes.TryGetValue(slug, out var listed)
                && links.Ids(RecordValues.Shown(listed), id).SequenceEqual(links.Ids(RecordValues.Shown(current.GetValueOrDefault(slug)), id))) changes.Remove(slug);
        var stale = parameters?["stale"] is JsonObject staleText && staleText.Deserialize<TranslatableText>(PemsJson.Options) is { } own ? own : Stale;   // SCRUM-1250 (Tasks): the action's own refusal text
        if (expectedVersion is not null && (version is null || ModelViews.VersionColumnOf(type) is null)) return ActionOutcome.Refused(stale);   // SCRUM-1311: no version column, nothing to check against
        var written = 0;
        var unlinked = await LinkedAsync(type, changes, async () => { written = await UpdateRowAsync(db, type, id, changes, userName, ct, version); return null; });
        return unlinked ?? (written != 0 ? null : expectedVersion is null ? type.NotFound() : ActionOutcome.Refused(stale));
    }

    /// <summary>
    /// The steps of <see cref="AfterStatusMoveSteps"/> after a workflow wrote a record's new status (<paramref name="before"/> and <paramref name="after"/>: the row before and after the move): the
    /// computed fields are worked out again and written when they changed, then the rollups of the parents; no save rule. Null when done, else the refusal of a computed value that does not fit.
    /// </summary>
    public static async Task<ActionOutcome?> AfterStatusMoveAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyDictionary<string, object?> before, Dictionary<string, object?> after,
        string? userName, CancellationToken ct)
    {
        foreach (var step in AfterStatusMoveSteps(type))
        {
            ActionOutcome? refused = null;
            if (step == Compute && type.Fields.Any(f => f.Compute is not null))
            {
                var held = type.Fields.Where(f => f.Compute is not null).ToDictionary(f => f.Name, f => after.GetValueOrDefault(f.Name), StringComparer.Ordinal);
                refused = await ComputeAsync(services, db, type, after, userName, ct);
                var changed = held.Where(h => !RecordWriteAction.Same(h.Value, after.GetValueOrDefault(h.Key))).ToDictionary(h => h.Key, h => after.GetValueOrDefault(h.Key), StringComparer.Ordinal);
                var id = Convert.ToInt32(after.GetValueOrDefault("id"), CultureInfo.InvariantCulture);
                if (refused is null && changed.Count > 0 && id > 0) await UpdateRowAsync(db, type, id, changed, userName, ct);
            }
            else if (step == Rollups) refused = await RollupsAsync(services, db, type, [before, after], userName, ct);
            if (refused is not null) return refused;
        }
        return null;
    }

    /// <summary>The defaults for what the post left empty: the action's own (<c>defaults</c>), then the record type's (SCRUM-1233), then each field's.</summary>
    /// <remarks>SCRUM-1250 (E5): <paramref name="employee"/> is the signed-in user's employee id, the value of the default <c>"$employee"</c> (<see cref="RecordValues.EmployeeDefault"/>).</remarks>
    internal static ActionOutcome? ApplyDefaults(RecordType type, JsonObject? parameters, Dictionary<string, object?> row, string? userName, int? employee = null, int? userId = null, string? fullName = null)
    {
        foreach (var (name, v) in parameters?["defaults"] as JsonObject ?? [])
            if (row.GetValueOrDefault(name) is null or "")
                row[name] = FieldDefault(EntityJson.Str(v)) is { } others   // SCRUM-1250 (wave 2): "$field:a|b", the first of the row's own fields a, b that has a value
                    ? others.Select(o => row.GetValueOrDefault(o)).FirstOrDefault(x => x is not (null or ""))
                    : EntityJson.Str(v) == UserFullName ? fullName   // SCRUM-1080
                    : Fitting(RecordValues.Default(RecordFields.Of(type, name)!, v, userName, employee, userId));
        foreach (var (name, v) in type.Defaults ?? [])   // SCRUM-1233: the record type's defaults
            if (row.GetValueOrDefault(name) is null or "") row[name] = Fitting(RecordValues.Default(RecordFields.Of(type, name)!, v, userName, employee));
        foreach (var f in type.Fields.Where(f => f.Default is not null))
            if (row.GetValueOrDefault(f.Name) is null or "") row[f.Name] = Fitting(RecordValues.Default(f, f.Default, userName, employee));
        return null;
    }

    /// <summary>SCRUM-1250 (wave 2): the field names of an action default <c>"$field:a|b"</c> (the value of another field of the new row: the first that is not empty, in the order of
    /// the action's defaults); null for any other default.</summary>
    public static string[]? FieldDefault(string? value)
        => value is not null && value.StartsWith("$field:", StringComparison.Ordinal) && value.Length > 7 ? value[7..].Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null;

    /// <summary>SCRUM-1250 (E5): whether a default of the create (the action's, the record type's or a field's) is <c>"$employee"</c>, so the employee of the user is read once, and only then.</summary>
    public static bool AsksEmployee(RecordType type, JsonObject? parameters)
        => (parameters?["defaults"] as JsonObject ?? []).Select(p => p.Value).Concat((type.Defaults ?? []).Select(p => p.Value)).Concat(type.Fields.Select(f => f.Default))
            .Any(v => EntityJson.Str(v) == RecordValues.EmployeeDefault);

    /// <summary>SCRUM-1250 (wave 2): whether an action default is <c>"$userId"</c>, so the user id is read once, and only then.</summary>
    public static bool AsksUserId(JsonObject? parameters)
        => (parameters?["defaults"] as JsonObject ?? []).Any(p => EntityJson.Str(p.Value) == RecordValues.UserIdDefault);

    /// <summary>SCRUM-1080: the default <c>"$userFullName"</c> of an action: the full name of who does it (the user name when there is none), read only when a default asks it.</summary>
    public const string UserFullName = "$userFullName";
    public static bool AsksFullName(JsonObject? parameters) => (parameters?["defaults"] as JsonObject ?? []).Any(p => EntityJson.Str(p.Value) == UserFullName);

    /// <summary>A converted default, or null when it does not fit (the definition check reports it).</summary>
    internal static object? Fitting(object? value) => value is EntityJson.NotConvertible ? null : value;

    /// <summary>SCRUM-1264: a model with a workflow starts in its initial status, whatever was posted.</summary>
    private static ActionOutcome? SetInitial(ModelFlow? flow, RecordType type, Dictionary<string, object?> row)
    {
        if (flow is not null) ModelFlows.SetInitial(flow, type, row);
        return null;
    }

    /// <summary>
    /// SCRUM-1264: the start of the new row in the workflow history (from nothing to the initial status). SCRUM-1304 (E1-B2, F22): and the entry into the initial status (its task, a
    /// responsible status's candidates); a Failed entry refuses, which undoes the create.
    /// </summary>
    private static Task<ActionOutcome?> HistoryAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordType type, Dictionary<string, object?> row, string? userName,
        IReadOnlyCollection<string> roles, CancellationToken ct)
        => ModelFlows.StartedAsync(services, db, flow, type, row, new ActionInvocation(new Dictionary<string, string?>(), CultureInfo.CurrentUICulture.Name, roles, userName), ct);

    /// <summary>SCRUM-1264: the status a workflow drives changes only through its transitions (posting the same value back is fine).</summary>
    private static async Task<ActionOutcome?> StatusGuardAsync(IServiceProvider services, RecordType type, IReadOnlyDictionary<string, object?> current, Dictionary<string, object?> changes, CancellationToken ct)
        => ModelFlow.StatusField(type) is { } statusField && await ModelFlows.ForAsync(services, type, ct) is { } flow
           && (changes.TryGetValue(statusField.Name, out var newStatus) && !Equals(newStatus, current.GetValueOrDefault(statusField.Name))
               // SCRUM-1250 (wave 2, P17): and the status row of a flow with rows
               || EntityJson.Str(flow.Rows?["field"]) is { } rowField && changes.TryGetValue(rowField, out var newRow) && !Equals(RecordLookups.Id(newRow), RecordLookups.Id(current.GetValueOrDefault(rowField))))
            ? ActionOutcome.Refused(Msg("The status changes only through the steps of the workflow.", "وضعیت فقط با گام‌های گردش‌کار تغییر می‌کند."))
            : null;

    /// <summary>
    /// SCRUM-1302 (E1-A1, "parent exists and is active"): what is wrong with the value <paramref name="newValue"/> of the lookup <paramref name="field"/>, whose stored value is
    /// <paramref name="oldValue"/> (null on create), when <paramref name="targetRow"/> is the row it points to (null when there is none): a field without <c>requireActive</c>, an empty value
    /// (required's) and an unchanged one (a parent deactivated later is kept) have nothing wrong; a new value needs a row that exists and is active. Pure, so it is tested without a database.
    /// </summary>
    public static TranslatableText? LookupProblem(RecordField field, object? newValue, object? oldValue, IReadOnlyDictionary<string, object?>? targetRow)
    {
        if (!field.RequireActive || newValue is null or "" || RecordWriteAction.Same(newValue, oldValue)) return null;
        if (targetRow is null) return Msg($"The row chosen for '{field.Name}' does not exist.", $"ردیف انتخاب‌شده برای «{field.Name}» وجود ندارد.");
        return targetRow.GetValueOrDefault("is-active") is false ? Msg($"The row chosen for '{field.Name}' is not active.", $"ردیف انتخاب‌شده برای «{field.Name}» فعال نیست.") : null;
    }

    /// <summary>
    /// The <see cref="LookupsExist"/> step: each lookup of <paramref name="row"/> that requires an active row and changed from <paramref name="current"/> (null on create) is read from its target
    /// (<see cref="RecordFields.RowAsync"/>, as the rules' lookups); refused on the form field that carries it, else for the form.
    /// </summary>
    private static async Task<ActionOutcome?> LookupsExistAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters, IReadOnlyDictionary<string, object?> row,
        IReadOnlyDictionary<string, object?>? current, CancellationToken ct)
    {
        var map = parameters?["map"] as JsonObject ?? [];
        foreach (var field in type.Fields.Where(f => f.RequireActive && row.ContainsKey(f.Name)))
        {
            var value = row[field.Name];
            var old = current?.GetValueOrDefault(field.Name);
            if (LookupProblem(field, value, old, null) is null) continue;   // nothing to read: not set, or unchanged
            var target = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(field.Target, ct);
            var targetRow = target is not null && RecordLookups.Id(value) is { } targetId ? await RecordFields.RowAsync(db, target, targetId, ct) : null;
            if (LookupProblem(field, value, old, targetRow) is not { } problem) continue;
            var formField = map.FirstOrDefault(m => EntityJson.Str(m.Value) == field.Name).Key;
            return formField is null ? ActionOutcome.Refused(problem) : ActionOutcome.Refused(formField, problem);
        }
        // SCRUM-1250 (wave 2): a lookup to an entity that must exist; its own message, for the form (as the check it replaces answered)
        foreach (var field in type.Fields.Where(f => f.MustExist is not null && row.ContainsKey(f.Name)))
            if (await EntityLookupProblemAsync(db, field, row[field.Name], current?.GetValueOrDefault(field.Name), ct) is { } missing) return ActionOutcome.Refused(missing);
        return null;
    }

    /// <summary>The select that finds the row of a <c>mustExist</c> lookup: the entity's row with the key <paramref name="id"/> that holds the where values; null when the entity or one of
    /// the named properties is unknown (then nothing is found: fail closed).</summary>
    public static string? EntityLookupSql((string Table, string Key, IReadOnlyDictionary<string, string> Columns)? entity, JsonObject mustExist, int id, List<object?> parameters)
    {
        if (entity is not { } e) return null;
        string Param(object? value) { parameters.Add(value); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }
        var conditions = new List<string> { $"{e.Key} = {Param(id)}" };
        foreach (var (property, value) in mustExist["where"] as JsonObject ?? [])
        {
            if (!e.Columns.TryGetValue(property, out var column) || value is not JsonValue v) return null;
            conditions.Add($"{column} = {Param(v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<decimal>(out var d) ? d : EntityJson.Str(v))}");
        }
        return $"SELECT TOP (1) {e.Key} FROM {e.Table} WHERE {string.Join(" AND ", conditions)};";
    }

    /// <summary>SCRUM-1250 (wave 2): what is wrong with the new value of a <c>mustExist</c> lookup: nothing for an empty or unchanged value; else its message unless the row is found.</summary>
    public static async Task<TranslatableText?> EntityLookupProblemAsync(PEMSDbContext db, RecordField field, object? newValue, object? oldValue, CancellationToken ct)
    {
        if (field.MustExist is not { } mustExist || newValue is null or "" || RecordWriteAction.Same(newValue, oldValue)) return null;
        var message = mustExist["message"] is JsonObject text && EntityJson.Str(text["en"]) is { } en && EntityJson.Str(text["fa"]) is { } fa ? Msg(en, fa) : Msg($"The row chosen for '{field.Name}' does not exist.", $"ردیف انتخاب‌شده برای «{field.Name}» وجود ندارد.");
        if (RecordLookups.Id(newValue) is not { } id || RecordEntityLookups.EntityName(field.Target) is not { } entityName) return message;
        var parameters = new List<object?>();
        if (EntityLookupSql(RecordWhere.EntityKeyTable(entityName), mustExist, id, parameters) is not { } sql) return message;
        return (await RecordDb.RowsAsync(db, sql, parameters, ["id"], ct)).Count == 0 ? message : null;
    }

    /// <summary>
    /// The required fields (of the record type and of the action) that have no value; refused on the form field that carries it, else for the form. A numbered field (filled at insert, SCRUM-35)
    /// and a rollup (the engine's) are not required of the post. <paramref name="onlyMapped"/>: only the fields the row carries (an update checks what it changes).
    /// </summary>
    public static ActionOutcome? CheckRequired(RecordType type, JsonObject? parameters, IReadOnlyDictionary<string, object?> row, bool onlyMapped)
    {
        var map = parameters?["map"] as JsonObject ?? [];
        // a numbered field is filled by the engine at insert (SCRUM-35), so it is not required of the form (SCRUM-1017: this comment once cut the statement off)
        var named = EntityJson.Names(parameters?["required"]).ToHashSet(StringComparer.Ordinal);
        var required = type.Fields.Where(f => f.Required && f.Numbering is null && f.Rollup is null).Select(f => f.Name).Concat(named).Distinct(StringComparer.Ordinal);
        var missing = new List<(string? Field, TranslatableText Text)>();   // SCRUM-1383: every one of them
        foreach (var name in required)
        {
            // SCRUM-1250: an update checks the record's required fields only when it changes them, but a field the action itself names in "required" must be given, sent or not
            if (onlyMapped && !row.ContainsKey(name) && !named.Contains(name)) continue;
            if (row.GetValueOrDefault(name) is not (null or "")) continue;
            var formField = map.FirstOrDefault(m => EntityJson.Str(m.Value) == name).Key;
            missing.Add((formField, formField is null ? Msg($"'{name}' is required.", $"«{name}» الزامی است.") : Msg("This field is required.", "این فیلد الزامی است.")));
        }
        return ActionOutcome.RefusedAll(missing);
    }

    /// <summary>SCRUM-35: works out the computed fields into <paramref name="row"/>; a refusal when one does not fit its field (a definition error, reported on the form).</summary>
    internal static async Task<ActionOutcome?> ComputeAsync(IServiceProvider services, PEMSDbContext db, RecordType type, Dictionary<string, object?> row, string? userName, CancellationToken ct)
    {
        var keys = type.Fields.Select(f => f.Compute is null ? null : f.ComputeSettings).OfType<string>().ToList();
        var settings = keys.Count == 0 ? null : await RecordRules.SettingsAsync(services, db, keys, ct);   // SCRUM-1027: computed fields that read settings
        return RecordComputed.Apply(type, row, userName, DateTime.Today, settings) is { } field
            ? ActionOutcome.Refused(Msg($"The computed value '{field}' could not be worked out.", $"مقدار محاسبه‌ای «{field}» به دست نیامد."))
            : null;
    }

    /// <summary>SCRUM-1007, SCRUM-1383: every broken save rule, each refused on the form field that carries the rule's field when the action maps it.</summary>
    private static async Task<ActionOutcome?> RulesAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters, IReadOnlyDictionary<string, object?> row, int? id, string? userName, CancellationToken ct,
        IReadOnlyDictionary<string, object?>? stored = null)
        => Refusal(parameters, await RecordRules.CheckAsync(services, db, type, row, id, userName, ct, stored, set: EntityJson.Str(parameters?[RecordRules.SetParameter])));

    /// <summary>SCRUM-1007: the refusal of the broken rules, each on the form field that carries the rule's field when the form maps it, else for the form; null for none.</summary>
    public static ActionOutcome? Refusal(JsonObject? parameters, IReadOnlyList<RecordRule> broken)
    {
        var map = parameters?["map"] as JsonObject ?? [];
        return ActionOutcome.RefusedAll(broken.Select(rule => (rule.Field is null ? null : (string?)map.FirstOrDefault(m => EntityJson.Str(m.Value) == rule.Field).Key, RecordRules.MessageOf(rule))));
    }

    /// <summary>SCRUM-1250 (wave 2, P22): the value orders a unique rule compares: the values, and for <c>"symmetric": true</c> over two fields also the two the other way round ((A, B) is (B, A)).</summary>
    public static IReadOnlyList<IReadOnlyList<object?>> UniqueOrders(JsonObject? rule, IReadOnlyList<object?> values)
        => rule?["symmetric"] is JsonValue sy && sy.TryGetValue<bool>(out var pair) && pair && values.Count == 2 ? [values, [values[1], values[0]]] : [values];

    /// <summary>The question "does another row hold these values in these fields" (text compared trimmed and without case), under the rule's where, leaving out the row itself.</summary>
    public static (string Sql, List<object?> Parameters) UniqueSql(RecordType type, IReadOnlyList<string> fields, IReadOnlyList<object?> values, JsonObject? where, int? self, string? userName)
    {
        var parameterValues = new List<object?>();
        var filter = new RecordFilter(type, parameterValues);
        for (var i = 0; i < fields.Count; i++)
        {
            var column = RecordSql.Column(type, fields[i]);
            filter.Add(values[i] switch
            {
                null => $"{column} IS NULL",
                string s => $"LOWER(LTRIM(RTRIM({column}))) = {filter.Param(s.Trim().ToLowerInvariant())}",
                var v => $"{column} = {filter.Param(v)}",
            });
        }
        filter.Fixed(where, userName);
        if (self is { } id) filter.Add($"{RecordSql.Sys(type, "id")} <> {filter.Param(id)}");
        return ($"SELECT CASE WHEN EXISTS (SELECT 1 FROM {RecordSql.Quoted(type.Key)}{filter.Sql}) THEN 1 ELSE 0 END;", parameterValues);
    }

    /// <summary>The unique fields of the record type, its unique rules and the action's: no other row may have the same values (text compared trimmed and without case).</summary>
    internal static async Task<ActionOutcome?> CheckUniqueAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters, IReadOnlyDictionary<string, object?> row,
        int? self, string? userName, CancellationToken ct)
    {
        var map = parameters?["map"] as JsonObject ?? [];
        var rules = type.Fields.Where(f => f.Unique).Select(f => (Fields: (IReadOnlyList<string>)new[] { f.Name }, Rule: (JsonObject?)null)).ToList();
        if (type.UniqueRules is { } typeRules) rules.AddRange(typeRules.Select(u => (EntityJson.Names(u["fields"]), (JsonObject?)u)));   // SCRUM-1233: the record type's rules
        if (parameters?["unique"] is JsonArray unique) rules.AddRange(unique.OfType<JsonObject>().Select(u => (EntityJson.Names(u["fields"]), (JsonObject?)u)));
        var taken = new List<(string? Field, TranslatableText Text)>();   // SCRUM-1383: every one of them
        foreach (var (fields, rule) in rules)
        {
            var values = fields.Select(f => row.GetValueOrDefault(f)).ToList();
            var ignoreEmpty = rule is null || rule["ignoreEmpty"] is JsonValue ie && ie.TryGetValue<bool>(out var skip) && skip;
            if (ignoreEmpty && values.Any(v => v is null or "")) continue;
            var exists = false;
            foreach (var compared in UniqueOrders(rule, values))   // SCRUM-1250 (wave 2, P22): a symmetric rule also asks the pair the other way round
            {
                var (sql, parameterValues) = UniqueSql(type, fields, compared, rule?["where"] as JsonObject, self, userName);
                exists = Convert.ToInt32(await RecordDb.ScalarAsync(db, sql, parameterValues, ct), CultureInfo.InvariantCulture) == 1;
                if (exists) break;
            }
            if (!exists) continue;
            var message = rule?["message"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? Msg("This already exists.", "این مورد از قبل وجود دارد.");
            taken.Add((map.FirstOrDefault(m => fields.Contains(EntityJson.Str(m.Value) ?? "")).Key,
                await RefusalTexts.FillAsync(services, type, message, new Dictionary<string, object?>(StringComparer.Ordinal) { ["values"] = row }, "values", ct)));   // SCRUM-1250 (wave 2): {field}
        }
        return ActionOutcome.RefusedAll(taken);
    }

    /// <summary>
    /// Inserts one row and writes its new id (and the number of a numbered field left empty) back into <paramref name="row"/>. SCRUM-1004: shared by record.create and record.createFrom.
    /// Never refuses (null). SCRUM-1250: with its audit row (<see cref="RecordAudit"/>).
    /// </summary>
    internal static async Task<ActionOutcome?> InsertAsync(PEMSDbContext db, RecordType type, Dictionary<string, object?> row, string? userName, CancellationToken ct,
        IReadOnlyDictionary<string, string>? tokens = null)
    {
        // SCRUM-1250 (P3, P4): a field stored in a side row or in link rows is written after the record's own row, in one transaction with it
        if (RecordSideRows.Any(type, row) && db.Database.CurrentTransaction is null)
            return await RecordTransaction.RunAsync(db, () => InsertAsync(db, type, row, userName, ct, tokens), _ => true, ct);
        // SCRUM-35: a numbered field left empty gets the next number of its pattern inside the insert (one statement, update lock)
        var numbered = type.Fields.FirstOrDefault(f => f.Numbering is not null && row.GetValueOrDefault(f.Name) is null or "");
        foreach (var f in type.Fields.Where(f => f.Rollup is { Measure: "count" or "sum" }))
            row[f.Name] = f.Type == "decimal" ? 0m : 0;   // SCRUM-35: a new record has no children yet
        // SCRUM-1350: two fields may read one column (the text of a status and the flow over it): the column is named once, by the flow's status field, else by the first field
        var status = ModelFlow.StatusField(type)?.Name;
        var writable = row.Where(r => r.Key != "id" && r.Key != numbered?.Name).OrderBy(r => r.Key == status ? 0 : 1).ToList();
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parameters = new List<object?> { PEMS.Application.Common.ActorName.Resolve(userName) };
        // SCRUM-1323 (G-WA): created-by only where the table has it (an adopted table may not)
        var columns = ModelAdoptions.HasSystem(type, "createdBy") ? new List<string> { RecordSql.Sys(type, "createdBy") } : new List<string>();
        var values = columns.Count > 0 ? new List<string> { "@p0" } : new List<string>();
        foreach (var (name, value) in writable)
            foreach (var (column, stored) in ModelAdoptions.WriteColumns(type, name, value))   // SCRUM-1302 (A8): a reference on an adopted table fills two columns
            {
                if (!named.Add(column)) continue;
                parameters.Add(stored);
                columns.Add(column);
                values.Add("@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture));
            }
        if (type.Adopt is { Write: true })   // SCRUM-1302 (A7): the entity's table has none of the engine's defaults: a new row is active (unless the save sets it) and stamped
        {
            // SCRUM-1250 (P2): only the columns the table has
            if (ModelAdoptions.HasSystem(type, "isActive") && !row.ContainsKey(RecordSql.SystemName(type, "isActive"))) { columns.Add(RecordSql.Sys(type, "isActive")); values.Add("1"); }
            if (ModelAdoptions.HasSystem(type, "createdAtUtc"))
            {
                columns.Add(RecordSql.Sys(type, "createdAtUtc"));
                values.Add(ModelAdoptions.Now(type));   // SCRUM-1250: local time, as the entity's own services
            }
        }
        var output = "INSERTED." + RecordSql.Sys(type, "id");
        if (numbered is not null)
        {
            var prefix = tokens is null ? RecordNumbering.Prefix(numbered.Numbering!, DateTime.Now) : RecordNumbering.Prefix(numbered.Numbering!, DateTime.Now, tokens);   // SCRUM-1302 (A9)
            parameters.Add(prefix);
            columns.Add(RecordSql.Column(type, numbered.Name));
            var prefixParam = "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture);
            values.Add(RecordNumbering.NextSql(type, numbered, prefixParam, prefix.Length, RecordNumbering.ScopeWhere(type, numbered, row, parameters)));   // SCRUM-1250: numberingScope, the sequence per document
            output += ", INSERTED." + RecordSql.Column(type, numbered.Name);
        }
        var sql = $"INSERT INTO {RecordSql.Quoted(type.Key)} ({string.Join(", ", columns)}) OUTPUT {output} VALUES ({string.Join(", ", values)});";
        var names = numbered is null ? new[] { "id" } : new[] { "id", numbered.Name };
        var inserted = type.Adopt is not null && ModelAdoptions.TableOf(type.Key) is { Parts: not null } split   // SCRUM-1250 (P1): the base row, then the child row
            ? await RecordAudit.InsertSplitAsync(db, type, split, columns, values, parameters, numbered is null ? null : RecordSql.Column(type, numbered.Name), numbered?.Name, userName, ct)
            : await RecordAudit.InsertAsync(db, type, sql, parameters, names, userName, ct);
        row["id"] = Convert.ToInt32(inserted["id"], CultureInfo.InvariantCulture);
        if (numbered is not null) row[numbered.Name] = inserted[numbered.Name];
        await RecordSideRows.WriteAsync(db, type, (int)row["id"]!, row, userName, ct);   // SCRUM-1250 (P3, P4)
        return null;
    }

    /// <summary>
    /// SCRUM-1379: inserts working rows of the engine (the lines of a staged file) in their order, many in one statement. They are no records of their own, so they have no number and no audit row
    /// (SCRUM-1250); every row names the same fields.
    /// </summary>
    internal static async Task InsertWorkRowsAsync(PEMSDbContext db, RecordType type, IReadOnlyList<Dictionary<string, object?>> rows, string? userName, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        var names = rows[0].Keys.ToList();
        var columns = string.Join(", ", names.Select(n => RecordSql.Column(type, n)).Prepend(RecordSql.Sys(type, "createdBy")));
        foreach (var part in rows.Chunk(2000 / names.Count))   // SQL Server takes at most 2100 parameters
        {
            var parameters = new List<object?> { PEMS.Application.Common.ActorName.Resolve(userName) };
            var values = part.Select(row => "(" + string.Join(", ", names.Select(n =>
            {
                parameters.Add(row[n]);
                return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture);
            }).Prepend("@p0")) + ")").ToList();
            await RecordDb.ExecuteAsync(db, $"INSERT INTO {RecordSql.Quoted(type.Key)} ({columns}) VALUES {string.Join(", ", values)};", parameters, ct);
        }
    }

    /// <summary>
    /// SCRUM-1302 (E1-A6 part b, A9): the number of a model's numbered field left empty. An active admin numbering scheme for the model key (<see cref="PEMS.Application.Interfaces.INumberingService.ResolveNumberAsync"/>,
    /// which answers empty when there is none) gives it; otherwise the pattern's lookup tokens are read (the field of the row each lookup points to) for the insert's prefix. A token
    /// whose value is empty refuses the save on its lookup field.
    /// </summary>
    public static async Task<(ActionOutcome? Refusal, IReadOnlyDictionary<string, string>? Tokens)> NumberingAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters,
        Dictionary<string, object?> row, CancellationToken ct, string? userName = null)
    {
        if (type.Fields.FirstOrDefault(f => f.Numbering is not null && row.GetValueOrDefault(f.Name) is null or "") is not { } found) return (null, null);
        var numbered = found.NumberingCases is null ? found : found with { Numbering = found.NumberingOf(row) };   // SCRUM-1130
        if (services.GetService<PEMS.Application.Interfaces.INumberingService>() is { } schemes && await schemes.ResolveNumberAsync(type.Key, null) is { Length: > 0 } number)
        {
            row[numbered.Name] = number;
            return (null, null);
        }
        if (RecordNumbers.IsComposed(numbered.Numbering))   // SCRUM-1250 (wave 2, P11): a composed pattern (platform counter, tails, codes) is worked out whole, before the insert
        {
            var (composed, refusal) = await RecordNumbers.ComposeAsync(services, db, type, row, numbered.Numbering!, null, ct, userName, numbered.Name);
            if (refusal is not null || composed is null) return (ActionOutcome.Refused(refusal ?? Msg("The number is not set up.", "شماره‌گذاری درست تنظیم نشده است.")), null);
            row[numbered.Name] = composed;
            return (null, null);
        }
        var paths = RecordNumbering.Tokens(numbered.Numbering);
        if (paths.Count == 0) return (null, null);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            var parts = path.Split('.');
            var lookup = type.Field(parts[0]);
            string value;
            if (parts[1] == RecordNumbering.IdToken && lookup?.Type == "lookup")   // SCRUM-1250 (E10): the id of the looked-up row is the lookup's own value (a model or a platform entity)
                value = RecordLookups.Id(row.GetValueOrDefault(parts[0])) is { } ownId ? ownId.ToString(CultureInfo.InvariantCulture) : "";
            else
            {
                var target = lookup?.Target is { } targetKey ? await services.GetRequiredService<RecordTypeRegistry>().GetAsync(targetKey, ct) : null;
                var targetRow = target is not null && RecordLookups.Id(row.GetValueOrDefault(parts[0])) is { } id && RecordFields.Of(target, parts[1]) is not null ? await RecordFields.RowAsync(db, target, id, ct) : null;
                value = targetRow?.GetValueOrDefault(parts[1]) is { } v ? EntityJson.Show(v).Trim() : "";
            }
            if (value.Length == 0)
            {
                var text = Msg($"The number needs a value of '{path}', which is empty.", $"شماره به مقدارِ «{path}» نیاز دارد که خالی است.");
                var formField = (parameters?["map"] as JsonObject ?? []).FirstOrDefault(m => EntityJson.Str(m.Value) == parts[0]).Key;
                return (formField is null ? ActionOutcome.Refused(text) : ActionOutcome.Refused(formField, text), null);
            }
            values[path] = value;
        }
        return (null, values);
    }

    /// <summary>SCRUM-1302 (A7): the refusal of any write to a model that adopts a dbo table read only (<c>adopt.write</c> false); null for every other type.</summary>
    public static ActionOutcome? ReadOnly(RecordType type)
        => type.Adopt is { Write: false } ? ActionOutcome.Refused(Msg("These records are read only here.", "این رکوردها در اینجا فقط‌خواندنی هستند.")) : null;

    /// <summary>SCRUM-1302 (A13): the bytes of a row version sent as hex text; null when it is not one.</summary>
    public static byte[]? Version(string? hex)
    {
        if (string.IsNullOrEmpty(hex)) return null;
        if (hex.Length % 2 == 0) { try { return Convert.FromHexString(hex); } catch (FormatException) { } }
        try { return Convert.FromBase64String(hex); }   // SCRUM-1250 (Tasks): a version a page shows as base64 text
        catch (FormatException) { return null; }
    }

    /// <summary>
    /// SCRUM-1302 (A13, E2 IB7): cleans the rich-text fields <paramref name="row"/> carries (<see cref="RecordHtml.Clean(PEMS.Application.Interfaces.IRichTextSanitizerService, IEnumerable{string}, IDictionary{string, object?})"/>),
    /// so the stored HTML is safe and an empty editor is empty for required. Never refuses (null).
    /// </summary>
    private static ActionOutcome? CleanHtml(IServiceProvider services, RecordType type, Dictionary<string, object?> row)
    {
        RecordHtml.Clean(services.GetRequiredService<PEMS.Application.Interfaces.IRichTextSanitizerService>(), type.Fields.Where(f => RecordHtml.IsHtml(f.Format)).Select(f => f.Name), row);
        FieldNormalize.Sanitize(services.GetRequiredService<PEMS.Application.Interfaces.IRichTextSanitizerService>(), type, row);   // SCRUM-1250 (wave 2, P16)
        return null;
    }

    /// <summary>
    /// SCRUM-1302 (A13, E2 IB3): each rank field of <paramref name="row"/> left empty on create, or (<paramref name="current"/>: the stored row on update) left as it was while a scope field
    /// changed, gets the rank after the last row of its scope (<see cref="RecordRanks.Place"/> over the scope's rows, inactive ones included). Never refuses (null).
    /// </summary>
    private static async Task<ActionOutcome?> PlaceAsync(PEMSDbContext db, RecordType type, Dictionary<string, object?> row, IReadOnlyDictionary<string, object?>? current, CancellationToken ct)
    {
        foreach (var field in type.Fields.Where(f => f.Rank is not null))
        {
            var spec = field.Rank!;
            var posted = row.GetValueOrDefault(field.Name) is not (null or "");
            if (current is null ? posted : !RecordWriteAction.Same(row.GetValueOrDefault(field.Name), current.GetValueOrDefault(field.Name))
                || !spec.Scope.Any(s => !RecordWriteAction.Same(row.GetValueOrDefault(s), current.GetValueOrDefault(s)))) continue;
            var scope = RecordRanks.ScopeOf(spec, row);
            var parameters = new List<object?>();
            var where = spec.Scope.Select(s =>
            {
                if (row.GetValueOrDefault(s) is null or "") return RecordSql.Column(type, s) + " IS NULL";
                parameters.Add(row[s]);
                return $"{RecordSql.Column(type, s)} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}";
            }).ToList();
            var id = RecordSql.Sys(type, "id");
            var rows = await RecordDb.RowsAsync(db, $"SELECT {id}, {RecordSql.Column(type, field.Name)} FROM {RecordSql.Quoted(type.Key)}{(where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where))};",
                parameters, ["id", "rank"], ct);
            var ranked = rows.Select(r => new RankedRow(Convert.ToInt32(r["id"], CultureInfo.InvariantCulture), r["rank"] is null ? 0m : Convert.ToDecimal(r["rank"], CultureInfo.InvariantCulture), true, scope)).ToList();
            row[field.Name] = RecordRanks.Place(ranked, scope);
        }
        return null;
    }

    private static async Task<int> UpdateRowAsync(PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> changes, string? userName, CancellationToken ct, byte[]? version = null)
    {
        // SCRUM-1250 (P3, P4): the record's own row, then its side rows and link rows, in one transaction
        if (!RecordSideRows.Any(type, changes)) return await UpdateOwnRowAsync(db, type, id, changes, userName, ct, version);
        return await RecordTransaction.RunAsync(db, async () =>
        {
            var met = await UpdateOwnRowAsync(db, type, id, changes.Where(c => !type.Adopt!.IsSide(c.Key)).ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal), userName, ct, version);
            if (met > 0) await RecordSideRows.WriteAsync(db, type, id, changes, userName, ct);
            return met;
        }, _ => true, ct);
    }

    private static Task<int> UpdateOwnRowAsync(PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> changes, string? userName, CancellationToken ct, byte[]? version = null)
    {
        var parameters = new List<object?> { PEMS.Application.Common.ActorName.Resolve(userName), id };
        var sets = new List<string>();   // SCRUM-1323 (G-WA): the change stamp, only the columns the table has
        if (ModelAdoptions.HasSystem(type, "updatedAtUtc")) sets.Add(RecordSql.Sys(type, "updatedAtUtc") + " = " + ModelAdoptions.Now(type));   // SCRUM-1250: local time on an adopted table
        if (ModelAdoptions.HasSystem(type, "updatedBy")) sets.Add(RecordSql.Sys(type, "updatedBy") + " = @p0");
        foreach (var (name, value) in changes.Where(c => c.Key != "id"))
            foreach (var (column, stored) in ModelAdoptions.WriteColumns(type, name, value))   // SCRUM-1302 (A8): a reference on an adopted table fills two columns
            {
                parameters.Add(stored);
                sets.Add($"{column} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}");
            }
        var still = "";
        if (version is not null && ModelViews.VersionColumnOf(type) is { } versionColumn)   // SCRUM-1302 (A13): the model's [row-version], a record type's [RowVersion]; SCRUM-1311: an adopted table's mapped one
        {
            parameters.Add(version);
            still = $" AND {versionColumn} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}";
        }
        if (sets.Count == 0)   // SCRUM-1323 (G-WA): nothing to write on a table without stamp columns: the row (at the expected version) is only counted, as the update would have counted it
            return CountAsync(db, $"SELECT COUNT(*) FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = @p1{still};", parameters, ct);
        return RecordAudit.UpdateAsync(db, type, string.Join(", ", sets), $"{RecordSql.Sys(type, "id")} = @p1{still}", parameters, changes, userName, ct);   // SCRUM-1250: with its audit row
    }

    private static async Task<int> CountAsync(PEMSDbContext db, string sql, IReadOnlyList<object?> parameters, CancellationToken ct)
        => Convert.ToInt32(await RecordDb.ScalarAsync(db, sql, parameters, ct), CultureInfo.InvariantCulture);

    /// <summary>SCRUM-35: the rollups of the parents of <paramref name="rows"/>. Never refuses (null).</summary>
    internal static async Task<ActionOutcome?> RollupsAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, string? userName, CancellationToken ct)
    {
        await RecordRollups.RefreshAsync(services, db, type, rows, userName, ct);
        return null;
    }
}
