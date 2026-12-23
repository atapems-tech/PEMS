using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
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
    /// The rows of the model <paramref name="modelKey"/> whose <paramref name="ownerField"/> holds <paramref name="ownerValue"/>, read through the model's read gate and its own grid (row access,
    /// hidden fields): an unknown model or grid is not set up, a model the user may not read is unauthorized.
    /// </summary>
    public static async Task<(RecordType Type, List<Dictionary<string, object?>> Rows)> OwnedRowsAsync(IServiceScopeFactory scopes, IServiceProvider services, string? modelKey, string ownerField,
        string ownerValue, string culture, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var (owned, may) = await RecordAccess.ReadGateAsync(services, new Dictionary<string, string?> { ["recordType"] = modelKey }, roles, ct);
        if (owned is not { IsModel: true }) throw new GridQueryException("unknown model");
        if (!may) throw new UnauthorizedAccessException();
        var grid = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("data-source", owned.Key, "core", ct);
        if (grid is null || JsonNode.Parse(grid.PayloadJson) is not JsonObject root || EntityJson.Str(root["provider"]) != "record" || root["parameters"] is not JsonObject gridParameters)
            throw new GridQueryException($"The grid of {owned.Key} is not set up.");
        var query = new GridRequest(1, 500, [], [new GridFilter(ownerField, "eq", ownerValue)], null);
        var (items, _) = await new RecordGridProvider(scopes).QueryAsync(new GridDataRequest(query, culture, roles, userName, GridParameters(gridParameters, null)), ct);
        return (owned, items.OfType<Dictionary<string, object?>>().ToList());
    }

    /// <summary>The stored key of a row's file: the value of the model's first file field; null when it has none or it is empty.</summary>
    public static string? StoredFile(RecordType type, IReadOnlyDictionary<string, object?> row)
        => type.Fields.FirstOrDefault(f => f.Type == "file") is { } field && row.GetValueOrDefault(field.Name) is string { Length: > 0 } key ? key : null;

    // ---- the order of the checks of view.move

    /// <summary>
    /// The checks of a <c>view.move</c> in <paramref name="mode"/> (day, span, lane), in the order of today's scheduler (ruling 2 of the re-review): the section guard first, as operation.invoke runs
    /// OperationSectionGuard before the service; then ScheduleWorkOrderAsync's order, finish after start (duration), the row, then deny, the guards (the running workflow, status and discipline),
    /// the named check (the actor) and the write. A day move reads the row before the duration, because its new end comes from the row (MoveDay's "Not found"); a lane move has no span. Empty for
    /// an unknown mode.
    /// </summary>
    public static IReadOnlyList<string> MoveSteps(string? mode) => mode switch
    {
        "span" => ["section-guard", "duration", "row", "deny", "guards", "check", "write"],
        "day" => ["section-guard", "row", "duration", "deny", "guards", "check", "write"],
        "lane" => ["section-guard", "row", "deny", "guards", "check", "write"],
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
/// SCRUM-1294 (IB1b): <c>model-view</c>, the rows of a screen's view (ScreenViews.Source): <c>{ "kind": "grid", "provider": "model-view", "parameters": { "recordType": "m.x", "view": "board",
/// "group": "status", "paths": ["assigned-team.name"], "flags": { "overdue": "is-overdue", "conflict": { "overlap": "assigned-employee", "start": "planned-start", "end": "planned-finish",
/// "except": { "status": ["cancelled", "rejected"] } } }, "window": { "from": "-90d", "to": "+365d" } } }</c>. The rows are those of the model's grid source <c>m.x</c> (the same columns, label
/// columns, row access and hidden fields, read by the record grid provider), each with <c>version</c> (its row version), <c>allowed</c> on a board of the workflow's status (the statuses the card
/// may be dropped on, <see cref="ModelViews.Allowed"/>) and <c>flags</c> when the view names flags.
/// </summary>
public sealed class ModelViewProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    /// <summary>SCRUM-1283: the read of the model, as the record grid it reads through checks it.</summary>
    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public string Key => ScreenViews.Provider;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static readonly string[] FieldNames = ["date", "end", "lane", "group", "parent", "title", "subtitle", "badge", "image"];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (!RecordSql.IsModelKey(EntityJson.Str(parameters?["recordType"]), out _, out _))
            errors.Add(new("/recordType", "required", "Def_Err_Required", "parameters.recordType is the address of a model (module.model) whose rows the view shows."));
        if (EntityJson.Str(parameters?["view"]) == "attachments")   // SCRUM-1294 IB5
        {
            if (!RecordSql.IsModelKey(EntityJson.Str(parameters?["model"]), out _, out _))
                errors.Add(new("/model", "required", "Def_Err_Required", "parameters.model is the address of the file model (module.model)."));
            foreach (var name in new[] { "owner", "file" })
                if (parameters?[name] is { } fileNode && !Slug.IsValid(EntityJson.Str(fileNode)))
                    errors.Add(new("/" + name, "invalid-name", "Def_Err_Key", $"parameters.{name} is a field slug of the file model."));
            if (!Slug.IsValid(EntityJson.Str(parameters?["owner"]))) errors.Add(new("/owner", "required", "Def_Err_Required", "parameters.owner is the reference field of the file model that names the record."));
        }
        if (EntityJson.Str(parameters?["view"]) is not { } view || !ScreenFields.ViewKinds.ContainsKey(view))
            errors.Add(new("/view", "required", "Def_Err_Required", "parameters.view is one of " + string.Join(", ", ScreenFields.ViewKinds.Keys) + "."));
        foreach (var name in FieldNames)
            if (parameters?[name] is { } node && !ScreenFields.IsPath(EntityJson.Str(node)))
                errors.Add(new("/" + name, "invalid-name", "Def_Err_Key", $"parameters.{name} is a field slug."));
        if (parameters?["paths"] is { } paths && (paths is not JsonArray list || list.Any(p => !ScreenFields.IsPath(EntityJson.Str(p)))))
            errors.Add(new("/paths", "wrong-type", "Def_Err_Type", "parameters.paths is a list of field paths (assigned-team.name)."));
        if (parameters?["flags"] is { } flags)
        {
            if (flags is not JsonObject flagSet) errors.Add(new("/flags", "wrong-type", "Def_Err_Type", "parameters.flags is { overdue, conflict }."));
            else
            {
                if (flagSet["overdue"] is { } overdue && !Slug.IsValid(EntityJson.Str(overdue)))
                    errors.Add(new("/flags/overdue", "invalid-name", "Def_Err_Key", "flags.overdue is the slug of the field that says a row is overdue."));
                if (flagSet["conflict"] is { } conflict && ConflictRule.Parse(conflict as JsonObject) is null)
                    errors.Add(new("/flags/conflict", "wrong-type", "Def_Err_Type", "flags.conflict is { overlap, start, end, except }."));
            }
        }
        if (parameters?["window"] is { } window
            && (window is not JsonObject w || ViewWindow.Parse(EntityJson.Str(w["from"]), EntityJson.Str(w["to"]), DateTime.Today) is null))
            errors.Add(new("/window", "wrong-type", "Def_Err_Type", "parameters.window is { from, to }: days from today (-90d, +365d) or dates (2026-01-01), from before to."));
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (gated, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);   // SCRUM-1283: the gate MayAsync asks
        var type = gated is { IsModel: true } ? gated : throw new GridQueryException("unknown model");
        if (!may) throw new UnauthorizedAccessException();
        if (request.Parameters.GetValueOrDefault("view") == "attachments") return await AttachmentsAsync(services, type, request, ct);   // SCRUM-1294 IB5
        if (request.Parameters.GetValueOrDefault("view") == "preview") return await PreviewAsync(services, type, request, ct);   // SCRUM-1294 IB6b
        // the rows of the model's own grid source, read by the record grid (its row access, hidden fields and lookups), with the paths the view shows
        var grid = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("data-source", type.Key, "core", ct);
        if (grid is null || JsonNode.Parse(grid.PayloadJson) is not JsonObject root || EntityJson.Str(root["provider"]) != "record" || root["parameters"] is not JsonObject gridParameters)
            throw new GridQueryException($"The grid of {type.Key} is not set up.");
        var parameters = ModelViews.GridParameters(gridParameters, request.Parameters.GetValueOrDefault("paths"));
        var (items, total) = await new RecordGridProvider(scopes).QueryAsync(new GridDataRequest(request.Grid, request.Culture, request.Roles, request.UserName, parameters), ct);
        var rows = items.OfType<Dictionary<string, object?>>().ToList();
        if (rows.Count == 0) return (items, total);

        var db = services.GetRequiredService<PEMSDbContext>();
        var versions = await ModelViews.VersionsAsync(db, type, rows.Select(r => RecordLookups.Id(r.GetValueOrDefault("id"))).OfType<int>().ToList(), ct);
        foreach (var row in rows) row["version"] = RecordLookups.Id(row.GetValueOrDefault("id")) is { } rowId ? versions.GetValueOrDefault(rowId) : null;

        // a board of the workflow's status: the statuses each card may be dropped on, each transition gated once
        if (request.Parameters.GetValueOrDefault("view") == "board" && ModelFlow.StatusField(type) is { } statusField
            && request.Parameters.GetValueOrDefault("group") == statusField.Name && await ModelFlows.ForAsync(services, type, ct) is { } flow)
        {
            var gate = await ModelViews.GateAsync(services, type, flow, request.Roles, ct);
            var allowed = ModelViews.Allowed(flow, statusField, gate, rows, request.UserName, request.Roles);
            for (var i = 0; i < rows.Count; i++) rows[i]["allowed"] = allowed[i];
        }
        var flags = ModelViews.Flags(rows, JsonNode.Parse(request.Parameters.GetValueOrDefault("flags") ?? "null") as JsonObject,
            JsonNode.Parse(request.Parameters.GetValueOrDefault("window") ?? "null") as JsonObject, DateTime.Today);
        if (flags is not null)
            for (var i = 0; i < rows.Count; i++) rows[i]["flags"] = flags[i];
        return (rows.Cast<object>().ToList(), total);
    }

    /// <summary>
    /// SCRUM-1294 (IB5): the files of the record <c>f.id</c> of the screen's model: the record must be one the user sees, the file model is read through its own read gate and grid (row
    /// access, hidden fields), filtered on its reference <c>owner</c> (<c>m.x/id</c>), newest first with the <c>/a/</c> address of each file (<see cref="ScreenViews.Attachments"/>).
    /// </summary>
    private async Task<(IReadOnlyList<object> Items, int Total)> AttachmentsAsync(IServiceProvider services, RecordType type, GridDataRequest request, CancellationToken ct)
    {
        if (await ModelViews.OwnerIdAsync(services, type, request.Grid, request.Roles, request.UserName, ct) is not { } id) return ([], 0);
        var (fileType, files) = await ModelViews.OwnedRowsAsync(scopes, services, request.Parameters.GetValueOrDefault("model"), request.Parameters.GetValueOrDefault("owner")!,
            ScreenViews.OwnerOf(type.Key, id), request.Culture, request.Roles, request.UserName, ct);
        var rows = ScreenViews.Attachments(files, fileType.Key, request.Parameters.GetValueOrDefault("name"), request.Parameters.GetValueOrDefault("file"));
        return (rows.Cast<object>().ToList(), rows.Count);
    }

    /// <summary>
    /// SCRUM-1294 (IB6b): the preview of the record <c>f.id</c>: <c>f.part=file</c> gives the previewed file as one row <c>{ id, src, title }</c> (its <c>/a/</c> address), <c>f.part=pins</c> the
    /// pins of the record (or, with <c>pins.file</c>, of the previewed file). The record must be one the user sees; the file and pin models are read through their own gates and grids.
    /// </summary>
    private async Task<(IReadOnlyList<object> Items, int Total)> PreviewAsync(IServiceProvider services, RecordType type, GridDataRequest request, CancellationToken ct)
    {
        if (await ModelViews.OwnerIdAsync(services, type, request.Grid, request.Roles, request.UserName, ct) is not { } id
            || JsonNode.Parse(request.Parameters.GetValueOrDefault("file") ?? "null") is not JsonObject file) return ([], 0);
        var ownerValue = id.ToString(CultureInfo.InvariantCulture);
        var (fileType, fileRows) = await ModelViews.OwnedRowsAsync(scopes, services, EntityJson.Str(file["model"]), EntityJson.Str(file["owner"]) ?? "", ownerValue, request.Culture, request.Roles, request.UserName, ct);
        var previewed = ScreenViews.PreviewedFile(file, fileRows);
        if (request.Grid.Filters.FirstOrDefault(f => f.Field == "part")?.Value == "pins")
        {
            if (JsonNode.Parse(request.Parameters.GetValueOrDefault("pins") ?? "null") is not JsonObject pins) return ([], 0);
            var (_, pinRows) = await ModelViews.OwnedRowsAsync(scopes, services, EntityJson.Str(pins["model"]), EntityJson.Str(pins["owner"]) ?? "", ownerValue, request.Culture, request.Roles, request.UserName, ct);
            var shown = ScreenViews.Pins(pins, pinRows, previewed?.GetValueOrDefault("id"));
            return (shown.Cast<object>().ToList(), shown.Count);
        }
        if (previewed is null) return ([], 0);
        var db = services.GetRequiredService<PEMSDbContext>();
        var (srcType, srcRow) = (fileType, (IReadOnlyDictionary<string, object?>?)previewed);
        if (EntityJson.Str(file["src"]) is { } src)   // the row is not the file itself (a submission and its attachment): the file is the row its lookup names
        {
            srcRow = null;
            if (fileType.Field(src)?.Target is { } target && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(target, ct) is { } targetType
                && RecordLookups.Id(previewed.GetValueOrDefault(src)) is { } targetId && await RecordRowAccess.CanSeeAsync(db, targetType, targetId, request.Roles, request.UserName, ct))
                (srcType, srcRow) = (targetType, await RecordFields.RowAsync(db, targetType, targetId, ct));
        }
        if (srcRow is null || ModelViews.StoredFile(srcType, srcRow) is not { } key) return ([], 0);
        var (module, model) = srcType.Key.Split('.') is [var m, var x] ? (m, x) : (srcType.Key, "");
        var row = new Dictionary<string, object?>
        {
            ["id"] = previewed.GetValueOrDefault("id"),
            ["src"] = RecordFiles.PreviewSrc(module, model, key, Convert.ToString(srcRow.GetValueOrDefault("id"), CultureInfo.InvariantCulture)),
            ["title"] = Path.GetFileName(key),
        };
        return ([row], 1);
    }
}

