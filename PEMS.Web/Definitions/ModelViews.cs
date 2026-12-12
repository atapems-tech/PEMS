using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1293 (IB1a of SCRUM-1250, E2-B, spec reports/e2-slice-specs-2026-12-11.md IB1 and ruling 2): the board and the calendar on models, the pure parts. The existing data-view component (kanban,
// calendar, timeline) shows them unchanged; what a model needs is a server-side source and two movers:
// - the model-view provider (IB1b) adds to each row of the model's grid source the statuses the card may be dropped on (allowed), its flags (conflict) and its row version;
// - workflow.move (IB1b) takes the single transition from the row's status to the column it was dropped on, through ModelFlows.MoveAsync;
// - view.move (IB1c) moves fields: a calendar day (the time of day and the duration kept), a timeline span, a lane; its checks run in the order of the maintenance scheduler (MoveSteps).
// Everything here is pure, or (GateAsync) asks only the definition access, so it is tested without a database. Nothing is registered here.
// Reused: ModelFlow (Current, Leaving, Status titles), RecordAccess.CanWriteAsync and ModelRecords.Permission (the gate of ModelFlows.CheckAsync, split as the inbox of E1 C3 splits it), the
// expression engine with SlugWorkflowShape.ConditionRoots (the condition of a transition), and the conflict rule of CmmsCalendarService.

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
            if (await RecordAccess.CanWriteAsync(services, type, ModelRecords.Permission(module, model, t.Slug), roles, ct)) open.Add(t.Slug);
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
        var user = new Dictionary<string, object?> { ["name"] = userName, ["roles"] = roles.ToList() };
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
    /// the other's start). Only rows of the window count, and excepted rows neither get nor cause a conflict (CmmsCalendarService).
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
}
