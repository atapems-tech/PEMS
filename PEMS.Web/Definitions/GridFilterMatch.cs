using System.Globalization;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// The operators of a grid filter on a value in memory, for the lists that are narrowed after they are read (a union, a worked-out column of a record source).
public static class GridFilterMatch
{
    public static bool Holds(object? value, GridFilter f)
    {
        var text = value is null or DBNull ? "" : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        // a moment that was already written as text (RecordValues.Shown) is compared as the moment
        if (value is string { Length: 19 } && DateTime.TryParseExact(text, "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out var moment))
            value = moment;
        if (f.Op is "" && value is not (null or DBNull or string)) f = f with { Op = "eq" };
        if (value is DateTime) f = WhereDays.Whole(f);
        var asked = f.Value ?? "";
        switch (f.Op)
        {
            case "eq": return Same(value, text, asked);
            case "ne": return !Same(value, text, asked.Trim());
            case "startsWith": return text.StartsWith(asked.Trim(), StringComparison.OrdinalIgnoreCase);
            case "endsWith": return text.EndsWith(asked.Trim(), StringComparison.OrdinalIgnoreCase);
            case "empty": return text.Length == 0;
            case "in": return asked.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(one => Same(value, text, one));
            case "gt": return Compare(value, asked) is > 0;
            case "gte": return Compare(value, asked) is >= 0;
            case "lt": return Compare(value, asked) is < 0;
            case "lte": return Compare(value, asked) is <= 0;
            case "range":
                var parts = asked.Split("..");
                if (parts.Length != 2) throw new GridQueryException("range is from..to.");
                return text.Length > 0 && (parts[0].Trim().Length == 0 || Compare(value, parts[0]) is >= 0)
                    && (parts[1].Trim().Length == 0 || Compare(value, parts[1]) is < 0);
            default: return text.Contains(asked, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static bool Same(object? value, string text, string asked)
        => string.Equals(text, asked, StringComparison.OrdinalIgnoreCase) || text.Length > 0 && value is not string && Compare(value, asked) == 0;

    private static int? Compare(object? value, string asked)
    {
        asked = asked.Trim();
        switch (value)
        {
            case null or DBNull: return null;
            case byte or short or int or long or decimal or double or float:
                return decimal.TryParse(asked, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                    ? Convert.ToDecimal(value, CultureInfo.InvariantCulture).CompareTo(number) : null;
            case DateTime date:
                return DateTime.TryParse(asked, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? date.CompareTo(day) : null;
            case bool: return null;
            default:
                return string.Compare(Convert.ToString(value, CultureInfo.InvariantCulture), asked, StringComparison.OrdinalIgnoreCase);
        }
    }
}
