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

// Files made from the rows of grid data sources, served by GET /x/{key} like the PDF layouts. a dataset of a file: "datasets". The provider pdf takes the same
// dataset. the provider workbook, an Excel file of several sheets, or a shipped form filled in.

/// <summary>The datasets of a file that are grid data sources.</summary>
public static class FileDatasets
{
    public const int MaxRows = 50_000;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:file.dataset");

    /// <summary>The dataset every PDF has without naming it: the organisation that runs the installation, from the letterhead settings of the server (name,
    /// address, phone, website, and contact: phone and website together), so a layout may print <c>{{site.name}}</c>.</summary>
    public const string Site = "site";

    public static JsonArray SiteRow(IConfiguration configuration)
    {
        var head = PEMS.Web.Services.LetterheadSettings.From(configuration);
        return [new JsonObject { ["name"] = head.CompanyName, ["address"] = head.Address, ["phone"] = head.Phone, ["website"] = head.Website,
            ["contact"] = string.Join("  ", new[] { head.Phone, head.Website }.Where(v => !string.IsNullOrWhiteSpace(v))) }];
    }

    /// <summary>The checks of <c>datasets</c>, by name.</summary>
    public static void Check(JsonObject datasets, List<DefinitionFieldError> errors)
    {
        foreach (var (name, spec) in datasets)
            if (spec is JsonObject o) Check(o, "/datasets/" + name, errors);
            else errors.WrongType("/datasets/" + name, "A dataset is { source, args, required }.");
    }

    private static void Check(JsonObject spec, string at, List<DefinitionFieldError> errors)
    {
        errors.ExpectOnly(spec, Properties, at, "a setting of a source dataset");
        if (!IsSlug(spec["source"])) errors.Required($"{at}/source", "source is the key of a grid data source.");
        errors.Expect(spec["args"], args => IsSourceArgs(args)
            && args.AsObject().All(a => RecordSql.IsName(a.Key)), $"{at}/args", "args maps a filter of the source to param:name, param:name? or literal:text.");
        errors.Expect(spec["required"], IsYesNo, $"{at}/required", "required is true or false.");
    }

    /// <summary>The rows of the dataset as JSON; another status than ok when the user may not read it, a needed argument is missing, or a required dataset has
    /// no row.</summary>
    public static async Task<(DataStatus Status, JsonArray Rows)> ReadAsync(IServiceProvider services, JsonObject spec, DataSourceRequest request,
        CancellationToken ct)
    {
        var executor = services.GetRequiredService<DataSourceExecutor>();
        var rows = new JsonArray();
        if (Str(spec["source"]) is not { } source
            || RowsPipelineProvider.Filters(spec["args"] as JsonObject, request.Query ?? new Dictionary<string, string?>()) is not { } filters)
            return (DataStatus.NotFound, rows);
        for (var page = 1; ; page++)
        {
            var asked = filters.Append(new("pageSize", PEMS.Application.Grids.GridRequest.MaxPageSize.ToString(CultureInfo.InvariantCulture)))
                .Append(new("page", page.ToString(CultureInfo.InvariantCulture)));
            var result = await executor.QueryAsync(source, asked, request.Culture, request.Roles, request.UserName, ct: ct);
            if (result.Status != DataStatus.Ok || result.Items is not { } items)
                return (result.Status == DataStatus.Ok ? DataStatus.Invalid : result.Status, []);
            if (result.Total > MaxRows) return (DataStatus.Invalid, []);   // the rows of a sheet or a layout are held, so more is refused, never cut
            foreach (var item in items) rows.Add(JsonSerializer.SerializeToNode(item, Web));
            if (items.Count == 0 || rows.Count >= result.Total) break;
        }
        return rows.Count == 0 && On(spec["required"]) ? (DataStatus.NotFound, rows) : (DataStatus.Ok, rows);
    }
}

