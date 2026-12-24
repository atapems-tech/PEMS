using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using PEMS.Application.Interfaces;
using PEMS.Web.Resources;

namespace PEMS.Web.Functions.Workspace;

/// <summary>
/// SCRUM-1341 (W5-S): in the named-function home of the module workspace: the operations of the area ReportReads, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-747: the six report pages as rows. Each report is the same service call as the former controller; the answer is flattened by its shape: a number or text becomes a line of the section Summary, a list of tuples (name, number, ...) becomes the lines of the section named after the list. Nothing is calculated here.
/// Contract: The six report pages as read operations (SCRUM-747): every report is the same service as before, flattened into sections of name and value; the permission of the procurement report is the one the controller checked.
/// </summary>
public sealed class ReportReads(ICorrespondenceReportService correspondence, IStringLocalizer<SharedResource> loc)
{
    [PEMS.Application.Common.PemsOperation("Report", "Correspondence")]
    public async Task<List<ReportRow>> CorrespondenceAsync(int? projectId = null, int? disciplineId = null, DateTime? fromDate = null, DateTime? toDate = null)
        => Flatten(await correspondence.GetReportAsync(projectId, disciplineId, fromDate, toDate), Label);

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

    private string Label(string name) { var text = loc["Rpt_" + name]; return text.ResourceNotFound ? Words(name) : text.Value; }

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
