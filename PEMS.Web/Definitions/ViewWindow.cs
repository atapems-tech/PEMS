using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// What a view asks: the move of a card, the days it shows, the rule of two rows that may not overlap.

// The board and the calendar on models, the pure parts. Everything here is pure, or (GateAsync) asks only the definition access, so it is tested without a
// database.

/// <summary>The outcome of a day or span move: the new start and end, or the refusal.</summary>
public sealed record ViewMove(DateTime? Start, DateTime? End, TranslatableText? Refusal)
{
    public static ViewMove Refused(TranslatableText refusal) => new(null, null, refusal);
}

/// <summary>The rows a view loads: those whose start is before <see cref="To"/> and whose end is after <see cref="From"/> (the window of the maintenance
/// calendar).</summary>
public sealed record ViewWindow(DateTime From, DateTime To)
{
    /// <summary>The window of the maintenance calendar when a view names none: today − 90 days to today + 365 days.</summary>
    public const string DefaultFrom = "-90d";
    public const string DefaultTo = "+365d";

    /// <summary>The window from its two ends, each a day offset from today (<c>-90d</c>, <c>0d</c>, <c>+365d</c>) or a date; a missing end takes the default.
    /// Null when an end does not read or the window ends before it starts.</summary>
    public static ViewWindow? Parse(string? from, string? to, DateTime today)
    {
        if (End(from ?? DefaultFrom, today) is not { } start || End(to ?? DefaultTo, today) is not { } end || end < start) return null;
        return new ViewWindow(start, end);
    }

    private static DateTime? End(string text, DateTime today)
    {
        text = text.Trim();
        if (text.Length >= 2 && text[^1] == 'd' && int.TryParse(text[..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var days)
            && Math.Abs(days) <= 36500)
            return today.Date.AddDays(days);
        return DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }

    /// <summary>Whether a row with this start and end is loaded: both set, the start before the window's end and the end after its start.</summary>
    public bool Holds(DateTime? start, DateTime? end) => start is { } s && end is { } e && s < To && e > From;
}

/// <summary>The conflict flag of a view: <c>{ "overlap": "assigned-employee", "start": "planned-start", "end": "planned-finish", "except": { "status":
/// ["cancelled", "rejected"] } }</c>.</summary>
public sealed record ConflictRule(string Overlap, string Start, string End, IReadOnlyDictionary<string, IReadOnlySet<string>> Except)
{
    /// <summary>The rule from its JSON; null when <c>overlap</c>, <c>start</c> or <c>end</c> is missing, or <c>except</c> is not an object of value
    /// lists.</summary>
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
