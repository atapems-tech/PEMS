using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The record write pipeline in one place.</summary>
public static partial class RecordWrites
{
    public const string Defaults = "defaults", InitialStatus = "initial-status", Compute = "compute", Required = "required", Gate = "gate", Rules = "rules",
        Unique = "unique",
        Insert = "insert", History = "history", Rollups = "rollups", StatusGuard = "status-guard", RequiredChangedOnly = "required-changed-only",
            Update = "update",
        LookupsExist = "lookups-exist", Html = "html", Rank = "rank", Numbering = "numbering", Next = "next", Codec = "codec", Index = "index",
            Scheme = "number-scheme";

    /// <summary>The steps of a create, in the engine's order; <see cref="History"/> (the start in the workflow history) only for a model with a
    /// workflow.</summary>
    public static IReadOnlyList<string> CreateSteps(RecordModel type, bool hasFlow)
    {
        string[] start = hasFlow ? [History] : [];
        return [Defaults, .. Formats(type, Scheme), .. Formats(type, Next), InitialStatus, .. Formats(type, Html), .. Formats(type, Codec),
            Compute, Required, Gate, .. Integrity(type), Rules, Unique, .. Formats(type, Rank), .. Formats(type, Numbering),
            Insert, .. start, Rollups, .. Formats(type, Index)];
    }

    /// <summary>The steps of an update, in the engine's order: required is checked for the changed fields only, and so are the lookups that require an active
    /// row.</summary>
    public static IReadOnlyList<string> UpdateSteps(RecordModel type) => [StatusGuard, .. Formats(type, Html), .. Formats(type, Codec),
            RequiredChangedOnly, .. Integrity(type), Compute, Rules, Unique, .. Formats(type, Rank), Update, Rollups, .. Formats(type, Index)];

    private static string[] Formats(RecordModel type, string step) => step switch
    {
        // or a field cleaned on every write
        Html when type.Fields.Any(f => RecordHtml.IsHtml(f.Format) || f.Sanitize is not null) => [Html],
        Next when type.Fields.Any(f => f.NextScope is not null) => [Next],   // the next order number of a scope
        Codec when type.Fields.Any(f => f.Codec is not null) => [Codec],   // the stored form of an edited text
        Rank when type.Fields.Any(f => f.Rank is not null) => [Rank],
        Index when type.Index is not null => [Index],   // the knowledge-base entry of the written row, last (the row is written and its rollups are done)
        Scheme when RecordNumberScheme.Any(type) => [Scheme],   // the number of an admin scheme of a named document type, before required
        Numbering when type.Fields.Any(f => f.Numbering is not null) => [Numbering],   // an admin scheme, else the pattern's lookup tokens
        _ => [],
    };

    private static string[] Integrity(RecordModel type) => type.Fields.Any(f => f.RequireActive || f.MustExist is not null) ? [LookupsExist] : [];

    /// <summary>The steps after a workflow moved a record's status: the computed fields and the rollups follow; no save rule is checked (a move never ran
    /// them).</summary>
    public static readonly IReadOnlyList<string> AfterStatusMoveSteps = [Compute, Rollups];