/// <summary>The data source provider <c>workbook</c> (see the head of the file).</summary>
public sealed class WorkbookProvider() : DefinitionHandler(ProviderKey), IFileSource
{
    public const string ProviderKey = "workbook";
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const int MaxSheets = 20, MaxColumns = 60, MaxCells = 200;
    private static readonly Assembly Shipped = typeof(PEMSDbContext).Assembly;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:workbook"), SheetProperties = CatalogInputs.Of("source:workbook.sheet"),
        ColumnProperties = CatalogInputs.Of("source:workbook.column");
    private static readonly Regex CellName = new("^[A-Z]{1,3}[1-9][0-9]{0,5}$", RegexOptions.Compiled),
        RangeName = new("^[A-Z]{1,3}[1-9][0-9]{0,5}:[A-Z]{1,3}[1-9][0-9]{0,5}$", RegexOptions.Compiled);
    private static readonly Regex IsoDate = new(@"^\d{4}-\d{2}-\d{2}(T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?)?$", RegexOptions.Compiled);

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters is null) { errors.Required("/datasets", "datasets is required."); return; }
        Known(parameters, Properties, "", errors);
        var datasets = parameters["datasets"] as JsonObject ?? [];
        if (datasets.Count == 0) errors.Required("/datasets", "datasets names the grid data sources of the file.");
        FileDatasets.Check(datasets, errors);
        if (parameters["template"] is null == parameters["sheets"] is null) errors.Required("/sheets", "A workbook has sheets, or a template with cells.");
        if (parameters["template"] is { } template)
        {
            if (Str(template) is not { } file || !SeedFiles.Names().Contains(file, StringComparer.Ordinal))
                errors.Add(new("/template", "unknown-file", "Def_Err_Type", "template is a file shipped in Definitions/Data."));
            if (parameters["cells"] is not JsonObject cells || cells.Count is 0 or > MaxCells
                || cells.Any(c => !CellName.IsMatch(c.Key) || Str(c.Value) is null))
                errors.WrongType("/cells", $"cells maps 1 to {MaxCells} cells (B7) to a text with {{{{dataset.field}}}}.");
            if (parameters["clear"] is { } clear && (clear is not JsonArray ranges || ranges.Any(r => Str(r) is not { } range || !RangeName.IsMatch(range))))
                errors.WrongType("/clear", "clear is a list of ranges (D10:F35).");
        }
        if (parameters["sheets"] is not { } sheetsNode) return;
        if (sheetsNode is not JsonArray { Count: > 0 and <= MaxSheets } sheets)
            { errors.WrongType("/sheets", $"sheets is a list of 1 to {MaxSheets} sheets."); return; }
        foreach (var (sheet, at) in errors.EachObject(sheets, "/sheets", "A sheet is { key, name, dataset, columns }."))
            CheckSheet(sheet, at, datasets, errors);
    }

    private static void Known(JsonObject o, CatalogInputs inputs, string at, List<DefinitionFieldError> errors)
        => errors.ExpectOnly(o, inputs, at, "a setting of a workbook");

    private static void CheckSheet(JsonObject sheet, string at, JsonObject datasets, List<DefinitionFieldError> errors)
    {
        Known(sheet, SheetProperties, at, errors);
        if (sheet["name"] is null) errors.Required(at + "/name", "A sheet has a name in fa and en.");
        else DataSourceDefinitionPart.CheckLabel(sheet["name"], at + "/name", errors);
        if (Str(sheet["dataset"]) is not { } dataset || !datasets.ContainsKey(dataset))
            errors.Add(new(at + "/dataset", "unknown-dataset", "Def_Err_UnknownField", "A sheet names one of the datasets."));
        if (sheet["columns"] is not JsonArray { Count: > 0 and <= MaxColumns } columns)
            { errors.Required(at + "/columns", $"columns is a list of 1 to {MaxColumns} columns."); return; }
        for (var c = 0; c < columns.Count; c++)
        {
            if (columns[c] is not JsonObject column || !RecordSql.IsName(Str(column["field"])))
                { errors.Required($"{at}/columns/{c}/field", "A column names its field."); continue; }
            Known(column, ColumnProperties, $"{at}/columns/{c}", errors);
            DataSourceDefinitionPart.CheckLabel(column["header"], $"{at}/columns/{c}/header", errors);
        }
    }

    /// <summary>The sheets the request asks for: the one whose key is <paramref name="asked"/>, else all of them.</summary>
    public static IReadOnlyList<JsonObject> Chosen(JsonArray sheets, string? asked)
    {
        var all = sheets.OfType<JsonObject>().ToList();
        var one = string.IsNullOrWhiteSpace(asked) ? [] : all.Where(s => string.Equals(Str(s["key"]), asked, StringComparison.OrdinalIgnoreCase)).ToList();
        return one.Count > 0 ? one : all;
    }

    /// <summary>The file of the parameters for one request; another status than ok when a dataset cannot be read.</summary>
    public async Task<FileReply> ReplyAsync(IServiceProvider services, JsonObject parameters, DataSourceRequest request, CancellationToken ct)
    {
        var query = new Dictionary<string, string?>(request.Query ?? new Dictionary<string, string?>(), StringComparer.OrdinalIgnoreCase);
        var culture = CultureInfo.CurrentUICulture;
        var sheets = parameters["sheets"] is JsonArray list ? Chosen(list, Str(parameters["sheetParam"]) is { } name ? query.GetValueOrDefault(name) : null)
            : null;
        var needed = sheets?.Select(s => Str(s["dataset"])).ToHashSet(StringComparer.Ordinal);
        var data = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        foreach (var (key, spec) in parameters["datasets"] as JsonObject ?? [])
        {
            if (spec is not JsonObject dataset || needed?.Contains(key) == false) continue;
            var (status, rows) = await FileDatasets.ReadAsync(services, dataset, request with { Query = query }, ct);
            if (status != DataStatus.Ok) return new(status);
            data[key] = rows;
        }
        var bytes = sheets is not null ? Sheets(sheets, data, culture) : Filled(parameters, data, culture);
        var file = Regex.Replace(PdfLayoutRenderer.FillText(Str(parameters["fileName"])
            ?? "", Named(data, parameters["sheets"] as JsonArray, sheets, Clock.Now), culture), @"[^\w.\- ]", "_");
        return new() { File = new(bytes, ContentType, (string.IsNullOrWhiteSpace(file) ? "workbook" : file) + ".xlsx") };
    }

    /// <summary>The datasets a file name may read: those of the workbook, and <c>file</c> with <c>sheet</c> (the key of the one sheet asked for, else
    /// <c>all</c>) and <c>date</c> (the day as yyyyMMdd), unless the workbook has a dataset of that name.</summary>
    public static IReadOnlyDictionary<string, JsonArray> Named(IReadOnlyDictionary<string, JsonArray> data, JsonArray? all, IReadOnlyList<JsonObject>? chosen,
        DateTime now)
    {
        if (data.ContainsKey("file")) return data;
        var one = chosen is { Count: 1 } && all is { Count: > 1 } ? Str(chosen[0]["key"]) : null;
        return new Dictionary<string, JsonArray>(data, StringComparer.Ordinal)
            { ["file"] = new JsonArray(new JsonObject { ["sheet"] = one ?? "all", ["date"] = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) }) };
    }

    /// <summary>A workbook with one sheet per entry, in the look of the list exports; the sheets run right to left for a right-to-left language.</summary>
    public static byte[] Sheets(IReadOnlyList<JsonObject> sheets, IReadOnlyDictionary<string, JsonArray> data, CultureInfo culture)
    {
        using var workbook = new XLWorkbook();
        foreach (var sheet in sheets)
        {
            var columns = Objects(sheet["columns"]).ToList();
            var page = workbook.Worksheets.Add(SheetName(Text(sheet["name"], culture), workbook));
            for (var c = 0; c < columns.Count; c++) page.Cell(1, c + 1).Value = Text(columns[c]["header"], culture);
            if (columns.Count > 0) HeaderLook(page.Range(1, 1, 1, columns.Count).Style);
            var line = 2;
            foreach (var row in (data.GetValueOrDefault(Str(sheet["dataset"]) ?? "") ?? []).OfType<JsonObject>())
            {
                for (var c = 0; c < columns.Count; c++) Write(page.Cell(line, c + 1), row[Str(columns[c]["field"])!]);
                line++;
            }
            page.Columns().AdjustToContents();
            page.SheetView.FreezeRows(1);
            page.RightToLeft = culture.TextInfo.IsRightToLeft;
        }
        return Saved(workbook);

        static void HeaderLook(IXLStyle style)
        {
            style.Font.Bold = true;
            style.Font.FontColor = XLColor.White;
            style.Fill.BackgroundColor = XLColor.FromHtml("#1F4E78");
        }
    }

    /// <summary>The shipped template with the named cells written.</summary>
    public static byte[] Filled(JsonObject parameters, IReadOnlyDictionary<string, JsonArray> data, CultureInfo culture)
    {
        using var stream = Shipped.GetManifestResourceStream(SeedFiles.Prefix + Str(parameters["template"]))
            ?? throw new InvalidOperationException("The template of the workbook is not shipped.");
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheets.First();
        foreach (var range in EntityJson.Names(parameters["clear"])) foreach (var cell in sheet.Range(range).Cells()) cell.Clear(XLClearOptions.Contents);
        foreach (var (cell, text) in parameters["cells"] as JsonObject ?? [])
            sheet.Cell(cell).SetValue(PdfLayoutRenderer.FillText(Str(text) ?? "", data, culture));
        return Saved(workbook);
    }

    private static byte[] Saved(XLWorkbook workbook)
    {
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static string Text(JsonNode? node, CultureInfo culture) => node is JsonObject o
        ? o.Deserialize<TranslatableText>(PemsJson.Options)?.Resolve(culture) ?? "" : Str(node) ?? "";

    private static string SheetName(string text, XLWorkbook workbook)
    {
        var clean = new string(text.Where(c => !"[]:*?/\\".Contains(c)).ToArray()).Trim();
        if (clean.Length > 31) clean = clean[..31];
        return clean.Length > 0 && !workbook.Worksheets.Contains(clean) ? clean
            : "Sheet " + (workbook.Worksheets.Count + 1).ToString(CultureInfo.InvariantCulture);
    }

    private static void Write(IXLCell cell, JsonNode? node)
    {
        if (node is not JsonValue value) return;
        if (value.TryGetValue<bool>(out var flag)) cell.SetValue(flag ? "✓" : "");
        else if (value.GetValueKind() == JsonValueKind.Number) cell.SetValue(double.Parse(value.ToJsonString(), CultureInfo.InvariantCulture));
        else if (value.TryGetValue<DateTime>(out var date) && IsoDate.IsMatch(value.ToString()) || value.TryGetValue<string>(out var text)
            && IsoDate.IsMatch(text) && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            cell.SetValue(date);
            cell.Style.DateFormat.Format = "yyyy-mm-dd";
        }
        else cell.SetValue(value.ToString());
    }
}
