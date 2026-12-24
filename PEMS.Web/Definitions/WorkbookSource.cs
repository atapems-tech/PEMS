using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Web.Helpers;

namespace PEMS.Web.Definitions;

// SCRUM-1067, SCRUM-1069: files made from the rows of grid data sources, served by GET /x/{key} like the PDF layouts.
//   a dataset of a file:  "datasets": { "order": { "source": "shop-order-print", "args": { "id": "param:id" }, "required": true } }
//       the rows of a grid data source, read as the signed-in user with its own permission, gate and row access; args hands its filters over (param:x from the address, param:x? optional, literal:x);
//       required: no row = no file (not found). The provider pdf takes the same dataset.
//   the provider workbook, an Excel file of several sheets, or a shipped form filled in:
//     { "kind": "provider", "provider": "workbook", "parameters": { "fileName": "orders", "datasets": { ... }, "sheetParam": "sheet",
//         "sheets": [ { "key": "lines", "name": { "fa": "...", "en": "Lines" }, "dataset": "lines", "columns": [ { "field": "no", "header": { "fa": "...", "en": "No." } } ] } ] } }
//     { "kind": "provider", "provider": "workbook", "parameters": { "fileName": "order-{{order.no}}", "datasets": { ... }, "template": "shop.order-form.xlsx",
//         "clear": [ "D10:F35" ], "cells": { "B7": "{{order.customer}}", "D9": "Date: {{order.date}}" } } }
//       fileName may also read {{file.sheet}} (the key of the one sheet asked for, else all) and {{file.date}} (yyyyMMdd).
//       sheetParam: a request parameter that names one sheet by its key; none, or a name no sheet has, gives every sheet. template: a file of PEMS.Persistence/Definitions/Data; only the named
//       cells of its first sheet are written, its looks stay. A date column is a date cell, a number a number, everything else text (nothing in a cell is evaluated).

/// <summary>The datasets of a file that are grid data sources.</summary>
public static class FileDatasets
{
    public const int MaxRows = 50_000;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:file.dataset");

    /// <summary>SCRUM-1082: the dataset every PDF has without naming it: the organisation that runs the installation, from the letterhead settings of the server (name, address, phone, website, and
    /// contact: phone and website together), so a layout may print <c>{{site.name}}</c>.</summary>
    public const string Site = "site";

    public static JsonArray SiteRow(IConfiguration configuration)
    {
        var head = PEMS.Web.Services.LetterheadSettings.From(configuration);
        return [new JsonObject { ["name"] = head.CompanyName, ["address"] = head.Address, ["phone"] = head.Phone, ["website"] = head.Website,
            ["contact"] = string.Join("  ", new[] { head.Phone, head.Website }.Where(v => !string.IsNullOrWhiteSpace(v))) }];
    }

    public static bool IsSource(JsonNode? spec) => spec is JsonObject o && o["source"] is not null;

