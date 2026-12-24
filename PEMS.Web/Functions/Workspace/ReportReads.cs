using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Workspace;

/// <summary>The lines of the indicator figures. No report page reads it any more (SCRUM-1087): it goes with the KPI functions, its only caller.</summary>
public static class ReportReads
{
    /// <summary>The lines of a report DTO: scalar properties are the section Summary, a list of tuples is a section named after the property (the first element is the name, the others are joined with " / ").</summary>
    public static List<ReportRow> Flatten(object dto, Func<string, string>? label = null)
    {
        var rows = new List<ReportRow>();
        foreach (var property in dto.GetType().GetProperties())
        {
            if (property.GetIndexParameters().Length > 0 || property.GetValue(dto) is not { } value) continue;
            var words = label is null ? Words(property.Name) : label(property.Name);
            if (value is IEnumerable list && value is not string)
            {
                foreach (var item in list)
                    if (item is ITuple tuple && tuple.Length >= 2)
                        rows.Add(new ReportRow(words, Show(tuple[0]), string.Join(" / ", Enumerable.Range(1, tuple.Length - 1).Select(i => Show(tuple[i]))), property.Name,
                            Numbers(tuple).ElementAtOrDefault(0), Numbers(tuple).ElementAtOrDefault(1)));
            }
            else rows.Add(new ReportRow(label is null ? "Summary" : label("Summary"), words, Show(value), "Summary", Num(value), Field: property.Name));
        }
        return rows;
    }

    /// <summary>The value as a number when it is a number (a count, a sum), else null.</summary>
    private static double? Num(object? value) => value switch
    {
        int or long or short or byte or double or float or decimal => Convert.ToDouble(value, CultureInfo.InvariantCulture),
        _ => null,
    };

    /// <summary>The numeric elements after the name of a tuple, in order (the colour of a tag is skipped).</summary>
    private static IEnumerable<double?> Numbers(ITuple tuple) => Enumerable.Range(1, tuple.Length - 1).Select(i => Num(tuple[i])).Where(n => n is not null);

    private static string Show(object? value) => value switch
    {
        null => "",
        string s => s,
        DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        double or float or decimal => Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString("N1", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    private static string Words(string name) => Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");
}
