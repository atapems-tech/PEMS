using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1067: the grid data source calendar: the reporting period a page asks for, as rows, so a report made of definitions (rows-pipeline) can count within it and show its empty months.
//   { "kind": "grid", "provider": "calendar", "parameters": { "unit": "month", "preset": "ThisYear", "openMonths": 12 } }
// The request names the period: f.period = All, ThisMonth, LastMonth, ThisQuarter, ThisYear or Custom with f.from and f.to (both days included; a missing one leaves that side open; given the wrong
// way round they are swapped); another value, or none, is "preset". unit "period" gives one row, "month" one row per month of the period, at most MaxMonths; a side that is open starts openMonths
// back and ends with this month. Columns: key (yyyy-MM, or the period), start and end (yyyy-MM-dd, end is the first day after), last (the last day), periodStart, periodEnd, periodLast (empty when open).
public sealed class CalendarProvider : IGridDataProvider
{
    public const string ProviderKey = "calendar", Custom = "Custom";
    public const int MaxMonths = 60;
    public static readonly string[] Presets = ["All", "ThisMonth", "LastMonth", "ThisQuarter", "ThisYear", Custom];
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:calendar");

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var name in Properties.Unknown(parameters ?? [])) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of calendar."));
        if (EntityJson.Str(parameters?["unit"]) is not ("period" or "month")) errors.Add(new("/unit", "required", "Def_Err_Required", "unit is period or month."));
        if (parameters?["preset"] is { } preset && !(EntityJson.Str(preset) is { } named && named != Custom && Presets.Contains(named))) errors.Add(new("/preset", "wrong-type", "Def_Err_Type", "preset is one of: " + string.Join(", ", Presets.Where(p => p != Custom)) + "."));
        if (parameters?["openMonths"] is { } open && !(open is JsonValue v && v.TryGetValue<int>(out var months) && months is >= 1 and <= MaxMonths)) errors.Add(new("/openMonths", "wrong-type", "Def_Err_Type", $"openMonths is a whole number from 1 to {MaxMonths}."));
        return errors;
    }

    /// <summary>The period as [start, end): the end is the first day after it; null is an open side.</summary>
    public static (DateTime? Start, DateTime? End) Resolve(string period, DateTime? from, DateTime? to, DateTime today)
    {
        var month = new DateTime(today.Year, today.Month, 1);
        switch (period)
        {
            case "All": return (null, null);
            case "LastMonth": return (month.AddMonths(-1), month);
            case "ThisQuarter": var quarter = new DateTime(today.Year, (today.Month - 1) / 3 * 3 + 1, 1); return (quarter, quarter.AddMonths(3));
            case "ThisYear": return (new DateTime(today.Year, 1, 1), new DateTime(today.Year + 1, 1, 1));
            case Custom:
                if (from > to) (from, to) = (to, from);
                return (from?.Date, to?.Date.AddDays(1));
            default: return (month, month.AddMonths(1));
        }
    }

    public static List<Dictionary<string, object?>> Rows(string unit, string period, DateTime? from, DateTime? to, DateTime today, int openMonths = 12)
    {
        static string? Day(DateTime? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var (start, end) = Resolve(period, from, to, today);
        Dictionary<string, object?> Row(string key, DateTime? a, DateTime? b) => new(StringComparer.Ordinal)
        {
            ["key"] = key, ["start"] = Day(a), ["end"] = Day(b), ["last"] = Day(b?.AddDays(-1)), ["period"] = period, ["periodStart"] = Day(start), ["periodEnd"] = Day(end), ["periodLast"] = Day(end?.AddDays(-1)),
        };
        if (unit == "period") return [Row(period, start, end)];
        var now = new DateTime(today.Year, today.Month, 1);
        var (first, last) = (start ?? now.AddMonths(1 - openMonths), (end ?? now.AddMonths(1)).AddDays(-1));
        var rows = new List<Dictionary<string, object?>>();
        for (var month = new DateTime(first.Year, first.Month, 1); month <= last && rows.Count < MaxMonths; month = month.AddMonths(1)) rows.Add(Row(month.ToString("yyyy-MM", CultureInfo.InvariantCulture), month, month.AddMonths(1)));
        return rows;
    }

    public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        string? Asked(string name) => request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, name, StringComparison.OrdinalIgnoreCase))?.Value;
        DateTime? Date(string name) => DateTime.TryParse(Asked(name), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        var period = Asked("period") is { } given && Presets.Contains(given) ? given : request.Parameters.GetValueOrDefault("preset") ?? "ThisMonth";
        var open = int.TryParse(request.Parameters.GetValueOrDefault("openMonths"), NumberStyles.None, CultureInfo.InvariantCulture, out var months) ? months : 12;
        return Task.FromResult(GridRows.Page(Rows(request.Parameters.GetValueOrDefault("unit") ?? "period", period, Date("from"), Date("to"), DateTime.Now, open), request.Grid,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "period", "from", "to" }));
    }
}