    public static void Check(JsonObject spec, string at, List<DefinitionFieldError> errors)
    {
        foreach (var p in spec) if (!Properties.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of a source dataset."));
        if (!Slug.IsValid(EntityJson.Str(spec["source"]))) errors.Add(new($"{at}/source", "required", "Def_Err_Required", "source is the key of a grid data source."));
        if (spec["args"] is { } args && (args is not JsonObject given || given.Any(a => !RecordSql.IsName(a.Key) || EntityJson.Str(a.Value) is not { } text
                || !(text.StartsWith("param:", StringComparison.Ordinal) && text.TrimEnd('?').Length > 6 || text.StartsWith("literal:", StringComparison.Ordinal)))))
            errors.Add(new($"{at}/args", "wrong-type", "Def_Err_Type", "args maps a filter of the source to param:name, param:name? or literal:text."));
        if (spec["required"] is { } required && !(required is JsonValue v && v.TryGetValue<bool>(out _))) errors.Add(new($"{at}/required", "wrong-type", "Def_Err_Type", "required is true or false."));
    }

    /// <summary>The rows of the dataset as JSON; another status than ok when the user may not read it, a needed argument is missing, or a required dataset has no row.</summary>
    public static async Task<(DataStatus Status, JsonArray Rows)> ReadAsync(DataSourceExecutor executor, JsonObject spec, IReadOnlyDictionary<string, string?> query, string culture, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct)
    {
        var rows = new JsonArray();
        if (EntityJson.Str(spec["source"]) is not { } source || RowsPipelineProvider.Filters(spec["args"] as JsonObject, query) is not { } filters) return (DataStatus.NotFound, rows);
        for (var page = 1; ; page++)
        {
            var asked = filters.Append(new("pageSize", PEMS.Application.Grids.GridRequest.MaxPageSize.ToString(CultureInfo.InvariantCulture))).Append(new("page", page.ToString(CultureInfo.InvariantCulture)));
            var result = await executor.QueryAsync(source, asked, culture, roles, userName, ct: ct);
            if (result.Status != DataStatus.Ok || result.Items is not { } items) return (result.Status == DataStatus.Ok ? DataStatus.Invalid : result.Status, []);
            if (result.Total > MaxRows) return (DataStatus.Invalid, []);   // SCRUM-1384: the rows of a sheet or a layout are held, so more is refused, never cut
            foreach (var item in items) rows.Add(JsonSerializer.SerializeToNode(item, Web));
            if (items.Count == 0 || rows.Count >= result.Total) break;
        }
        return rows.Count == 0 && spec["required"] is JsonValue v && v.TryGetValue<bool>(out var required) && required ? (DataStatus.NotFound, rows) : (DataStatus.Ok, rows);
    }
}

/// <summary>The data source provider <c>workbook</c> (see the head of the file).</summary>
public sealed class WorkbookProvider : IDataSourceProvider
{
    public const string ProviderKey = "workbook";
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const int MaxSheets = 20, MaxColumns = 60, MaxCells = 200;
    private static readonly Assembly Shipped = typeof(PEMSDbContext).Assembly;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:workbook"), SheetProperties = CatalogInputs.Of("source:workbook.sheet"), ColumnProperties = CatalogInputs.Of("source:workbook.column");
    private static readonly Regex CellName = new("^[A-Z]{1,3}[1-9][0-9]{0,5}$", RegexOptions.Compiled), RangeName = new("^[A-Z]{1,3}[1-9][0-9]{0,5}:[A-Z]{1,3}[1-9][0-9]{0,5}$", RegexOptions.Compiled);
    private static readonly Regex IsoDate = new(@"^\d{4}-\d{2}-\d{2}(T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?)?$", RegexOptions.Compiled);

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>A file has no choices; it is read through <c>GET /x/{key}</c>.</summary>
    public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldOption>>([]);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        void Known(JsonObject o, CatalogInputs inputs, string at) { foreach (var p in o) if (!inputs.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of a workbook.")); }
        if (parameters is null) { errors.Add(new("/datasets", "required", "Def_Err_Required", "datasets is required.")); return errors; }
        Known(parameters, Properties, "");
        var datasets = parameters["datasets"] as JsonObject ?? [];
        if (datasets.Count == 0) errors.Add(new("/datasets", "required", "Def_Err_Required", "datasets names the grid data sources of the file."));
        foreach (var (name, spec) in datasets)
            if (spec is JsonObject o) FileDatasets.Check(o, "/datasets/" + name, errors);
            else errors.Add(new("/datasets/" + name, "wrong-type", "Def_Err_Type", "A dataset is { source, args, required }."));
        if (parameters["template"] is null == parameters["sheets"] is null) errors.Add(new("/sheets", "required", "Def_Err_Required", "A workbook has sheets, or a template with cells."));
        if (parameters["template"] is { } template)
        {
            if (EntityJson.Str(template) is not { } file || !SeedFiles.Names().Contains(file, StringComparer.Ordinal)) errors.Add(new("/template", "unknown-file", "Def_Err_Type", "template is a file shipped in Definitions/Data."));
            if (parameters["cells"] is not JsonObject cells || cells.Count is 0 or > MaxCells || cells.Any(c => !CellName.IsMatch(c.Key) || EntityJson.Str(c.Value) is null))
                errors.Add(new("/cells", "wrong-type", "Def_Err_Type", $"cells maps 1 to {MaxCells} cells (B7) to a text with {{{{dataset.field}}}}."));
            if (parameters["clear"] is { } clear && (clear is not JsonArray ranges || ranges.Any(r => EntityJson.Str(r) is not { } range || !RangeName.IsMatch(range)))) errors.Add(new("/clear", "wrong-type", "Def_Err_Type", "clear is a list of ranges (D10:F35)."));
        }
        if (parameters["sheets"] is { } sheetsNode)
        {
            if (sheetsNode is not JsonArray { Count: > 0 and <= MaxSheets } sheets) { errors.Add(new("/sheets", "wrong-type", "Def_Err_Type", $"sheets is a list of 1 to {MaxSheets} sheets.")); return errors; }
            for (var i = 0; i < sheets.Count; i++)
            {
                var at = $"/sheets/{i}";
                if (sheets[i] is not JsonObject sheet) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A sheet is { key, name, dataset, columns }.")); continue; }
                Known(sheet, SheetProperties, at);
                if (sheet["name"] is null) errors.Add(new(at + "/name", "required", "Def_Err_Required", "A sheet has a name in fa and en.")); else DataSourceDefinitionKind.CheckLabel(sheet["name"], at + "/name", errors);
                if (EntityJson.Str(sheet["dataset"]) is not { } dataset || !datasets.ContainsKey(dataset)) errors.Add(new(at + "/dataset", "unknown-dataset", "Def_Err_UnknownField", "A sheet names one of the datasets."));
                if (sheet["columns"] is not JsonArray { Count: > 0 and <= MaxColumns } columns) { errors.Add(new(at + "/columns", "required", "Def_Err_Required", $"columns is a list of 1 to {MaxColumns} columns.")); continue; }
                for (var c = 0; c < columns.Count; c++)
                {
                    if (columns[c] is not JsonObject column || !RecordSql.IsName(EntityJson.Str(column["field"]))) { errors.Add(new($"{at}/columns/{c}/field", "required", "Def_Err_Required", "A column names its field.")); continue; }
                    Known(column, ColumnProperties, $"{at}/columns/{c}");
                    DataSourceDefinitionKind.CheckLabel(column["header"], $"{at}/columns/{c}/header", errors);
                }
            }
        }
        return errors;
    }

    /// <summary>The sheets the request asks for: the one whose key is <paramref name="asked"/>, else all of them.</summary>
    public static IReadOnlyList<JsonObject> Chosen(JsonArray sheets, string? asked)
    {
        var all = sheets.OfType<JsonObject>().ToList();
        var one = string.IsNullOrWhiteSpace(asked) ? [] : all.Where(s => string.Equals(EntityJson.Str(s["key"]), asked, StringComparison.OrdinalIgnoreCase)).ToList();
        return one.Count > 0 ? one : all;
    }

    /// <summary>The file of the parameters for one request; another status than ok when a dataset cannot be read.</summary>
    public static async Task<(DataStatus Status, byte[] Bytes, string FileName)> RunAsync(DataSourceExecutor executor, JsonObject parameters, IReadOnlyDictionary<string, string?> query, CultureInfo culture,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var sheets = parameters["sheets"] is JsonArray list ? Chosen(list, EntityJson.Str(parameters["sheetParam"]) is { } name ? query.GetValueOrDefault(name) : null) : null;
        var needed = sheets?.Select(s => EntityJson.Str(s["dataset"])).ToHashSet(StringComparer.Ordinal);
        var data = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        foreach (var (key, spec) in parameters["datasets"] as JsonObject ?? [])
        {
            if (spec is not JsonObject dataset || needed?.Contains(key) == false) continue;
            var (status, rows) = await FileDatasets.ReadAsync(executor, dataset, query, culture.TwoLetterISOLanguageName, roles, userName, ct);
            if (status != DataStatus.Ok) return (status, [], "");
            data[key] = rows;
        }
        var bytes = sheets is not null ? Sheets(sheets, data, culture) : Filled(parameters, data, culture);
        var file = Regex.Replace(PdfLayoutRenderer.FillText(EntityJson.Str(parameters["fileName"]) ?? "", Named(data, parameters["sheets"] as JsonArray, sheets, DateTime.Now), culture), @"[^\w.\- ]", "_");
        return (DataStatus.Ok, bytes, (string.IsNullOrWhiteSpace(file) ? "workbook" : file) + ".xlsx");
    }

    /// <summary>
    /// SCRUM-1070: the datasets a file name may read: those of the workbook, and <c>file</c> with <c>sheet</c> (the key of the one sheet asked for, else <c>all</c>) and <c>date</c> (the day as
    /// yyyyMMdd), unless the workbook has a dataset of that name.
    /// </summary>
    public static IReadOnlyDictionary<string, JsonArray> Named(IReadOnlyDictionary<string, JsonArray> data, JsonArray? all, IReadOnlyList<JsonObject>? chosen, DateTime now)
    {
        if (data.ContainsKey("file")) return data;
        var one = chosen is { Count: 1 } && all is { Count: > 1 } ? EntityJson.Str(chosen[0]["key"]) : null;
        return new Dictionary<string, JsonArray>(data, StringComparer.Ordinal)
            { ["file"] = new JsonArray(new JsonObject { ["sheet"] = one ?? "all", ["date"] = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) }) };
    }