    /// <summary>Creates one row (<paramref name="row"/>: the posted values; on success it also holds the new <c>id</c> and the number of a numbered field) with
    /// every step of <see cref="CreateSteps"/>. A model with a workflow starts in its initial status and writes the row and its start in the history in one
    /// transaction (the caller's, else its own).</summary>
    public static async Task<ActionOutcome?> CreateAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, Dictionary<string, object?> row,
        string? userName, IReadOnlyCollection<string> roles,
        Func<ActionOutcome?>? gate, CancellationToken ct, JsonObject? parameters = null)
    {
        var flow = await ModelFlows.ForAsync(services, type, ct);
        Task<ActionOutcome?> Create() => CreateRowAsync(services, db, type, row, userName, roles, gate, flow, parameters, rollups: true, ct);
        return await RecordTransaction.RunAsync(db, Create, refused => refused is null, ct);   // the row, its start in the history and its rollups together
    }

    /// <summary>The steps of <see cref="CreateSteps"/> for one row, in a transaction the caller holds when the type has a workflow
    /// (<paramref name="flow"/>).</summary>
    internal static async Task<ActionOutcome?> CreateRowAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, Dictionary<string, object?> row,
        string? userName, IReadOnlyCollection<string> roles,
        Func<ActionOutcome?>? gate, ModelFlow? flow, JsonObject? parameters, bool rollups, CancellationToken ct)
    {
        if (ReadOnly(type) is { } readOnly) return readOnly;
        IReadOnlyDictionary<string, string>? tokens = null;
        ActionOutcome? broken = null;   // what the save rules refuse, told with what the unique rules refuse
        foreach (var step in CreateSteps(type, flow is not null))
        {
            if (step == Numbering)
            {
                var (numberRefusal, tokenValues) = await NumberingAsync(services, db, type, parameters, row, ct, userName);
                if (numberRefusal is not null) return numberRefusal;
                tokens = tokenValues;
                continue;
            }
            if (step == Rules) broken = await RulesAsync(services, db, type, parameters, row, null, userName, ct);
            var refused = step switch
            {
                Defaults => await ApplyDefaultsAsync(db, type, parameters, row, userName, ct),
                InitialStatus => await SetInitialAsync(services, db, flow, type, row, userName, ct),
                Compute => await ComputeAsync(services, db, type, row, userName, ct),
                Required => CheckRequired(type, parameters, row, onlyMapped: false),
                Html => CleanHtml(services, type, row),
                Next => await FieldNormalize.PlaceNextAsync(db, type, row, ct),
                Codec => FieldCodecs.Encode(services, type, parameters, row),
                Rank => await PlaceAsync(db, type, row, null, ct),
                Scheme => await RecordNumberScheme.ApplyAsync(services, type, row,
                    (field, number) => RecordNumbers.TakenAsync(db, type, field, number, null, userName, ct)),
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

    private static async Task<ActionOutcome?> LinkedAsync(RecordModel type, IReadOnlyDictionary<string, object?> written, Func<Task<ActionOutcome?>> write)
    {
        try { return await write(); }
        catch (Microsoft.Data.SqlClient.SqlException e) when (e.Number == 547 && RecordSideRows.Any(type, written))
        {
            return ActionOutcome.Refused(EngineText("record.linkedRowDoesNotExist"));
        }
    }

    /// <summary>The <see cref="Index"/> step: the knowledge-base entry of the written row (best effort, never a refusal).</summary>
    private static ActionOutcome? Indexed(IServiceProvider services, PEMSDbContext db, RecordModel type, IReadOnlyDictionary<string, object?> row)
    {
        RecordIndex.Apply(services, db, type, row);   // queued, never awaited: a background service makes the entry after the commit
        return null;
    }

    /// <summary>Changes the row <paramref name="id"/> (<paramref name="current"/>: its stored values; <paramref name="changes"/>: the fields the write sets,
    /// the computed fields are added) with every step of <see cref="UpdateSteps"/>.</summary>
    public static async Task<ActionOutcome?> UpdateAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, int id,
        IReadOnlyDictionary<string, object?> current, Dictionary<string, object?> changes,
        string? userName, CancellationToken ct, JsonObject? parameters = null, string? expectedVersion = null)
    {
        if (ReadOnly(type) is { } readOnly) return readOnly;
        var merged = new Dictionary<string, object?>(current, StringComparer.Ordinal);
        ActionOutcome? broken = null;   // as in a create
        foreach (var step in UpdateSteps(type))
        {
            if (step == Rules) broken = await RulesAsync(services, db, type, parameters, merged, id, userName, ct, current);
            var refused = step switch
            {
                StatusGuard => await StatusGuardAsync(services, type, current, changes, ct) ?? await ValueStaysAsync(services, db, type, id, parameters, current, changes, ct),
                RequiredChangedOnly => CheckRequired(type, parameters, changes, onlyMapped: true),
                LookupsExist => await LookupsExistAsync(services, db, type, parameters, changes, current, ct),
                Html => CleanHtml(services, type, changes),
                Codec => FieldCodecs.Encode(services, type, parameters, changes),
                Rank => await PlaceAsync(db, type, merged, current, ct),
                Compute => await ComputeAsync(services, db, type, merged, userName, ct),   // the computed fields follow the changed values
                Rules => null,
                Unique => ActionOutcome.Both(broken, await CheckUniqueAsync(services, db, type, parameters, merged, id, userName, ct, current)),
                Update => await WriteChangesAsync(db, type, id, current, changes, userName, parameters, expectedVersion, ct),
                Rollups => await RollupsAsync(services, db, type, [current, merged], userName, ct),   // the parent before and after
                Index => Indexed(services, db, type, new Dictionary<string, object?>(merged, StringComparer.Ordinal) { ["id"] = id }),
                _ => throw new InvalidOperationException(step),
            };
            if (refused is not null) return refused;
            if (step == RequiredChangedOnly) foreach (var (k, v) in changes) merged[k] = v;
            if (step == Compute) foreach (var f in type.Fields.Where(f => f.Compute is not null)) changes[f.Name] = merged[f.Name];
            if (step == Rank) foreach (var f in type.Fields.Where(f => f.Rank is not null && !Same(merged, current, f.Name))) changes[f.Name] = merged[f.Name];
        }
        return null;
    }

    // the rows of other models keep the value of a value list, not its id: a value in use keeps its text
    private static async Task<ActionOutcome?> ValueStaysAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, int id, JsonObject? parameters,
        IReadOnlyDictionary<string, object?> current, Dictionary<string, object?> changes, CancellationToken ct)
        => type.OptionValue is { } value && changes.ContainsKey(value) && !Same(changes, current, value)
            && await RecordCascade.ValueKeptAsync(services, db, type, id, ct) ? Refusal(parameters, value, RefusalTexts.ValueInUse) : null;

    private static bool Same(IReadOnlyDictionary<string, object?> one, IReadOnlyDictionary<string, object?> other, string field)
        => RecordWriteAction.Same(one.GetValueOrDefault(field), other.GetValueOrDefault(field));

    private static async Task<ActionOutcome?> WriteChangesAsync(PEMSDbContext db, RecordModel type, int id, IReadOnlyDictionary<string, object?> current,
        Dictionary<string, object?> changes, string? userName,
        JsonObject? parameters, string? expectedVersion, CancellationToken ct)
    {
        // with an expected row version (hex text, as the board sends it) the row is written only while it still has that version
        var version = expectedVersion is null ? null : Version(expectedVersion);
        KeepSameLinks(type, id, current, changes);
        // the action's own refusal text
        var stale = (parameters?["stale"] as JsonObject)?.Deserialize<TranslatableText>(PemsJson.Options) ?? RefusalTexts.Stale;
        // no version column, nothing to check against
        if (expectedVersion is not null && (version is null || ModelViews.VersionColumnOf(type) is null)) return ActionOutcome.Refused(stale);
        var written = 0;
        var unlinked = await LinkedAsync(type, changes,
            async () => { written = await UpdateRowAsync(db, type, id, changes, userName, ct, version); return null; });
        if (unlinked is not null || written != 0) return unlinked;
        return expectedVersion is null ? type.NotFound() : ActionOutcome.Refused(stale);
    }

    private static void KeepSameLinks(RecordModel type, int id, IReadOnlyDictionary<string, object?> current, Dictionary<string, object?> changes)
    {
        foreach (var (slug, links) in type.Adopt?.Links ?? new Dictionary<string, AdoptedLinks>())
        {
            if (links.Text is not null || changes.Count <= 1 || !changes.TryGetValue(slug, out var listed)) continue;
            var asked = links.Ids(RecordValues.Shown(listed), id);
            var held = links.Ids(RecordValues.Shown(current.GetValueOrDefault(slug)), id);
            if (asked.SequenceEqual(held)) changes.Remove(slug);
        }
    }

    /// <summary>The steps of <see cref="AfterStatusMoveSteps"/> after a workflow wrote a record's new status (<paramref name="before"/> and
    /// <paramref name="after"/>: the row before and after the move). Null when done, else the refusal of a computed value that does not fit.</summary>
    public static async Task<ActionOutcome?> AfterStatusMoveAsync(IServiceProvider services, PEMSDbContext db, RecordModel type,
        IReadOnlyDictionary<string, object?> before, Dictionary<string, object?> after,
        string? userName, CancellationToken ct)
    {
        foreach (var step in AfterStatusMoveSteps)
        {
            ActionOutcome? refused = null;
            if (step == Compute && type.Fields.Any(f => f.Compute is not null))
            {
                var held = new Dictionary<string, object?>(after, StringComparer.Ordinal);
                refused = await ComputeAsync(services, db, type, after, userName, ct);
                var changed = type.Fields.Where(f => f.Compute is not null && !Same(held, after, f.Name))
                    .ToDictionary(f => f.Name, f => after.GetValueOrDefault(f.Name), StringComparer.Ordinal);
                var id = Convert.ToInt32(after.GetValueOrDefault("id"), CultureInfo.InvariantCulture);
                if (refused is null && changed.Count > 0 && id > 0) await UpdateRowAsync(db, type, id, changed, userName, ct);
            }
            else if (step == Rollups) refused = await RollupsAsync(services, db, type, [before, after], userName, ct);
            if (refused is not null) return refused;
        }
        return null;
    }

    /// <summary>The defaults for what the post left empty: the action's own (<c>defaults</c>), then, for a new row only, each field's.</summary>
    public static ActionOutcome? ApplyDefaults(RecordModel type, JsonObject? parameters, Dictionary<string, object?> row, string? userName,
        int? employee = null, int? userId = null, string? fullName = null, IReadOnlyDictionary<string, object?>? stored = null)
    {
        bool Empty(string name) => row.GetValueOrDefault(name) is null or "";
        foreach (var (name, v) in DefaultsOf(parameters).Where(d => Empty(d.Key)))
        {
            if (FieldDefault(Str(v)) is { } others) row[name] = others.Select(o => row.TryGetValue(o, out var given) ? given : stored?.GetValueOrDefault(o)).FirstOrDefault(x => x is not (null or ""));
            else if (Str(v) == UserFullName) row[name] = fullName;
            else row[name] = Fitting(RecordValues.Default(RecordFields.Of(type, name)!, v, userName, employee, userId));
        }
        if (stored is not null) return null;
        foreach (var f in type.Fields.Where(f => f.Default is not null && !ModelAdoptions.Waits(type, f.Name) && Empty(f.Name)))
            row[f.Name] = Fitting(RecordValues.Default(f, f.Default, userName, employee));
        return null;
    }

    /// <summary><see cref="ApplyDefaults"/> with what its tokens stand for; <paramref name="row"/> is the new row, or the changes of the
    /// <paramref name="stored"/> one.</summary>
    internal static async Task<ActionOutcome?> ApplyDefaultsAsync(PEMSDbContext db, RecordModel type, JsonObject? parameters, Dictionary<string, object?> row,
        string? userName, CancellationToken ct, IReadOnlyDictionary<string, object?>? stored = null)
    {
        var employee = AsksEmployee(type, parameters) ? await ModelFlowActors.EmployeeOfAsync(db, userName, ct) : null;
        var userId = Asks(DefaultsOf(parameters), RecordValues.UserIdDefault) && !string.IsNullOrEmpty(userName)
            ? await db.Users.Where(u => u.UserName == userName).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct)
            : null;
        var fullName = Asks(DefaultsOf(parameters), UserFullName) ? (await FlowUser.WithNameAsync(db, FlowUser.Of(userName, []), ct)).FullName ?? userName
            : null;
        return ApplyDefaults(type, parameters, row, userName, employee, userId, fullName, stored);
    }

    private static JsonObject DefaultsOf(JsonObject? parameters) => parameters?["defaults"] as JsonObject ?? [];

    /// <summary>Whether one of the defaults is this token, so what it stands for is read once, and only then.</summary>
    private static bool Asks(JsonObject? defaults, string token) => (defaults ?? []).Any(d => Str(d.Value) == token);

    /// <summary>The field names of an action default <c>"$field:a|b"</c> (the value of another field of the new row: the first that is not empty, in the order
    /// of the action's defaults); null for any other default.</summary>
    public static string[]? FieldDefault(string? value)
        => value is { Length: > 7 } && value.StartsWith("$field:", StringComparison.Ordinal)
            ? value[7..].Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : null;

    /// <summary>Whether a default of the create (the action's, the model's or a field's) is <c>"$employee"</c>, so the employee of the user is read once, and
    /// only then.</summary>
    public static bool AsksEmployee(RecordModel type, JsonObject? parameters)
        => Asks(DefaultsOf(parameters), RecordValues.EmployeeDefault)
            || type.Fields.Any(f => Str(f.Default) == RecordValues.EmployeeDefault);

    /// <summary>The default <c>"$userFullName"</c> of an action: the full name of who does it (the user name when there is none), read only when a default asks
    /// it.</summary>
    public const string UserFullName = "$userFullName";

    /// <summary>A converted default, or null when it does not fit (the definition check reports it).</summary>
    internal static object? Fitting(object? value) => value is EntityJson.NotConvertible ? null : value;

    private static async Task<ActionOutcome?> SetInitialAsync(IServiceProvider services, PEMSDbContext db, ModelFlow? flow, RecordModel type,
        Dictionary<string, object?> row, string? userName, CancellationToken ct)
    {
        if (flow is null) return null;
        ModelFlows.SetInitial(flow, type, row);
        return flow.Rows is null ? null : await ModelFlowRows.SetInitialAsync(services, db, flow, type, row, userName, ct);
    }

    private static Task<ActionOutcome?> HistoryAsync(IServiceProvider services, PEMSDbContext db, ModelFlow flow, RecordModel type,
        Dictionary<string, object?> row, string? userName,
        IReadOnlyCollection<string> roles, CancellationToken ct)
        => ModelFlows.StartedAsync(services, db, flow, type, row,
            new ActionInvocation(new Dictionary<string, string?>(), CultureInfo.CurrentUICulture.Name, roles, userName), ct);
}
