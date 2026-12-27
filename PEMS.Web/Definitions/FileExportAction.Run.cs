using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// the run of file.export: the name of the file, the columns the user may read, then the rows a page at a time
public sealed partial class FileExportAction
{
    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var key = Str(p?["dataSource"]);
        var format = Str(p?["format"]);
        var columns = (p?["columns"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        if (key is null || format is null || columns.Count == 0) return ActionOutcome.NotSetUp;
        var maxRows = WholeNumber(p?["maxRows"]) ?? format switch { "pdf" => DefaultMaxRows, "xlsx" => ExportFiles.SheetRows, _ => int.MaxValue };

        using var scope = ActionScope.Open(scopes);
        var data = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
        var culture = CultureInfo.GetCultureInfo(invocation.Culture);
        var narrowing = invocation.Values.Where(v => v.Key is not ("page" or "pageSize")).ToList();

        // the file is named after the record it is about
        string? named = null;
        if (p?["fileNameFrom"] is JsonObject nameFrom && Str(nameFrom["dataSource"]) is { } fromKey && Str(nameFrom["field"]) is { } fromField)
        {
            var head = await data.QueryAsync(fromKey, Page(narrowing, 1, 1), invocation.Culture, invocation.Roles, invocation.UserName, ct: ct);
            if (head.Status != DataStatus.Ok || head.Items is not { Count: > 0 } found) return ActionOutcome.Refused(RefusalTexts.Gone);
            named = NameOf(found[0], fromField, Str(nameFrom["suffix"]));
        }

        // without the columns the user may not read
        if (scope.ServiceProvider.GetService<HiddenFields>() is { } unreadable && await unreadable.OfAsync(key, invocation.Roles, ct) is { Count: > 0 } hidden)
            columns.RemoveAll(c => Str(c["field"]) is { } field && hidden.Contains(field));
        if (columns.Count == 0)
            return ActionOutcome.Refused(Msg("You may not read any column of this export.", "اجازه خواندن هیچ ستونی از این خروجی را ندارید."));
        var headers = columns.Select(c => c["header"]?.Deserialize<TranslatableText>(PemsJson.Options)?.Resolve(culture) ?? Str(c["field"])!).ToList();
        ActionOutcome? refused = null;
        var pages = PagesAsync(data, key, invocation, narrowing, columns, culture, maxRows, no => refused = no, ct);
        Stream content;
        if (format == "pdf")   // the pages of a PDF are laid out together, so its rows are held (maxRows)
        {
            var rows = new List<IReadOnlyList<string>>();
            await foreach (var page in pages) rows.AddRange(page);
            var landscape = !IsYesNo(p?["landscape"]) || On(p?["landscape"]);
            var title = p?["title"]?.Deserialize<TranslatableText>(PemsJson.Options)?.Resolve(culture);
            content = new MemoryStream(refused is null ? Pdf(title, headers, rows, culture.TextInfo.IsRightToLeft, landscape) : []);
        }
        else content = await SheetAsync(format, headers, pages, culture.TextInfo.IsRightToLeft);
        if (refused is not null) { await content.DisposeAsync(); return refused; }
        content.Position = 0;
        var date = Clock.Now.ToString(Str(p?["dateFormat"]) ?? "yyyyMMdd", CultureInfo.InvariantCulture);
        named ??= (Str(p?["fileName"]) ?? "export") + (Str(p?["dateSeparator"]) ?? "-") + date;
        var contentType = format switch
        {
            "csv" => "text/csv; charset=utf-8",
            "pdf" => "application/pdf",
            _ => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        };
        return ActionOutcome.Download(new FileResult(content, $"{named}.{format}", contentType));
    }

    /// <summary>The name of the file from a field of the record it is about; null when the field is empty.</summary>
    private static string? NameOf(object record, string field, string? suffix)
    {
        var held = (JsonSerializer.SerializeToNode(record, Web) as JsonObject)?[field];
        var value = held is JsonValue v && v.TryGetValue<string>(out var s) ? s : held?.ToJsonString().Trim('"');
        return string.IsNullOrWhiteSpace(value) ? null : FileNamePart(value) + (suffix ?? "");
    }

    /// <summary>The rows written into a temporary file as they come, as csv or xlsx.</summary>
    private static async Task<Stream> SheetAsync(string format, List<string> headers, IAsyncEnumerable<List<IReadOnlyList<string>>> pages, bool rtl)
    {
        var content = ExportFiles.Temporary();
        try
        {
            if (format == "csv") await ExportFiles.CsvAsync(content, headers, pages);
            else await ExportFiles.XlsxAsync(content, headers, pages, rtl);
        }
        catch { await content.DisposeAsync(); throw; }
        return content;
    }

    /// <summary>The query of one page of a data source.</summary>
    private static IEnumerable<KeyValuePair<string, string?>> Page(IEnumerable<KeyValuePair<string, string?>> narrowing, int page, int size)
        => narrowing.Append(new("page", page.ToString(CultureInfo.InvariantCulture))).Append(new("pageSize", size.ToString(CultureInfo.InvariantCulture)));

    /// <summary>
    /// The cells of the rows, a page of the data source at a time; when the source is refused, or holds more rows than <paramref name="maxRows"/>,
    /// <paramref name="refuse"/> is told and there are no more pages.
    /// </summary>
    private static async IAsyncEnumerable<List<IReadOnlyList<string>>> PagesAsync(DataSourceExecutor data, string key, ActionInvocation invocation,
        List<KeyValuePair<string, string?>> narrowing, List<JsonObject> columns, CultureInfo culture, int maxRows, Action<ActionOutcome> refuse,
        [EnumeratorCancellation] CancellationToken ct)
    {
        const int size = PEMS.Application.Grids.GridRequest.MaxPageSize;
        static string Number(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
        for (var page = 1; ; page++)
        {
            var result = await data.QueryAsync(key, Page(narrowing, page, size), invocation.Culture, invocation.Roles, invocation.UserName, ct: ct);
            var refused = result.Status switch
            {
                DataStatus.NotFound => Msg("The data is not set up.", "منبع داده درست تنظیم نشده است."),
                DataStatus.Forbidden => RefusalTexts.NotPermitted,
                DataStatus.Invalid => TranslatableText.Literal(result.Error ?? "The request is not valid."),
                // a filter that matches more rows than maxRows is refused, never cut silently
                _ when result.Total > maxRows => Msg(
                    $"Export limited to {Number(maxRows)} rows; the current filter matches {Number(result.Total)}. Narrow the filter and try again.",
                    $"خروجی حداکثر {Number(maxRows)} ردیف است؛ فیلتر فعلی {Number(result.Total)} ردیف را شامل می‌شود. "
                        + "فیلتر را محدودتر کنید و دوباره تلاش کنید."),
                _ => null,
            };
            if (refused is not null) { refuse(ActionOutcome.Refused(refused)); yield break; }
            var items = result.Items ?? [];
            yield return items.Select(item =>
            {
                var node = JsonSerializer.SerializeToNode(item, Web) as JsonObject ?? [];
                return (IReadOnlyList<string>)columns.Select(c => CellText(node[Str(c["field"])!], culture, Str(c["format"]))).ToList();
            }).ToList();
            if (items.Count < size || page * size >= result.Total) yield break;
        }
    }
}