    /// <summary>A workbook with one sheet per entry, in the look of the list exports; the sheets run right to left for a right-to-left language.</summary>
    public static byte[] Sheets(IReadOnlyList<JsonObject> sheets, IReadOnlyDictionary<string, JsonArray> data, CultureInfo culture)
    {
        using var workbook = new XLWorkbook();
        foreach (var sheet in sheets)
        {
            var columns = (sheet["columns"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            var page = workbook.Worksheets.Add(SheetName(Text(sheet["name"], culture), workbook));
            page.AddStyledHeaderRow(columns.Select(c => Text(c["header"], culture)).ToArray());
            var line = 2;
            foreach (var row in (data.GetValueOrDefault(EntityJson.Str(sheet["dataset"]) ?? "") ?? []).OfType<JsonObject>())
            {
                for (var c = 0; c < columns.Count; c++) Write(page.Cell(line, c + 1), row[EntityJson.Str(columns[c]["field"])!]);
                line++;
            }
            page.FinalizeExportSheet();
            page.RightToLeft = culture.TextInfo.IsRightToLeft;
        }
        return Saved(workbook);
    }

    /// <summary>The shipped template with the named cells written.</summary>
    public static byte[] Filled(JsonObject parameters, IReadOnlyDictionary<string, JsonArray> data, CultureInfo culture)
    {
        using var stream = Shipped.GetManifestResourceStream(SeedFiles.Prefix + EntityJson.Str(parameters["template"])) ?? throw new InvalidOperationException("The template of the workbook is not shipped.");
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheets.First();
        foreach (var range in EntityJson.Names(parameters["clear"])) foreach (var cell in sheet.Range(range).Cells()) cell.Clear(XLClearOptions.Contents);
        foreach (var (cell, text) in parameters["cells"] as JsonObject ?? []) sheet.Cell(cell).SetValue(PdfLayoutRenderer.FillText(EntityJson.Str(text) ?? "", data, culture));
        return Saved(workbook);
    }

    private static byte[] Saved(XLWorkbook workbook)
    {
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static string Text(JsonNode? node, CultureInfo culture) => node is JsonObject o ? o.Deserialize<TranslatableText>(PemsJson.Options)?.Resolve(culture) ?? "" : EntityJson.Str(node) ?? "";

    /// <summary>A sheet name Excel takes: at most 31 characters, none of []:*?/\, once in the file.</summary>
    private static string SheetName(string text, XLWorkbook workbook)
    {
        var clean = new string(text.Where(c => !"[]:*?/\\".Contains(c)).ToArray()).Trim();
        if (clean.Length > 31) clean = clean[..31];
        return clean.Length > 0 && !workbook.Worksheets.Contains(clean) ? clean : "Sheet " + (workbook.Worksheets.Count + 1).ToString(CultureInfo.InvariantCulture);
    }

    private static void Write(IXLCell cell, JsonNode? node)
    {
        if (node is not JsonValue value) return;
        if (value.TryGetValue<bool>(out var flag)) cell.SetValue(flag ? "✓" : "");
        else if (value.GetValueKind() == JsonValueKind.Number) cell.SetValue(double.Parse(value.ToJsonString(), CultureInfo.InvariantCulture));
        else if (value.TryGetValue<DateTime>(out var date) && IsoDate.IsMatch(value.ToString()) || value.TryGetValue<string>(out var text) && IsoDate.IsMatch(text) && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            cell.SetValue(date);
            cell.Style.DateFormat.Format = "yyyy-mm-dd";
        }
        else cell.SetValue(value.ToString());
    }
}
