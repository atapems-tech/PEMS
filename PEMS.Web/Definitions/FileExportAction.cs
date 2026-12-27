using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using QuestPDF.Infrastructure;

namespace PEMS.Web.Definitions;

/// <summary>
/// <c>file.export</c>: the rows of a grid data source definition as a CSV, Excel or PDF file. Parameters: <c>dataSource</c> (key of a grid data source),
/// <c>format</c> (csv, xlsx or pdf), <c>fileName</c> (without extension), <c>title</c> (pdf: the heading, a text in both languages), <c>landscape</c> (pdf,
/// default true), <c>columns</c> (<c>{ "field": "name", "header": {fa, en} }</c>), <c>maxRows</c> (at most 50000; left out: every row of a csv or xlsx, which
/// is written page by page, and 5000 of a pdf). The data source is read with the rights of the user (its permission, the provider's roles, row-level rules);
/// the posted values (search, sort, filters, as in a list) narrow the rows. A cell that would be read as a formula is written as text.
/// a column may name a date <c>format</c> (for example <c>yyyy-MM-dd HH:mm:ss</c>, always Gregorian with Latin digits, in both languages) for a date value;
/// <c>get</c> (true or false, default false) lets a link download the file with <c>GET /a/{key}?f.x=...</c> (a read only export; the permission and the gate
/// are the same as on POST). <c>dateSeparator</c> (<c>-</c> default, or <c>_</c>) is the character between the file name and its date; <c>dateFormat</c> is how
/// the date is written, with the time when it is wanted (<c>yyyyMMdd_HHmm</c>). <c>fileNameFrom</c> (<c>{ "dataSource": "key", "field": "name", "suffix": "-x"
/// }</c>) names the file after the record it is about: the first row of that grid source, read with the same posted values and the rights of the user, gives
/// <c>{field}{suffix}.{format}</c> (no date; a character a file name cannot hold becomes <c>_</c>). When that read returns no row the export is refused (a GET
/// answers not found), so a record the user may not read gives no file at all.
/// </summary>
public sealed partial class FileExportAction(IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey), IActionHandler, IAccessGate<ActionInvocation>
{
    /// <summary>The run reads its data source through the data source executor, so its gate is the executor's decision on that source (forbidden:
    /// refused).</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (Str(invocation.Parameters?["dataSource"]) is not { } key) return true;
        using var scope = ActionScope.Open(scopes);
        return await scope.ServiceProvider.GetRequiredService<DataSourceExecutor>()
            .AccessAsync(key, invocation.Culture, invocation.Roles, invocation.UserName, ct: ct) != DataStatus.Forbidden;
    }

    public const string HandlerKey = "file.export";
    public const int DefaultMaxRows = 5000;
    public const int AbsoluteMaxRows = 50000;
    private static readonly Regex Name = new("^[A-Za-z0-9._ -]{1,80}$", RegexOptions.Compiled);
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:file.export");
    private static readonly Regex DateFormat = new("^[yMdHhmsft:/. -]{1,40}$", RegexOptions.Compiled);
    private static readonly Regex FieldName = new("^[A-Za-z][A-Za-z0-9_]{0,60}$", RegexOptions.Compiled);
    private static readonly Regex Suffix = new("^[A-Za-z0-9._ -]{0,40}$", RegexOptions.Compiled);

    /// <summary>Whether the parameters of a <c>file.export</c> action declare <c>get: true</c> (a link may download it).</summary>
    public static bool IsGet(JsonObject? parameters) => On(parameters?["get"]);

    /// <summary>The error of a <c>get</c> that is not true or false (<c>file.export</c>, <c>record.import.template</c> and <c>.errors</c> take it).</summary>
    public static void CheckGet(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        errors.Expect(parameters?["get"], IsYesNo, "/get", "get is true or false.");
    }
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        errors.ExpectOnly(parameters, Allowed, "", "a setting of file.export");
        if (string.IsNullOrWhiteSpace(Str(parameters?["dataSource"])))
            errors.Required("/dataSource", "dataSource is the key of a grid data source definition.");
        if (Str(parameters?["format"]) is not ("csv" or "xlsx" or "pdf"))
            errors.Add(new("/format", "unknown-format", "Def_Err_Type", "format is csv, xlsx or pdf."));
        if (parameters?["title"] is { } title) DataSourceDefinitionKind.CheckLabel(title, "/title", errors);
        CheckGet(parameters, errors);
        if (parameters?["dateFormat"] is { } df
            && !(Str(df) is { Length: <= 20 } stamp && System.Text.RegularExpressions.Regex.IsMatch(stamp, "^[yMdHms]{2,}([-_][yMdHms]{2,})*$")))
            errors.WrongType("/dateFormat", "dateFormat is a date format of y, M, d, H, m and s, with - or _ between them, e.g. yyyyMMdd_HHmm.");
        if (parameters?["dateSeparator"] is { } ds && Str(ds) is not ("-" or "_"))
            errors.WrongType("/dateSeparator", "dateSeparator is - (default) or _: the character between the file name and its date.");
        if (parameters?["fileName"] is { } fn && (Str(fn) is not { } name || !Name.IsMatch(name)))
            errors.Add(new("/fileName", "invalid-name", "Def_Err_Type", "fileName is letters, digits, space . _ - (no extension, no path)."));
        if (parameters?["fileNameFrom"] is { } nameFrom)
        {
            var from = CatalogInputs.Of("action:file.export.fileNameFrom").Fit(nameFrom);
            var isSuffix = from?["suffix"] is not { } sx || Str(sx) is { } ss && Suffix.IsMatch(ss);
            if (string.IsNullOrWhiteSpace(Str(from?["dataSource"])) || !FieldName.IsMatch(Str(from?["field"]) ?? "") || !isSuffix)
                errors.WrongType("/fileNameFrom",
                    "fileNameFrom is { dataSource, field, suffix }: a grid data source key, a field name and an optional suffix of letters, digits, space . _ "
                    + "-.");
        }
        errors.ExpectRange(parameters?["maxRows"], 1, AbsoluteMaxRows, "/maxRows", $"maxRows is a whole number from 1 to {AbsoluteMaxRows}.");
        if (parameters?["columns"] is not JsonArray columns || columns.Count == 0 || columns.Count > 60)
            errors.Required("/columns", "columns is a list of 1 to 60 columns.");
        else
            for (var i = 0; i < columns.Count; i++)
            {
                if (columns[i] is not JsonObject c || string.IsNullOrWhiteSpace(Str(c["field"])))
                    { errors.Required($"/columns/{i}/field", "A column names its field."); continue; }
                DataSourceDefinitionKind.CheckLabel(c["header"], $"/columns/{i}/header", errors);
                if (c["format"] is { } f && (Str(f) is not { } fs || !DateFormat.IsMatch(fs)))
                    errors.WrongType($"/columns/{i}/format", "format is a date format of y M d H h m s f t : / . - and space.");
            }
    }

    /// <summary>A text that a spreadsheet program would read as a formula gets a leading quote, so an exported cell can never run.</summary>
    public static string Safe(string text) => text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;

    // a date or date-time value of the data source arrives as ISO text ("2026-12-09T00:00:00"); it is written as the grid shows it, never as raw ISO
    private static readonly Regex IsoDate = new(@"^\d{4}-\d{2}-\d{2}(T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})?)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The text of one exported cell in the language of the request. A date (no time, or midnight) is <c>yyyy-MM-dd</c>, and in Persian the Jalali
    /// <c>yyyy/MM/dd</c> as the grid shows it; a date with a time is <c>yyyy-MM-dd HH:mm</c> as the grid's date-time column; the clock time is kept as written
    /// (no time-zone shift). Any other value is its text.</summary>
    public static string CellText(JsonNode? value, CultureInfo culture, string? format = null) => value switch
    {
        null => "",
        JsonValue v when v.TryGetValue<string>(out var s) => (format is null ? DateText(s, culture) : FormattedDate(s, format)) ?? s,
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? "true" : "false",
        _ => value.ToJsonString().Trim('"'),
    };

    /// <summary>An ISO date or date-time in a column's own <paramref name="format"/>, Gregorian with Latin digits in both languages (the request culture of the
    /// site keeps the Gregorian calendar for Persian too, so this is the text the old exports wrote); null when <paramref name="text"/> is not one.</summary>
    public static string? FormattedDate(string text, string format)
        => AsWritten(text)?.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>The date and time an ISO text writes, without its zone; null when it is not one.</summary>
    private static DateTime? AsWritten(string text)
        => IsoDate.IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.DateTime : null;

    /// <summary>A record's value as part of a file name; a character a file name cannot hold becomes <c>_</c> (as a browser saves it).</summary>
    public static string FileNamePart(string value)
        => new(value.Trim().Select(ch => char.IsControl(ch) || ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : ch).ToArray());

    /// <summary>The display text of an ISO date or date-time; null when <paramref name="text"/> is not one.</summary>
    public static string? DateText(string text, CultureInfo culture)
    {
        if (AsWritten(text) is not { } clock) return null;
        if (clock.TimeOfDay != TimeSpan.Zero) return clock.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return culture.TwoLetterISOLanguageName == "fa" ? PEMS.Application.Common.JalaliDate.Format(clock)
            : clock.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>A PDF table of the rows, drawn by the one PDF engine: the grid is turned into a layout (heading, one table, page number) and the rows into a
    /// dataset; the page direction follows the language.</summary>
    public static byte[] Pdf(string? title, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows, bool rtl)
    {
        var columns = new JsonArray();
        for (var i = 0; i < headers.Count; i++) columns.Add(new JsonObject { ["header"] = headers[i].Replace("{{", "{ {"), ["field"] = "c" + i });
        var header = new JsonArray();
        if (!string.IsNullOrWhiteSpace(title))
            header.Add(new JsonObject { ["type"] = "heading", ["text"] = title.Replace("{{", "{ {"), ["size"] = 13, ["paddingBottom"] = 6 });
        var layout = new JsonObject
        {
            ["page"] = new JsonObject { ["size"] = "A4", ["orientation"] = "landscape", ["margin"] = 1, ["fontSize"] = 9, ["contentPadding"] = 0 },
            ["direction"] = rtl ? "rtl" : "ltr",
            ["header"] = header,
            ["body"] = new JsonArray(new JsonObject { ["type"] = "table", ["dataset"] = "rows", ["columns"] = columns }),
            ["footer"] = new JsonArray(new JsonObject { ["type"] = "pageNumber" }),
        };
        var records = new JsonArray();
        foreach (var row in rows)
        {
            var record = new JsonObject();
            for (var i = 0; i < row.Count; i++) record["c" + i] = row[i];
            records.Add(record);
        }
        return PdfLayoutRenderer.Render(layout, new Dictionary<string, JsonArray> { ["rows"] = records }, rtl ? CultureInfo.GetCultureInfo("fa")
            : CultureInfo.InvariantCulture);
    }
}
