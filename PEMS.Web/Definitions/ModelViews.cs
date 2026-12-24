using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1293 (IB1a of SCRUM-1250, E2-B, spec reports/e2-slice-specs-2026-12-11.md IB1 and ruling 2): the board and the calendar on models, the pure parts. The existing data-view component (kanban,
// calendar, timeline) shows them unchanged; what a model needs is a server-side source and two movers:
// - the model-view provider (IB1b) adds to each row of the model's grid source the statuses the card may be dropped on (allowed), its flags (conflict) and its row version;
// - workflow.move (IB1b) takes the single transition from the row's status to the column it was dropped on, through ModelFlows.MoveAsync;
// - view.move (IB1c) moves fields: a calendar day (the time of day and the duration kept), a timeline span, a lane; its checks run in the order of the maintenance scheduler (MoveSteps).
// Everything here is pure, or (GateAsync) asks only the definition access, so it is tested without a database. Nothing is registered here.
// Reused: ModelFlow (Current, Leaving, Status titles), RecordAccess.CanWriteAsync and ModelRecords.Permission (the gate of ModelFlows.CheckAsync, split as the inbox of E1 C3 splits it), the
// expression engine with SlugWorkflowShape.ConditionRoots (the condition of a transition), and the conflict rule of the old maintenance calendar.

/// <summary>The outcome of a day or span move: the new start and end, or the refusal.</summary>
public sealed record ViewMove(DateTime? Start, DateTime? End, TranslatableText? Refusal)
{
    public static ViewMove Refused(TranslatableText refusal) => new(null, null, refusal);
}

/// <summary>The rows a view loads: those whose start is before <see cref="To"/> and whose end is after <see cref="From"/> (the window of the maintenance calendar).</summary>
public sealed record ViewWindow(DateTime From, DateTime To)
{
    /// <summary>The window of the maintenance calendar when a view names none: today − 90 days to today + 365 days (WorkOrderPagesOperations).</summary>
    public const string DefaultFrom = "-90d";
    public const string DefaultTo = "+365d";

    /// <summary>
    /// The window from its two ends, each a day offset from today (<c>-90d</c>, <c>0d</c>, <c>+365d</c>) or a date (<c>2026-01-01</c>); a missing end takes the default. Null when an end does not read or
    /// the window ends before it starts.
    /// </summary>
    public static ViewWindow? Parse(string? from, string? to, DateTime today)
    {
        if (End(from ?? DefaultFrom, today) is not { } start || End(to ?? DefaultTo, today) is not { } end || end < start) return null;
        return new ViewWindow(start, end);
    }

    private static DateTime? End(string text, DateTime today)
    {
        text = text.Trim();
        if (text.Length >= 2 && text[^1] == 'd' && int.TryParse(text[..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var days) && Math.Abs(days) <= 36500)
            return today.Date.AddDays(days);
        return DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }

    /// <summary>Whether a row with this start and end is loaded: both set, the start before the window's end and the end after its start.</summary>
    public bool Holds(DateTime? start, DateTime? end) => start is { } s && end is { } e && s < To && e > From;
}

/// <summary>
/// The conflict flag of a view: <c>{ "overlap": "assigned-employee", "start": "planned-start", "end": "planned-finish", "except": { "status": ["cancelled", "rejected"] } }</c>. Two rows with the same
/// <see cref="Overlap"/> value whose start–end windows overlap are both in conflict; an <see cref="Except"/> row neither gets nor causes a conflict.
/// </summary>
public sealed record ConflictRule(string Overlap, string Start, string End, IReadOnlyDictionary<string, IReadOnlySet<string>> Except)
{
    /// <summary>The rule from its JSON; null when <c>overlap</c>, <c>start</c> or <c>end</c> is missing, or <c>except</c> is not an object of value lists.</summary>
    public static ConflictRule? Parse(JsonObject? json)
    {
        if (json is null || KindChecks.Str(json["overlap"]) is not { Length: > 0 } overlap || KindChecks.Str(json["start"]) is not { Length: > 0 } start
            || KindChecks.Str(json["end"]) is not { Length: > 0 } end) return null;
        var except = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        switch (json["except"])
        {
            case null: break;
            case JsonObject o:
                foreach (var (field, values) in o)
                {
                    if (values is not JsonArray list) return null;
                    except[field] = list.Select(KindChecks.Str).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
                }
                break;
            default: return null;
        }
        return new ConflictRule(overlap, start, end, except);
    }

    /// <summary>Whether the row is one of the excepted (for example cancelled or rejected).</summary>
    public bool Excepts(IReadOnlyDictionary<string, object?> row)
        => Except.Any(e => Convert.ToString(row.GetValueOrDefault(e.Key), CultureInfo.InvariantCulture) is { } value && e.Value.Contains(value));
}

/// <summary>SCRUM-1293: the pure parts of the model views (see the file comment).</summary>
public static class ModelViews
{
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    /// <summary>A drop on a column no single transition leads to (the text of the task board).</summary>
    public static readonly TranslatableText NotAllowed = Msg("Only allowed transitions are accepted.", "فقط گذارهای مجاز پذیرفته می‌شود.");

    /// <summary>A drop on a status that more than one transition leads to: the user takes the step from the record, where each transition is its own button.</summary>
    public static readonly TranslatableText Ambiguous = Msg("More than one step leads to this status; take the step from the record.", "بیش از یک گام به این وضعیت می‌رسد؛ گام را از خود رکورد بردارید.");

    public static readonly TranslatableText NoSpan = Msg("The record has no start or end to move.", "رکورد شروع یا پایانی برای جابه‌جایی ندارد.");
    public static readonly TranslatableText EndNotAfterStart = Msg("The end must be after the start.", "پایان باید بعد از شروع باشد.");

    // ---- the board

    /// <summary>
    /// The single transition a drop on <paramref name="to"/> takes from the row's status (<paramref name="stored"/>; none is the initial status): among the transitions that can leave it
    /// (<see cref="ModelFlow.Leaving(string?)"/>), the one that reaches <paramref name="to"/>. None or several is refused. The user's right to take it is checked by <see cref="ModelFlows.MoveAsync"/>.
    /// </summary>
    public static (FlowTransition? Transition, TranslatableText? Refusal) Pick(ModelFlow flow, object? stored, string? to)
    {
        if (string.IsNullOrWhiteSpace(to)) return (null, NotAllowed);
        var leading = flow.Leaving(flow.Current(stored)).Where(t => string.Equals(t.To, to, StringComparison.Ordinal)).Take(2).ToList();
        return leading.Count switch
        {
            1 => (leading[0], null),
            0 => (null, NotAllowed),
            _ => (null, Ambiguous),
        };
    }

    /// <summary>
    /// The transitions the user may take on any row, decided once per transition, never per row: one of its roles (when it names roles), then the permission <c>m.x.{transition}</c> through the
    /// definition access (the first two checks of <see cref="ModelFlows.CheckAsync"/>). Retired transitions are skipped. Empty for a record type, which keeps RecordWorkflow.
    /// </summary>
    public static async Task<IReadOnlySet<string>> GateAsync(IServiceProvider services, RecordType type, ModelFlow flow, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var open = new HashSet<string>(StringComparer.Ordinal);
        if (!type.IsModel || !RecordSql.IsModelKey(type.Key, out var module, out var model)) return open;
        foreach (var t in flow.Transitions.Where(t => !t.Retired))
        {
            if (t.Roles.Count > 0 && !t.Roles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase))) continue;
            if (await RecordAccess.CanWriteAsync(services, type, ModelOpenAccess.StepPermission(type, t.Slug, t.RequirePermission), roles, ct)) open.Add(t.Slug);   // SCRUM-1250 (E6): none when everyone takes steps
        }
        return open;
    }

    /// <summary>
    /// For each row (in order), the statuses its card may be dropped on: those that exactly one transition from the row's status reaches (as <see cref="Pick"/> takes it), when that transition is in
    /// the <paramref name="gate"/> and its condition holds for the row and the user. Each condition is compiled once for all rows.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> Allowed(ModelFlow flow, RecordField statusField, IReadOnlySet<string> gate, IReadOnlyList<IReadOnlyDictionary<string, object?>> rows,
        string? userName, IReadOnlyCollection<string> roles)
    {
        var compiled = new Dictionary<string, CompiledExpression?>(StringComparer.Ordinal);
        var user = FlowUser.Of(userName, roles).Root();   // SCRUM-1250 (E5): the one user root (no employee read: a board condition naming it sees null)
        var now = DateTime.Now;
        var result = new List<IReadOnlyList<string>>(rows.Count);
        foreach (var row in rows)
        {
            var targets = new List<string>();
            foreach (var group in flow.Leaving(flow.Current(row.GetValueOrDefault(statusField.Name))).GroupBy(t => t.To, StringComparer.Ordinal))
            {
                if (group.Count() != 1) continue;   // two transitions to one status: the drop is refused, so it is no target
                var t = group.First();
                if (gate.Contains(t.Slug) && Holds(t, row, user, now, compiled)) targets.Add(t.To);
            }
            result.Add(targets);
        }
        return result;
    }

    /// <summary>The condition of a transition over record and user, as <see cref="ModelFlows.CheckAsync"/> evaluates it; a condition that cannot be worked out does not hold.</summary>
    private static bool Holds(FlowTransition t, IReadOnlyDictionary<string, object?> row, Dictionary<string, object?> user, DateTime now, Dictionary<string, CompiledExpression?> compiled)
    {
        if (t.Condition is not { Length: > 0 } condition) return true;
        if (!compiled.TryGetValue(t.Slug, out var expression))
        {
            try { expression = ExpressionCompiler.Compile(condition, SlugWorkflowShape.ConditionRoots); }
            catch (ExpressionException) { expression = null; }
            compiled[t.Slug] = expression;
        }
        if (expression is null) return false;
        try
        {
            var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["record"] = row.ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal),
                ["user"] = user,
            }, now);
            return expression.EvaluateCondition(context);
        }
        catch (ExpressionException) { return false; }
    }

    /// <summary>
    /// The board columns, the rows data-view reads from <c>groupsUrl</c>: one per live status in the flow's order, <c>{ value, label, tone }</c>, the label in the request's language (the other language,
    /// then the slug, when a title is missing), the tone of the task board (to do neutral, in progress info, done success). Rows in an unknown status fall into data-view's own "Other" column.
    /// </summary>
    public static List<Dictionary<string, object?>> Columns(ModelFlow flow, string culture)
    {
        var initial = flow.Initial?.Slug;
        return flow.Statuses.Where(s => !s.Retired).Select(s => new Dictionary<string, object?>
        {
            ["value"] = s.Slug,
            ["label"] = s.Title(culture),
            ["tone"] = s.Final ? "success" : s.Slug == initial ? "neutral" : "info",
        }).ToList();
    }

    // ---- the calendar

    /// <summary>
    /// For each row (in order), whether it is in conflict: another row with the same <see cref="ConflictRule.Overlap"/> value whose window overlaps its own (start before the other's end and end after
    /// the other's start). Only rows of the window count, and excepted rows neither get nor cause a conflict (the rule of the old maintenance calendar).
    /// </summary>
    public static IReadOnlyList<bool> Conflicts(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, ConflictRule rule, ViewWindow window)
    {
        var flags = new bool[rows.Count];
        var candidates = new List<(int Index, string Key, DateTime Start, DateTime End)>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (Convert.ToString(row.GetValueOrDefault(rule.Overlap), CultureInfo.InvariantCulture) is not { Length: > 0 } key || rule.Excepts(row)) continue;
            var start = Time(row.GetValueOrDefault(rule.Start));
            var end = Time(row.GetValueOrDefault(rule.End));
            if (!window.Holds(start, end)) continue;
            candidates.Add((i, key, start!.Value, end!.Value));
        }
        foreach (var group in candidates.GroupBy(c => c.Key, StringComparer.Ordinal))
        {
            var list = group.ToList();
            for (var a = 0; a < list.Count; a++)
                for (var b = a + 1; b < list.Count; b++)
                    if (list[a].Start < list[b].End && list[b].Start < list[a].End) flags[list[a].Index] = flags[list[b].Index] = true;
        }
        return flags;
    }

    /// <summary>A date or time of a row: a <see cref="DateTime"/>, a <see cref="DateTimeOffset"/> (its local time) or ISO text.</summary>
    public static DateTime? Time(object? value) => value switch
    {
        DateTime d => d,
        DateTimeOffset o => o.LocalDateTime,
        string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) => parsed,
        _ => null,
    };

    /// <summary>A calendar day move: the dropped <paramref name="date"/> plus the old start's time of day, and the old duration, so the end moves too. A row without a start or an end is refused.</summary>
    public static ViewMove DayMove(DateTime? start, DateTime? end, DateTime date)
    {
        if (start is not { } s || end is not { } e) return ViewMove.Refused(NoSpan);
        var newStart = date.Date + s.TimeOfDay;
        return new ViewMove(newStart, newStart + (e - s), null);
    }

    /// <summary>A timeline span move: the posted start and end, refused when either is missing or the end is not after the start.</summary>
    public static ViewMove SpanMove(DateTime? start, DateTime? end)
    {
        if (start is not { } s || end is not { } e) return ViewMove.Refused(NoSpan);
        return e > s ? new ViewMove(s, e, null) : ViewMove.Refused(EndNotAfterStart);
    }

    // ---- SCRUM-1294 (IB5, IB6b): the rows of another model that belong to a record

    /// <summary>The record <c>f.id</c> of a view's request, when it exists and the user sees it; else null.</summary>
    public static async Task<int?> OwnerIdAsync(IServiceProvider services, RecordType type, GridRequest grid, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        return int.TryParse(grid.Filters.FirstOrDefault(f => f.Field == "id" && f.Op == "eq")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && await RecordFields.RowAsync(db, type, id, ct) is not null && await RecordRowAccess.CanSeeAsync(db, type, id, roles, userName, ct) ? id : null;
    }

    /// <summary>
    /// The parameters of the grid source <c>m.x</c> of a model as the record grid reads them, with the lookup <paramref name="paths"/> a view shows (<see cref="GridParameters"/>); a model whose grid
    /// is not a record grid is not set up.
    /// </summary>
    public static async Task<Dictionary<string, string?>> GridOfAsync(IServiceProvider services, RecordType type, string? paths, CancellationToken ct)
    {
        var grid = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("data-source", type.Key, "core", ct);
        if (grid is null || JsonNode.Parse(grid.PayloadJson) is not JsonObject root || EntityJson.Str(root["provider"]) != "record" || root["parameters"] is not JsonObject parameters)
            throw new GridQueryException($"The grid of {type.Key} is not set up.");
        return GridParameters(parameters, paths);
    }

    /// <summary>
    /// Every row (SCRUM-1384: a page at a time) of the model <paramref name="modelKey"/> whose <paramref name="ownerField"/> holds <paramref name="ownerValue"/>, read through the model's read gate and its own grid (row access,
    /// hidden fields): an unknown model or grid is not set up, a model the user may not read is unauthorized.
    /// </summary>
    public static async Task<(RecordType Type, List<Dictionary<string, object?>> Rows)> OwnedRowsAsync(IServiceScopeFactory scopes, IServiceProvider services, string? modelKey, string ownerField,
        string ownerValue, string culture, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var (owned, may) = await RecordAccess.ReadGateAsync(services, new Dictionary<string, string?> { ["recordType"] = modelKey }, roles, ct);
        if (owned is not { IsModel: true }) throw new GridQueryException("unknown model");
        if (!may) throw new UnauthorizedAccessException();
        var parameters = await GridOfAsync(services, owned, null, ct);
        var rows = new List<Dictionary<string, object?>>();
        for (var page = 1; ; page++)
        {
            var query = new GridRequest(page, GridRequest.MaxPageSize, [], [new GridFilter(ownerField, "eq", ownerValue)], null);
            var (items, total) = await new RecordGridProvider(scopes).QueryAsync(new GridDataRequest(query, culture, roles, userName, parameters), ct);
            rows.AddRange(items.OfType<Dictionary<string, object?>>());
            if (items.Count == 0 || rows.Count >= total) return (owned, rows);
        }
    }

    /// <summary>The stored key of a row's file: the value of the model's first file field; null when it has none or it is empty.</summary>
    public static string? StoredFile(RecordType type, IReadOnlyDictionary<string, object?> row)
        => type.Fields.FirstOrDefault(f => f.Type == "file") is { } field && row.GetValueOrDefault(field.Name) is string { Length: > 0 } key ? key : null;

    // ---- the order of the checks of view.move

    /// <summary>
    /// The checks of a <c>view.move</c> in <paramref name="mode"/> (day, span, lane), in the order of today's scheduler (ruling 2 of the re-review): the phase guard first, as operation.invoke runs
    /// PhaseGuard before the service; then ScheduleWorkOrderAsync's order, finish after start (duration), the row, then deny, the guards (the running workflow, status and discipline),
    /// the named check (the actor) and the write. A day move reads the row before the duration, because its new end comes from the row (MoveDay's "Not found"); a lane move has no span. Empty for
    /// an unknown mode.
    /// </summary>
    public static IReadOnlyList<string> MoveSteps(string? mode) => mode switch
    {
        "span" => ["phase-guard", "duration", "row", "deny", "guards", "check", "write"],
        "day" => ["phase-guard", "row", "duration", "deny", "guards", "check", "write"],
        "lane" => ["phase-guard", "row", "deny", "guards", "check", "write"],
        _ => [],
    };

    /// <summary>Runs <paramref name="steps"/> in order and stops at the first refusal, which wins: the step and its refusal, or (null, null) when every step passed.</summary>
    public static async Task<(string? Step, TranslatableText? Refusal)> RunStepsAsync(IReadOnlyList<string> steps, Func<string, Task<TranslatableText?>> run)
    {
        foreach (var step in steps)
            if (await run(step) is { } refusal) return (step, refusal);
        return (null, null);
    }

    // ---- SCRUM-1294 (IB1b): the row version, the stale check and the move of a card on the board of a workflow

    /// <summary>The column of the row version of a model table (the system column <c>row-version</c>, ModelSql.SystemColumns), which the grid never reads.</summary>
    public const string VersionColumn = "[row-version]";

    /// <summary>
    /// SCRUM-1311: the row version column of <paramref name="type"/>: a model's <see cref="VersionColumn"/>, a record type's <c>[RowVersion]</c>, and for a model that adopts an entity's table
    /// the column its adoption maps as <c>row-version</c> (null when it maps none: the model offers no version).
    /// </summary>
    public static string? VersionColumnOf(RecordType type)
        => type.Adopt is not null ? ModelAdoptions.TableOf(type.Key)?.Columns.GetValueOrDefault(ModelAdoptions.VersionSlug) : type.IsModel ? VersionColumn : "[RowVersion]";

    /// <summary>A card that was changed since it was loaded (the text of the model workflow's own compare-and-swap).</summary>
    public static readonly TranslatableText Stale = Msg("The record was changed meanwhile; reload and try again.", "رکورد هم‌زمان تغییر کرد؛ دوباره بارگذاری کنید و دوباره تلاش کنید.");

    public static readonly TranslatableText Gone = Msg("The record no longer exists.", "رکورد دیگر وجود ندارد.");
    public static readonly TranslatableText Missing = Msg("The record is missing.", "رکورد مشخص نیست.");
    public static readonly TranslatableText NotSetUp = Msg("The action is not set up.", "کنش درست تنظیم نشده است.");
    public static readonly TranslatableText NotValid = Msg("The value is not valid.", "مقدار معتبر نیست.");

    /// <summary>The version a row is sent with: its row version as hex text; null when there is none.</summary>
    public static string? Version(object? stored) => stored is byte[] { Length: > 0 } bytes ? Convert.ToHexString(bytes) : null;

    /// <summary>
    /// Whether a posted version is not the row's current one. The board posts the version it loaded with every card (<c>moveFields</c>); a post that carries none (a caller that read no version)
    /// is not checked here, and the move's own compare-and-swap on the status still holds.
    /// </summary>
    public static bool IsStale(string? posted, string? current)
        => !string.IsNullOrWhiteSpace(posted) && !string.Equals(posted.Trim(), current, StringComparison.OrdinalIgnoreCase);

    /// <summary>The row versions of the rows <paramref name="ids"/> of a model, by id (one read for a page of rows).</summary>
    public static async Task<Dictionary<int, string?>> VersionsAsync(PEMSDbContext db, RecordType type, IReadOnlyList<int> ids, CancellationToken ct)
    {
        var versions = new Dictionary<int, string?>();
        if (ids.Count == 0 || !type.IsModel || VersionColumnOf(type) is not { } versionColumn) return versions;   // SCRUM-1311: an adopted table without a mapped version offers none
        var sql = $"SELECT {RecordSql.Sys(type, "id")}, {versionColumn} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} IN ("
                  + string.Join(", ", ids.Select((_, i) => "@p" + i.ToString(CultureInfo.InvariantCulture))) + ");";
        foreach (var row in await RecordDb.RowsAsync(db, sql, ids.Cast<object?>().ToList(), ["id", "version"], ct))
            if (RecordLookups.Id(row.GetValueOrDefault("id")) is { } id) versions[id] = Version(row.GetValueOrDefault("version"));
        return versions;
    }

    /// <summary>
    /// <c>workflow.move</c> on the record <c>id</c> of <paramref name="type"/>: the posted <c>to</c> (the column the card was dropped on) picks the single transition from the row's status
    /// (<see cref="Pick"/>; none or several is refused), a posted <c>version</c> that is not the row's current one is refused as stale, then <see cref="ModelFlows.MoveAsync"/> takes it (the user's
    /// roles, the permission of the step, separation of duties, its condition, the status compare-and-swap, the effects and the history, in one transaction).
    /// </summary>
    public static async Task<ActionOutcome> WorkflowMoveAsync(IServiceProvider services, RecordType type, ActionInvocation invocation, CancellationToken ct)
    {
        var values = invocation.Values;
        if (!int.TryParse(values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return ActionOutcome.Refused(Missing);
        var flow = await ModelFlows.ForAsync(services, type, ct);
        var field = ModelFlow.StatusField(type);
        if (flow is null || field is null) return ActionOutcome.Refused(NotSetUp);
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await RecordFields.RowAsync(db, type, id, ct) is not { } row || !await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct))
            return ActionOutcome.Refused(Gone);
        var (transition, refusal) = Pick(flow, row.GetValueOrDefault(field.Name), values.GetValueOrDefault("to")?.Trim());
        if (transition is null) return ActionOutcome.Refused(refusal ?? NotAllowed);
        var current = VersionColumnOf(type) is { } versionColumn   // SCRUM-1311: an adopted table without a mapped version has none; a posted version is then stale
            ? Version(await RecordDb.ScalarAsync(db, $"SELECT {versionColumn} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = @p0;", [id], ct))
            : null;
        if (IsStale(values.GetValueOrDefault("version"), current)) return ActionOutcome.Refused(Stale);
        return await ModelFlows.MoveAsync(services, type, id, transition.Slug, values.GetValueOrDefault("comment"), invocation, ct);
    }

    // ---- SCRUM-1294 (IB1b): the rows of the model-view provider

    /// <summary>
    /// The parameters of the model's own grid source (<c>m.x</c>, provider <c>record</c>) for the rows of a view: the grid's as they are, plus a label column for each path through one lookup the view
    /// shows (<paramref name="pathsJson"/>, <c>["assigned-team.name"]</c>), named by the path itself. A path of more lookups is not read.
    /// </summary>
    public static Dictionary<string, string?> GridParameters(JsonObject grid, string? pathsJson)
    {
        var copy = (JsonObject)grid.DeepClone();
        if (copy["lookups"] is not JsonArray lookups) copy["lookups"] = lookups = new JsonArray();
        var named = lookups.OfType<JsonObject>().Select(l => KindChecks.Str(l["name"])).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var paths = (pathsJson is null ? null : JsonNode.Parse(pathsJson)) as JsonArray ?? [];
        foreach (var path in paths.Select(KindChecks.Str).OfType<string>())
        {
            var steps = path.Split('.');
            if (steps.Length != 2 || !Slug.IsValid(steps[0]) || !Slug.IsValid(steps[1]) || !named.Add(path)) continue;
            lookups.Add(new JsonObject { ["name"] = path, ["field"] = steps[0], ["label"] = steps[1] });
        }
        return copy.ToDictionary(p => p.Key, p => KindChecks.Str(p.Value) ?? p.Value?.ToJsonString(), StringComparer.Ordinal);
    }

    /// <summary>
    /// The flags of each row (in order) as data-view reads them: <c>overdue</c> when the row's <c>overdue</c> field is true, <c>conflict</c> by <see cref="Conflicts"/> over the rows of the
    /// <paramref name="window"/> (<c>{ "from": "-90d", "to": "+365d" }</c>, the defaults of <see cref="ViewWindow"/>). Null when the view names no flags.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>>? Flags(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, JsonObject? flags, JsonObject? window, DateTime today)
    {
        if (flags is null) return null;
        var marks = rows.Select(_ => new List<string>()).ToList();
        if (KindChecks.Str(flags["overdue"]) is { } overdue)
            for (var i = 0; i < rows.Count; i++)
                if (rows[i].GetValueOrDefault(overdue) is true) marks[i].Add("overdue");
        if (ConflictRule.Parse(flags["conflict"] as JsonObject) is { } rule && ViewWindow.Parse(KindChecks.Str(window?["from"]), KindChecks.Str(window?["to"]), today) is { } span)
        {
            var conflicts = Conflicts(rows, rule, span);
            for (var i = 0; i < rows.Count; i++)
                if (conflicts[i]) marks[i].Add("conflict");
        }
        return marks;
    }
}
