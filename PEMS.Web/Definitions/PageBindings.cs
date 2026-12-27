using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>One render of a page as its parts see it: the request, the app the page belongs to, the language, the roots of its expressions, the problems found,
/// and the part being written.</summary>
internal sealed record PageRender(PipelineRequest Request, string AppKey, CultureInfo Culture, ExpressionContext Expressions, List<string> Problems,
    CancellationToken Ct)
{
    public string Id { get; init; } = "?";

    /// <summary>Records what is wrong with the part; a problem hides the part, it never breaks the page.</summary>
    public void Problem(string text) => Problems.Add($"Instance \"{Id}\": {text}");
}

/// <summary>
/// The <c>bindings</c> of a page part: options that come from the rows of a grid data source, read through the same resolve and authorize steps as the grid
/// (the user's permission and the row rules apply). Every binding has a <c>source</c> (<c>/d/key</c>, with the filters of the page:
/// <c>/d/key?f.id={{params.id|url}}</c>) and shows all its rows, or the first ones when it names <c>top</c>. An answer of false or null means not allowed or
/// invalid: the part is hidden.
/// </summary>
internal sealed partial class PageBindings(DataSourceExecutor? data, FormOptionsHydrator? lists)
{
    [GeneratedRegex(@"\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Field();

    /// <summary>Feeds the options of a part from its bindings, but for <c>record</c> and <c>each</c>, which decide how often the part is written.</summary>
    public async Task<bool> ApplyAsync(PageRender part, JsonObject bindings, JsonObject options, bool searches)
    {
        if (bindings["filterOptions"] is JsonArray choices
            && await PageFilterChoices.ApplyAsync(data, lists, choices, options, part.Request with { AppKey = part.AppKey }, searches, part.Ct) is { } refused)
        {
            part.Problem(refused);
            return false;
        }
        (string Name, Func<PageRender, JsonObject, JsonObject, Task<bool>> Apply)[] kinds =
        [
            ("chart", ChartAsync), ("steps", StepsAsync), ("navItems", NavItemsAsync), ("threadItems", ThreadItemsAsync), ("matrix", MatrixAsync),
                ("diagram", DiagramAsync),
            ("workflowActions", WorkflowActionsAsync), ("workflowHistory", WorkflowHistoryAsync), ("fill", FillAsync),
        ];
        foreach (var (name, apply) in kinds)
            if (bindings[name] is JsonObject binding && !await apply(part, binding, options)) return false;
        return true;
    }

    /// <summary>
    /// options a source works out in the words of the component: <c>{ "source": "/d/key", "into": "items" }</c> puts every row into that list option, without
    /// <c>into</c> the properties of the first row are the options (of a state bar: its marks and its notice). What the page writes itself stays.
    /// </summary>
    private async Task<bool> FillAsync(PageRender part, JsonObject fill, JsonObject options)
    {
        var into = Text(fill, "into");
        if (await RowsAsync(part, fill, "fill", into is null ? 1 : Top(fill)) is not { } rows) return false;
        if (into is not null)
        {
            foreach (var row in rows)   // what a row leaves empty is an option that is not given
                foreach (var name in row.Where(p => p.Value is null).Select(p => p.Key).ToList()) row.Remove(name);
            options[into] = new JsonArray(rows.Select(r => (JsonNode?)r).ToArray());
        }
        else
            foreach (var (name, value) in rows.FirstOrDefault() ?? [])
                if (value is not null && !options.ContainsKey(name)) options[name] = value.DeepClone();
        return true;
    }

    /// <summary>
    /// The record a details part shows: <c>{ "source": "/d/key", "idField": "workOrderId", "id": "{{params.id}}" }</c> reads one row, <c>"first": true</c> the
    /// first row of the source (a one-object read operation has no id). Every value is text. No row means the record was not found or the request names none.
    /// </summary>
    public async Task<(bool Allowed, JsonObject? Row)> RecordAsync(PageRender part, JsonObject record)
    {
        if (data is null) { part.Problem("the record cannot be read here."); return (false, null); }
        var (key, query) = SourceOf(part, record);
        var idField = Text(record, "idField");
        var first = On(record["first"]);
        if (key is null || !first && idField is null) { part.Problem("the record binding needs a /d/ source and an idField."); return (false, null); }
        if (!first)
        {
            if (Str(RuntimeValues.Substitute(record["id"]?.DeepClone(), part.Request)) is not { } id || string.IsNullOrWhiteSpace(id)) return (true, null);
            query.Insert(0, new("f." + idField, "eq:" + id));
        }
        if (await PageAsync(part, key, query, 1, 1, "record", "record is") is not { } result) return (false, null);
        return (true, Objects(result.Items).FirstOrDefault() is { } row ? RecordNumberText.Apply(AsText(row), record) : null);   // "numbers"
    }

    /// <summary>The rows of an <c>each</c> binding, which writes the part once per row (a KPI tile per discipline).</summary>
    public Task<List<JsonObject>?> EachAsync(PageRender part, JsonObject each) => RowsAsync(part, each, "rows", Top(each));

    /// <summary>
    /// The first <paramref name="top"/> rows of a binding (its <c>source</c> and <c>sort</c>), or every row, a page of the source at a time.
    /// <paramref name="denied"/> is the subject of the refusal, "<paramref name="what"/> data is" when not given.
    /// </summary>
    private async Task<List<JsonObject>?> RowsAsync(PageRender part, JsonObject binding, string what, int? top, string? denied = null)
    {
        if (data is null) { part.Problem($"the {what} cannot be read here."); return null; }
        var (key, query) = SourceOf(part, binding);
        if (key is null) { part.Problem($"the {what} binding needs a /d/ source."); return null; }
        if (Str(binding["sort"]) is { } sort) query.Insert(0, new("sort", sort));
        var rows = new List<object>();
        for (var page = 1; ; page++)
        {
            if (await PageAsync(part, key, query, page, top ?? GridRequest.MaxPageSize, what, denied ?? what + " data is") is not { } result) return null;
            rows.AddRange(result.Items ?? []);
            if (top is not null || result.Items is not { Count: > 0 } || rows.Count >= result.Total) return Objects(rows).ToList();
        }
    }

    /// <summary>The first rows a binding asks for (<c>top</c>, 1 to 200); null: every row.</summary>
    private static int? Top(JsonObject binding) => WholeNumber(binding["top"]) is { } asked ? Math.Clamp(asked, 1, 200) : null;

    private async Task<DataResult?> PageAsync(PageRender part, string key, IEnumerable<KeyValuePair<string, string?>> query, int page, int size, string what,
        string denied)
    {
        var request = part.Request;
        var asked = query.Prepend(new("pageSize", size.ToString(CultureInfo.InvariantCulture)))
            .Prepend(new("page", page.ToString(CultureInfo.InvariantCulture)));
        var result = await data!.QueryAsync(key, asked, request.Culture, request.Roles, request.UserName, part.AppKey, part.Ct);
        var problem = result.Status switch
        {
            DataStatus.Forbidden => $"the {denied} not allowed for this user.",
            DataStatus.NotFound => $"the {what} source \"{key}\" does not exist.",
            DataStatus.Invalid => $"the {what} request is invalid: {result.Error}",
            _ => null,
        };
        if (problem is null) return result;
        part.Problem(problem);
        return null;
    }

    /// <summary>The key of the grid data source a binding reads and the page's filters its address carries
    /// (<c>/d/key?f.fromDate={{params.fromDate|url}}</c>).</summary>
    private static (string? Key, List<KeyValuePair<string, string?>> Query) SourceOf(PageRender part, JsonObject binding)
    {
        var address = (Str(RuntimeValues.Substitute(binding["source"]?.DeepClone(), part.Request)) ?? "").Split('?', 2);
        var asked = System.Web.HttpUtility.ParseQueryString(address.Length == 2 ? address[1] : "");
        return (PageFilterChoices.KeyOf(address[0]),
            asked.AllKeys.OfType<string>().Where(n => n.StartsWith("f.", StringComparison.Ordinal) && !string.IsNullOrEmpty(asked[n]))
            .Select(n => new KeyValuePair<string, string?>(n, asked[n])).ToList());
    }

    /// <summary>Whether a binding names a source and all of <paramref name="fields"/>; else the problem says what it <paramref name="needs"/>.</summary>
    private static bool Names(PageRender part, JsonObject binding, string needs, params string[] fields)
    {
        if (SourceOf(part, binding).Key is not null && fields.All(f => Text(binding, f) is not null)) return true;
        part.Problem($"the {needs}.");
        return false;
    }

    private static IEnumerable<JsonObject> Objects(IReadOnlyList<object>? items)
        => (items ?? []).Select(i => JsonSerializer.SerializeToNode(i)).OfType<JsonObject>();

    /// <summary>A text of the binding; null when it is missing, blank or no text.</summary>
    private static string? Text(JsonObject binding, string name) => Str(binding[name]) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static string Shown(JsonNode? node) => node is null ? "" : Str(node) ?? node.ToJsonString().Trim('"');

    /// <summary>The value of a row as text; "" for no field and for an object or a list.</summary>
    private static string Cell(JsonObject row, string? field) => field is not null && row[field] is JsonValue v ? Shown(v) : "";

    private static double Number(JsonObject row, string field)
        => double.TryParse(Cell(row, field), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0d;

    /// <summary>The same text in both languages: the source already answers in the language of the request.</summary>
    private static JsonObject Both(string text) => new() { ["en"] = text, ["fa"] = text };

    /// <summary>A template with each <c>{field}</c> replaced by the value of the row, url-encoded in an address.</summary>
    private static string Filled(string template, JsonObject row, bool address = true)
        => Field().Replace(template, m => address ? Uri.EscapeDataString(Cell(row, m.Groups[1].Value)) : Cell(row, m.Groups[1].Value));

    private static void Set(JsonObject into, string name, string value) { if (value.Length > 0) into[name] = value; }

    /// <summary>A row with every value as text (null is empty), as the record of a details part sees it.</summary>
    public static JsonObject AsText(JsonObject row) => new(row.Select(p => new KeyValuePair<string, JsonNode?>(p.Key, Shown(p.Value))));

    /// <summary>
    /// Options from a row: <c>"option": "field"</c> takes the field's value; a value with <c>{field}</c> in it is a template, its fields replaced
    /// (URL-encoded when the template is a path, <c>/p/x?id={id}</c>); the option may be a path into the options (<see cref="PageRenderer.SetOption"/>).
    /// </summary>
    public static void ApplyMap(JsonObject options, JsonObject map, JsonObject row)
    {
        foreach (var (option, property) in map)
        {
            if (Str(property) is not { } text) continue;
            if (text.Contains('{')) PageRenderer.SetOption(options, option, JsonValue.Create(Filled(text, row, text.StartsWith('/')))!);
            else if (row[text] is { } cell) PageRenderer.SetOption(options, option, cell.DeepClone());
        }
    }

    /// <summary>
    /// A chart from the rows of a grid data source: <c>{ "source": "/d/key", "labelField": "month", "series": [{ "field": "count", "name": {en,fa}, "color":
    /// "..." }], "kind": "bar", "stacked": false,
    /// "top": 10, "othersLabel": {en,fa}, "sort": "-count", "ariaLabel": {en,fa}, "emptyText": {en,fa} }</c>. A <c>gauge</c> shows one number of the first row
    /// (<c>valueField</c>), with its unit, decimals and caption (<c>centerLabel</c>).
    /// </summary>
    private async Task<bool> ChartAsync(PageRender part, JsonObject chart, JsonObject options)
    {
        var kind = Str(chart["kind"]) ?? "bar";
        string? Say(string name) => PageRenderer.TextOf(chart[name], part.Culture);
        var spec = new JsonObject { ["kind"] = kind, ["ariaLabel"] = Say("ariaLabel") ?? "", ["emptyText"] = Say("emptyText")
            ?? "-", ["stacked"] = kind != "gauge" && On(chart["stacked"]) };
        options["spec"] = spec;
        if (kind == "gauge")
        {
            if (Text(chart, "valueField") is not { } valueField) { part.Problem("a gauge needs a valueField."); return false; }
            if (await RowsAsync(part, chart, "chart", 1) is not { } gauge) return false;
            spec["labels"] = new JsonArray();
            spec["series"] = new JsonArray();
            spec["centerLabel"] = Say("centerLabel") ?? "";
            spec["unit"] = Str(chart["unit"]) ?? "%";
            if (WholeNumber(chart["decimals"]) is { } decimals) spec["decimals"] = Math.Clamp(decimals, 0, 4);
            if (gauge.Count > 0 && double.TryParse(Cell(gauge[0], valueField), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                spec["value"] = value;
            return true;
        }
        if (Text(chart, "labelField") is not { } labelField || chart["series"] is not JsonArray { Count: > 0 } series)
            { part.Problem("the chart binding needs a /d/ source, a labelField and series."); return false; }
        var others = Say("othersLabel");
        if (await RowsAsync(part, chart, "chart", others is null ? Top(chart) : null) is not { } rows) return false;
        // othersLabel folds the rows past `top` into one "Other"
        if (others is not null && Top(chart) is { } top && rows.Count > top && series is [var only] && Str(only?["field"]) is { Length: > 0 } folded)
        {
            var ordered = rows.OrderByDescending(r => Number(r, folded)).ToList();
            var rest = ordered.Skip(top).Sum(r => Number(r, folded));
            rows = ordered.Take(top).ToList();
            if (rest > 0) rows.Add(new JsonObject { [labelField] = others, [folded] = rest });
        }
        var labels = rows.Select(r => Cell(r, labelField)).ToList();
        spec["labels"] = List(labels.Select(l => (JsonNode?)l));
        spec["series"] = List(series.OfType<JsonObject>().Where(s => Text(s, "field") is not null).Select(s => Series(s, rows, part.Culture)));
        if (kind == "donut" && spec["series"]![0] is { } ring) spec["centerLabel"] = Say("centerLabel") ?? (string?)ring["name"];
        // labels "yyyy-MM" shown as month names (Jalali in Persian); a colour per label from the chart palette (Low neutral, Critical negative)
        if (On(chart["monthly"])) spec["monthly"] = true;
        if (chart["colors"] is JsonObject colors)
            spec["colors"] = List(labels.Select(l => (JsonNode?)(Str(colors[l]) is { } token ? PageRenderer.ChartColor(token) : null)));
        return true;
    }

    private static JsonArray List(IEnumerable<JsonNode?> nodes) => new(nodes.ToArray());

    private static JsonObject Series(JsonObject series, List<JsonObject> rows, CultureInfo culture)
    {
        var field = Text(series, "field")!;
        var entry = new JsonObject { ["name"] = PageRenderer.TextOf(series["name"], culture)
            ?? field, ["values"] = List(rows.Select(r => (JsonNode?)Number(r, field))) };
        if (Str(series["color"]) is { } color) entry["color"] = color;
        return entry;
    }

    /// <summary>
    /// the items of a nav rail: <c>{ "source": "/d/key", "labelField": "name", "href": "/p/letters?tagId={tagId}", "countField": "letterCount", "keyField":
    /// "tagId", "dotField": "color",
    /// "depthField": "level", "flagField": "isLocked", "flagIcon": "lock" }</c>.
    /// </summary>
    private async Task<bool> NavItemsAsync(PageRender part, JsonObject nav, JsonObject options)
    {
        if (!Names(part, nav, "navItems binding needs a /d/ source, a labelField and an href", "labelField", "href")) return false;
        if (await RowsAsync(part, nav, "nav items", null, "nav items are") is not { } rows) return false;
        options["items"] = List(rows.Select(row =>
        {
            int? Whole(string field) => int.TryParse(Cell(row, Text(nav, field)), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
            var item = new JsonObject { ["label"] = Both(Cell(row, Text(nav, "labelField"))), ["href"] = Filled(Text(nav, "href")!, row) };
            if (Whole("countField") is { } count) item["count"] = count;
            if (Text(nav, "keyField") is { } keyField) item["key"] = Cell(row, keyField);
            Set(item, "dotColor", Cell(row, Text(nav, "dotField")));
            if (Whole("depthField") is { } depth and > 0) item["depth"] = depth;
            if (Text(nav, "flagIcon") is { } icon && Cell(row, Text(nav, "flagField")).Equals("true", StringComparison.OrdinalIgnoreCase))
                item["flagIcon"] = icon;
            return item;
        }));
        return true;
    }

    /// <summary>
    /// the comments of a thread (comments-thread): <c>{ "source": "/d/key?f.id={{params.id|url}}", "authorField": "sender", "textField": "text", "whenField":
    /// "date", "statusField": "kind",
    /// "toneField": "tone", "href": "/p/x?id={id}", "actionLabel": { "en": "Open", "fa": "باز کردن" } }</c>; the text is shown as plain text.
    /// </summary>
    private async Task<bool> ThreadItemsAsync(PageRender part, JsonObject thread, JsonObject options)
    {
        if (!Names(part, thread, "threadItems binding needs a /d/ source, an authorField, a textField and a whenField", "authorField", "textField",
            "whenField")) return false;
        if (await RowsAsync(part, thread, "thread", null, "thread is") is not { } rows) return false;
        var label = thread["actionLabel"] is JsonObject texts ? (string?)texts[part.Request.Culture] ?? (string?)texts["en"] : Text(thread, "actionLabel");
        options["comments"] = List(rows.Select(row =>
        {
            var comment = new JsonObject { ["author"] = Cell(row, Text(thread, "authorField")), ["text"] = Cell(row, Text(thread, "textField")) };
            // the manifest wants a date-time with a zone; the clock value of the row is kept
            if (DateTime.TryParse(Cell(row, Text(thread, "whenField")), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when))
                comment["when"] = when.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + "Z";
            Set(comment, "status", Cell(row, Text(thread, "statusField")));
            if (Cell(row, Text(thread, "toneField")) is "success" or "danger" or "warning" or "info" or "neutral")
                comment["statusTone"] = Cell(row, Text(thread, "toneField"));
            if (Text(thread, "href") is { } href && !string.IsNullOrWhiteSpace(label))
            {
                comment["actionUrl"] = Filled(href, row);
                comment["actionLabel"] = label;
            }
            return comment;
        }));
        return true;
    }

    /// <summary>The local address of the page being rendered, with its parameters (where a posted form comes back to).</summary>
    private static string PagePath(PipelineRequest request)
        => "/p/" + Uri.EscapeDataString(request.Key)
            + QueryString.Create((request.Parameters ?? new Dictionary<string, string>()).Where(p => !string.IsNullOrEmpty(p.Value))
            .Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)));
}