/// <summary>
/// SCRUM-1294 (E2 IB1c): <c>view.move</c>, a field move of a screen's view (<see cref="ScreenViews.MoveAction"/>): a calendar day (<c>mode: day</c>, posts <c>{ id, date, version }</c>; the time of
/// day and the duration kept), a timeline span (<c>span</c>, <c>{ id, start, end, version }</c>) or a lane (<c>lane</c>, <c>{ id, to, version }</c>). A record write (the edit permission before the
/// run), then the checks in the scheduler's order (<see cref="ModelViews.MoveSteps"/>, ruling 2): <c>sectionGuard</c> (OperationSectionGuard, as operation.invoke asks it, the guard logging its
/// own refusal), the duration and the row, <c>deny</c>, <c>guards</c> (B5's shape through RecordRules), <c>check</c> (a B6 named check), then the write through
/// <see cref="RecordWrites.UpdateAsync"/> with the posted version (stale: refused, nothing written) and the section audit.
/// </summary>
public sealed class ViewMoveAction(IServiceScopeFactory scopes) : RecordWriteAction(scopes, ScreenViews.MoveHandler)
{
    protected override string? PermissionOf(RecordType t) => t.EditPermission;
    protected override bool NeedsMap => false;

    private static readonly string[] Modes = ["day", "span", "lane"];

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
        if (parameters?["sectionGuard"] is { } guard)
        {
            if (guard is JsonObject sectionGuard) errors.AddRange(OperationSectionGuard.Validate(sectionGuard, IsSource));
            else errors.Add(new("/sectionGuard", "wrong-type", "Def_Err_Type", "sectionGuard is { section, action, workOrderId, audit }."));
        }
        return errors;
    }

    /// <summary>
    /// The B6 named check <paramref name="name"/> of a move: not registered is not set up; a refusal refuses with its reason; a function that fails refuses with the generic reason (fail closed,
    /// logged), as a transition's check does.
    /// </summary>
    public static async Task<TranslatableText?> NamedCheckAsync(IServiceProvider services, string name, NamedFunctionCall call, CancellationToken ct)
    {
        if (services.GetServices<INamedFunction>().FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.Ordinal)) is not { } function) return Msg("The action is not set up.", "کنش درست تنظیم نشده است.");
        NamedFunctionResult result;
        try { result = await function.RunAsync(call with { Check = true }, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            services.GetService<ILoggerFactory>()?.CreateLogger("PEMS.Web.Definitions.ViewMoveAction").LogError(e, "The check {Function} of a view move failed; the move is refused.", name);
            return Msg("The move was refused.", "جابه‌جایی پذیرفته نشد.");
        }
        return result.Ok ? null : Msg(result.ReasonEn ?? result.ReasonFa ?? "The move was refused.", result.ReasonFa ?? result.ReasonEn ?? "جابه‌جایی پذیرفته نشد.");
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
        SectionGuardPlan? plan = null;
        WoCaller? caller = null;
        TranslatableText? Stop(ActionOutcome outcome) { stopped = outcome; return outcome.FormError ?? outcome.FieldErrors?.Values.FirstOrDefault() ?? Msg("The move was refused.", "جابه‌جایی پذیرفته نشد."); }

        async Task<TranslatableText?> Step(string step)
        {
            switch (step)
            {
                case "section-guard":
                    if (p["sectionGuard"] is not JsonObject sectionGuard) return null;
                    var identity = invocation.UserName is null ? null
                        : await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync(ct);
                    var context = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        { ["employeeId"] = identity?.EmployeeId, ["roles"] = invocation.Roles.ToList(), ["userName"] = invocation.UserName, ["culture"] = invocation.Culture };
                    string? Resolve(string? source) => source is null ? null : source.StartsWith("literal:", StringComparison.Ordinal) ? source[8..]
                        : source.StartsWith("context:", StringComparison.Ordinal) ? EntityJson.Show(context.GetValueOrDefault(source[8..])) : values.GetValueOrDefault(source[6..]);
                    caller = new WoCaller(identity?.Id, invocation.UserName, identity?.EmployeeId, invocation.Roles.ToList(), invocation.IpAddress);
                    var (guardRefusal, guardPlan) = await OperationSectionGuard.AuthorizeAsync(services, sectionGuard, Resolve, invocation.Culture, caller);
                    if (guardRefusal is not null) return Stop(guardRefusal);
                    plan = guardPlan;
                    return null;
                case "row":
                    if (Id(invocation) is not { } rowId || await RecordFields.RowAsync(db, type, rowId, ct) is not { } current
                        || !await RecordRowAccess.CanSeeAsync(db, type, rowId, invocation.Roles, invocation.UserName, ct)) return Stop(NotFound());
                    (id, row) = (rowId, current);
                    return null;
                case "duration":
                    moved = mode == "day"
                        ? ModelViews.Time(values.GetValueOrDefault("date")) is { } date
                            ? ModelViews.DayMove(ModelViews.Time(row!.GetValueOrDefault(startField!)), ModelViews.Time(row.GetValueOrDefault(endField!)), date)
                            : ViewMove.Refused(ModelViews.NoSpan)
                        : endField == startField   // a span of one field: the posted start alone
                            ? ModelViews.Time(values.GetValueOrDefault("start")) is { } only ? new ViewMove(only, only, null) : ViewMove.Refused(ModelViews.NoSpan)
                            : ModelViews.SpanMove(ModelViews.Time(values.GetValueOrDefault("start")), ModelViews.Time(values.GetValueOrDefault("end")));
                    return moved.Refusal;
                case "deny":
                    return EntityJson.Denied(p["deny"], Shown(row!), values, invocation.UserName, invocation.Roles);
                case "guards":
                    if (RecordRules.Parse(p["guards"]) is not { Count: > 0 } guards) return null;
                    return await RecordRules.CheckAsync(services, db, type with { Rules = guards }, row!, id, invocation.UserName, ct) is { } held ? RecordRules.MessageOf(held) : null;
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
        if (mode == "lane")
        {
            var value = string.IsNullOrWhiteSpace(values.GetValueOrDefault("to")) ? null : RecordValues.Convert(RecordFields.Of(type, laneField!)!, values.GetValueOrDefault("to"), invocation.UserName);
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused("to", Msg("The value is not valid.", "مقدار معتبر نیست."));
            changes[laneField!] = value;
        }
        else
        {
            changes[startField!] = moved!.Start;
            if (endField != startField) changes[endField!] = moved.End;
            if (mode == "day" && laneField is not null && values.ContainsKey("to"))   // a calendar with lanes: the drop names the lane too
            {
                var lane = string.IsNullOrWhiteSpace(values.GetValueOrDefault("to")) ? null : RecordValues.Convert(RecordFields.Of(type, laneField)!, values.GetValueOrDefault("to"), invocation.UserName);
                if (lane is EntityJson.NotConvertible) return ActionOutcome.Refused("to", Msg("The value is not valid.", "مقدار معتبر نیست."));
                changes[laneField] = lane;
            }
        }
        var version = values.GetValueOrDefault("version") is { Length: > 0 } posted ? posted : null;
        if (await RecordWrites.UpdateAsync(services, db, type, id, row!, changes, invocation.UserName, ct, p, version) is { } unwritten) return unwritten;
        if (plan is not null && caller is not null)
            await OperationSectionGuard.RecordAsync(services, plan, caller, values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal));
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
            return ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
        var view = new JsonObject { ["file"] = file.DeepClone(), ["pins"] = pins.DeepClone() };
        var values = invocation.Values;
        var ownerEdit = await RecordAccess.CanWriteAsync(services, type, type.EditPermission, invocation.Roles, ct);
        if (!ownerEdit) return ActionOutcome.Refused(ScreenViews.PinNotAllowed);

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
        var (row, refusal) = ScreenViews.PinSave(view, postedFile, previewed, ownerEdit, values);
        if (refusal is not null) return ActionOutcome.Refused(refusal);
        if (await registry.GetAsync(EntityJson.Str(pins["model"]), ct) is not { IsModel: true } pinType) return ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
        foreach (var (name, value) in row!.ToList())   // the posted text as the field's value (page, x, y as numbers)
            if (value is string text && RecordFields.Of(pinType, name) is { } field) row[name] = RecordValues.Convert(field, text, invocation.UserName);
        if (row.Values.Any(v => v is EntityJson.NotConvertible)) return ActionOutcome.Refused(TranslatableText.Of(("en", "The value is not valid."), ("fa", "مقدار معتبر نیست.")));
        if (RecordLookups.Id(values.GetValueOrDefault("id")) is { } pinId)   // a pin moved or its note changed: only a pin of the same record
        {
            if (await RecordFields.RowAsync(db, pinType, pinId, ct) is not { } current || RecordLookups.Id(current.GetValueOrDefault(EntityJson.Str(pins["owner"]) ?? "")) != ownerId)
                return ActionOutcome.Refused(TranslatableText.Of(("en", "The record no longer exists."), ("fa", "رکورد دیگر وجود ندارد.")));
            return await RecordWrites.UpdateAsync(services, db, pinType, pinId, current, row, invocation.UserName, ct) ?? ActionOutcome.Done();
        }
        return await RecordWrites.CreateAsync(services, db, pinType, row, invocation.UserName, invocation.Roles, null, ct) ?? ActionOutcome.Done();
    }
}
