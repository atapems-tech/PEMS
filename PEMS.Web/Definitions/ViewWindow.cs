using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// What a view asks: the move of a card, the days it shows, the rule of two rows that may not overlap.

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
        if (json is null || Str(json["overlap"]) is not { Length: > 0 } overlap || Str(json["start"]) is not { Length: > 0 } start
            || Str(json["end"]) is not { Length: > 0 } end) return null;
        var except = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        switch (json["except"])
        {
            case null: break;
            case JsonObject o:
                foreach (var (field, values) in o)
                {
                    if (values is not JsonArray list) return null;
                    except[field] = list.Select(Str).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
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
