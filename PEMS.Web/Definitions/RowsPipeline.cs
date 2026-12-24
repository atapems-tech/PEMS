using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// SCRUM-1089 (batch B5): rows-pipeline, a data source whose rows are worked out from the rows of other grid data sources, in the stages of RowsPipelineStages:
//   { "kind": "grid", "provider": "rows-pipeline", "permission": "Module.View", "parameters": {
//       "source": "orders-by-item", "args": { "from": "param:from?", "state": "literal:Open" }, "pass": ["q"], "maxRows": 5000,
//       "stages": [ { "join": { "source": "item-names", "match": { "itemId": "id" }, "columns": { "itemName": "name" } } },
//                   { "window": { "by": [], "order": ["-count"], "columns": { "running": { "calc": "runningSum", "of": "count" }, "all": { "calc": "sum", "of": "count" } } } },
//                   { "compute": { "share": "round(row.running * 100 / row.all, 1)" } }, { "sort": ["-count"] }, { "limit": 10 } ] } }
// Every source is read as the signed-in user, with its own permission, gate, row access and filters; when one is refused the answer is refused (a figure over half of the rows would mislead).
// args: the filters handed to a source, by its own names: param:name is a parameter of the request (none given: no rows; "param:name?": the filter is left out), literal:text a fixed text.
// A join or union stage may also hand on a value of its rows, row:column, a join the values of all its rows, rows:column (RowsPipelineEach.cs).
// pass: request parameters handed on as they came. maxRows: the most rows held at once (5000 when left out, at most 50000); more is refused, never cut. SCRUM-1384: the base source is
// read page by page, whatever its size (RowsPipelineBatches.cs); the rows of a join or union source are held. The other filters of the
// request, its search, sort and page work on the finished rows (GridRows), as for the rows of an operation.
// needs (SCRUM-1350): names of request parameters of which at least one must be given; without one there are no rows and nothing is read (a search over a large table that waits for a filter):
//   "needs": ["classId", "area", "tag"]
// permission (SCRUM-1090): the record sources of the pipeline that name none are read under it (RecordAccess.Permission), so a base source serves several pages and gives nothing when it is asked directly.
public sealed class RowsPipelineProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>, IReadsUnderPermission
{
    public const string ProviderKey = "rows-pipeline";
    public const int MaxStages = 20, MaxColumns = 40, DefaultRows = 5000, MaxRows = 50000, MaxDepth = 6;
    private static readonly Regex Column = new("^[A-Za-z][A-Za-z0-9_-]{0,60}$", RegexOptions.Compiled);
    private static readonly CatalogInputs Parameters = CatalogInputs.Of("source:rows-pipeline"), SplitInputs = CatalogInputs.Of("pipeline.split"), JoinInputs = CatalogInputs.Of("pipeline.join"), UnionInputs = CatalogInputs.Of("pipeline.union"),
        AncestorsInputs = CatalogInputs.Of("pipeline.ancestors"), SimulateInputs = CatalogInputs.Of("pipeline.simulate"),
        GroupInputs = CatalogInputs.Of("pipeline.group"), MeasureInputs = CatalogInputs.Of("pipeline.measure"), WindowInputs = CatalogInputs.Of("pipeline.window"), ComputeInputs = CatalogInputs.Of("pipeline.compute"),
        UnpivotInputs = CatalogInputs.Of("pipeline.unpivot"), TextsInputs = CatalogInputs.Of("pipeline.texts");
    private static readonly AsyncLocal<Dictionary<string, List<Dictionary<string, object?>>>?> Run = new();   // the rows already read in one request: a source asked twice, or page by page, is worked out once
    private static readonly AsyncLocal<int> Depth = new();   // a pipeline over a pipeline is allowed, one over itself ends here

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        void Wrong(string at, string message, string code = "wrong-type") => errors.Add(new(at, code, "Def_Err_Type", message));
        void Known(JsonObject node, CatalogInputs inputs, string at) { foreach (var name in inputs.Unknown(node)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not an input here.")); }
        bool IsColumn(JsonNode? node) => EntityJson.Str(node) is { } name && Column.IsMatch(name);
        void ColumnAt(JsonNode? node, string at) { if (!IsColumn(node)) Wrong(at, "The name of a column is expected."); }
        void Columns(JsonNode? node, string at, bool descending = false)
        {
            if (node is not JsonArray { Count: <= MaxColumns } list || list.Any(n => EntityJson.Str(n) is not { } name || !Column.IsMatch(descending && name.StartsWith('-') ? name[1..] : name)))
                Wrong(at, "A list of column names is expected" + (descending ? " (a leading - is descending)." : "."));
        }
        void Expression(JsonNode? node, string at)
        {
            if (EntityJson.Str(node) is not { Length: > 0 } source) Wrong(at, "An expression over row and param is expected.");
            else if (!ExpressionCompiler.TryCompile(source, out _, out var problem, RowsPipelineStages.Roots)) errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
        }
        JsonObject? Named(JsonNode? node, string at)
        {
            if (node is JsonObject { Count: > 0 and <= MaxColumns } columns && columns.All(c => Column.IsMatch(c.Key))) return columns;
            Wrong(at, $"An object of 1 to {MaxColumns} columns is expected."); return null;
        }
        void Source(JsonObject node, string at, bool stage = false)
        {
            if (!Slug.IsValid(EntityJson.Str(node["source"]))) errors.Add(new(at + "/source", "required", "Def_Err_Required", "source is the key of a grid data source."));
            if (node["args"] is { } args && (args is not JsonObject map || map.Any(a => EntityJson.Str(a.Value) is not { } text || !(text.StartsWith("param:", StringComparison.Ordinal) && text.TrimEnd('?').Length > 6 || text.StartsWith("literal:", StringComparison.Ordinal) || stage && RowsPipelineEach.IsRow(text) && Column.IsMatch(text[RowsPipelineEach.Prefix.Length..]) || node["columns"] is not null && node["match"] is not null && RowsPipelineEach.AllOf(text) is { } all && Column.IsMatch(all)))))
                Wrong(at + "/args", "args maps a filter of the source to param:name, param:name? or literal:text" + (stage ? ", or row:column of the rows at this stage (rows:column of a join with a match)." : "."));
        }

        if (parameters is null) { errors.Add(new("/source", "required", "Def_Err_Required", "source is required.")); return errors; }
        Known(parameters, Parameters, "");
        RecordAccess.CheckPermission(parameters[RecordAccess.Permission], "/permission", errors);
        Source(parameters, "");
        if (parameters["pass"] is { } pass && (pass is not JsonArray names || names.Any(n => !RecordSql.IsName(EntityJson.Str(n))))) Wrong("/pass", "pass is a list of request parameter names.");
        if (parameters["needs"] is { } needs && (needs is not JsonArray { Count: > 0 } wanted || wanted.Any(n => !RecordSql.IsName(EntityJson.Str(n))))) Wrong("/needs", "needs is a list of request parameter names.");
        if (parameters["maxRows"] is { } max && !(max is JsonValue mv && mv.TryGetValue<int>(out var most) && most is >= 1 and <= MaxRows)) Wrong("/maxRows", $"maxRows is a whole number from 1 to {MaxRows}.");
        if (parameters["stages"] is not JsonArray { Count: > 0 and <= MaxStages } stages) { errors.Add(new("/stages", "required", "Def_Err_Required", $"stages is a list of 1 to {MaxStages} stages.")); return errors; }
        for (var i = 0; i < stages.Count; i++)
        {
            var at = $"/stages/{i}";
            if (stages[i] is not JsonObject { Count: 1 } stage || !RowsPipelineStages.Names.Contains(stage.First().Key))
            { Wrong(at, "A stage is an object with one of: " + string.Join(", ", RowsPipelineStages.Names.Order(StringComparer.Ordinal)) + "."); continue; }
            var (kind, node) = stage.First();
            at += "/" + kind;
            switch (kind)
            {
                case "where": Expression(node, at); continue;
                case "sort": Columns(node, at, descending: true); continue;
                case "limit": if (!(node is JsonValue lv && lv.TryGetValue<int>(out var limit) && limit is >= 1 and <= MaxRows)) Wrong(at, $"limit is a whole number from 1 to {MaxRows}."); continue;
                case "select": foreach (var (name, from) in Named(node, at) ?? []) ColumnAt(from, $"{at}/{name}"); continue;
                case "texts":   // SCRUM-1067
                    foreach (var (name, value) in Named(node, at) ?? [])
                    {
                        if (value is not JsonObject text) { Wrong($"{at}/{name}", "A text column is { of, texts }."); continue; }
                        Known(text, TextsInputs, $"{at}/{name}"); ColumnAt(text["of"], $"{at}/{name}/of");
                        if (text["texts"] is not JsonObject { Count: > 0 and <= 40 } map || map.Any(t => t.Value is not JsonObject o || EntityJson.Str(o["fa"]) is null || EntityJson.Str(o["en"]) is null)) Wrong($"{at}/{name}/texts", "texts maps 1 to 40 values to a text in fa and en.");
                    }
                    continue;
                case "compute":
                    foreach (var (name, value) in Named(node, at) ?? [])
                    {
                        if (value is not JsonObject call) { Expression(value, $"{at}/{name}"); continue; }
                        Known(call, ComputeInputs, $"{at}/{name}");
                        var fn = EntityJson.Str(call["calc"]);
                        if (fn is null || !RowsPipelineStages.ComputeFunctions.Contains(fn)) { Wrong($"{at}/{name}/calc", "calc is one of: " + string.Join(", ", RowsPipelineStages.ComputeFunctions) + "."); continue; }
                        foreach (var input in fn switch { "days" or "hours" => new[] { "from", "to" }, "pow" => ["of", "by"], _ => ["of"] }) ColumnAt(call[input], $"{at}/{name}/{input}");
                    }
                    continue;
            }
            if (node is not JsonObject body) { Wrong(at, $"{kind} is an object."); continue; }
            switch (kind)
            {
                case "split":
                    Known(body, SplitInputs, at); ColumnAt(body["column"], at + "/column"); ColumnAt(body["as"], at + "/as");
                    if (body["separator"] is { } separator && EntityJson.Str(separator) is not { Length: > 0 and <= 5 }) Wrong(at + "/separator", "separator is a short text.");
                    break;
                case "join":
                    Known(body, JoinInputs, at); Source(body, at, stage: true);
                    if (body["match"] is not null) foreach (var (name, other) in Named(body["match"], at + "/match") ?? []) ColumnAt(other, $"{at}/match/{name}");
                    foreach (var (name, other) in Named(body["columns"], at + "/columns") ?? []) ColumnAt(other, $"{at}/columns/{name}");
                    if (body["many"] is { } many && !(many is JsonValue flag && flag.TryGetValue<bool>(out _))) Wrong(at + "/many", "many is true or false.");
                    if (body["default"] is { } missing && missing is not JsonValue) Wrong(at + "/default", "default is one value.");
                    break;
                case "union":
                    Known(body, UnionInputs, at); Source(body, at, stage: true);
                    if (body["columns"] is not null) foreach (var (name, other) in Named(body["columns"], at + "/columns") ?? []) ColumnAt(other, $"{at}/columns/{name}");
                    break;
                case "ancestors" or "simulate":
                    Known(body, kind == "ancestors" ? AncestorsInputs : SimulateInputs, at); RowsPipelineSeries.Validate(kind, body, at, ColumnAt, errors);
                    break;
                case "unpivot":   // SCRUM-1067
                    Known(body, UnpivotInputs, at); Columns(body["columns"], at + "/columns");
                    if (body["name"] is { } key) ColumnAt(key, at + "/name");
                    if (body["value"] is { } held) ColumnAt(held, at + "/value");
                    if (body["skipEmpty"] is { } skip && !(skip is JsonValue sv && sv.TryGetValue<bool>(out _))) Wrong(at + "/skipEmpty", "skipEmpty is true or false.");
                    break;
                case "group":
                    Known(body, GroupInputs, at); Columns(body["by"], at + "/by");
                    foreach (var (name, value) in Named(body["measures"], at + "/measures") ?? [])
                    {
                        var where = $"{at}/measures/{name}";
                        if (value is not JsonObject measure || EntityJson.Str(measure["calc"]) is not { } fn || !RowsPipelineStages.MeasureFunctions.Contains(fn))
                        { Wrong(where, "A measure has calc, one of: " + string.Join(", ", RowsPipelineStages.MeasureFunctions) + "."); continue; }
                        Known(measure, MeasureInputs, where);
                        if (measure["separator"] is { } sign && (fn != "join" || EntityJson.Str(sign) is not { Length: <= 20 })) Wrong(where + "/separator", "separator is the text between the values of the calc join.");   // SCRUM-1080
                        if (fn != "count") ColumnAt(measure["of"], where + "/of");
                        if (fn is "slope" or "intercept") ColumnAt(measure["over"], where + "/over");
                        if (measure["when"] is { } when) Expression(when, where + "/when");
                    }
                    break;
                case "window":
                    Known(body, WindowInputs, at);
                    if (body["by"] is { } by) Columns(by, at + "/by");
                    if (body["order"] is { } order) Columns(order, at + "/order", descending: true);
                    foreach (var (name, value) in Named(body["columns"], at + "/columns") ?? [])
                    {
                        var where = $"{at}/columns/{name}";
                        if (value is not JsonObject window || EntityJson.Str(window["calc"]) is not { } fn || !RowsPipelineStages.WindowFunctions.Contains(fn))
                        { Wrong(where, "A window column has calc, one of: " + string.Join(", ", RowsPipelineStages.WindowFunctions) + "."); continue; }
                        Known(window, MeasureInputs, where);
                        if (fn is not ("rank" or "count")) ColumnAt(window["of"], where + "/of");
                    }
                    break;
            }
        }
        return errors;
    }

    private static JsonArray Stages(IReadOnlyDictionary<string, string?> parameters) => JsonNode.Parse(parameters.GetValueOrDefault("stages") ?? "[]") as JsonArray ?? [];

    /// <summary>The stage that reads another source: a join or a union.</summary>
    private static JsonObject? Reads(JsonNode? stage) => (stage?["join"] ?? stage?["union"]) as JsonObject;

    /// <summary>The sources a request reads: its own and the ones of its join and union stages.</summary>
    public static IReadOnlyList<string> Sources(IReadOnlyDictionary<string, string?> parameters)
        => Stages(parameters).OfType<JsonObject>().Select(s => EntityJson.Str(Reads(s)?["source"])).Prepend(parameters.GetValueOrDefault("source")).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        if (Depth.Value >= MaxDepth) return false;
        Depth.Value++;
        try
        {
            using var scope = ActionScope.Open(scopes);
            var executor = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
            foreach (var source in Sources(request.Parameters))
                if (await executor.AccessAsync(source, request.Culture, request.Roles, request.UserName, "core", ct, request.Parameters.GetValueOrDefault(RecordAccess.Permission)) != DataStatus.Ok) return false;
            return true;
        }
        finally { Depth.Value--; }
    }

    /// <summary>The filters handed to a source; null when a required parameter of the request is not given.</summary>
    public static List<KeyValuePair<string, string?>>? Filters(JsonObject? args, IReadOnlyDictionary<string, string?> given)
    {
        var filters = new List<KeyValuePair<string, string?>>();
        foreach (var (name, node) in args ?? [])
        {
            var text = EntityJson.Str(node) ?? "";
            if (text.StartsWith("literal:", StringComparison.Ordinal)) { filters.Add(new("f." + name, text[8..])); continue; }
            var optional = text.EndsWith('?');
            var value = given.GetValueOrDefault(optional ? text[6..^1] : text[6..]);
            if (!string.IsNullOrWhiteSpace(value)) filters.Add(new("f." + name, value));
            else if (!optional) return null;
        }
        return filters;
    }

    /// <summary>Whether the request gives at least one of the parameters <c>needs</c> names (none named: yes). Pure.</summary>
    public static bool Given(string? needs, IReadOnlyDictionary<string, string?> given)
        => string.IsNullOrEmpty(needs) || EntityJson.Names(JsonNode.Parse(needs)).Any(n => !string.IsNullOrWhiteSpace(given.GetValueOrDefault(n)));

    /// <summary>Every row of a grid data source as the user sees it: a refused source throws <see cref="UnauthorizedAccessException"/>, more than <paramref name="maxRows"/> rows a <see cref="GridQueryException"/>. <paramref name="own"/> false: the rows kept for the request themselves, for a caller that does not write into them.</summary>
    internal static async Task<List<Dictionary<string, object?>>> ReadAsync(DataSourceExecutor executor, string source, List<KeyValuePair<string, string?>> filters, int maxRows, string culture, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct, string? under = null, bool own = true)
    {
        var run = Run.Value ??= new(StringComparer.Ordinal);
        var key = $"{source}\n{under}\n{maxRows}\n{string.Join('\n', filters.Select(f => f.Key + "=" + f.Value))}";
        if (run.GetValueOrDefault(key) is { } read) return own ? read.Select(GridRows.Of).ToList() : read;
        var rows = new List<Dictionary<string, object?>>();
        for (var page = 1; ; page++)
        {
            var (items, total) = await PageAsync(executor, source, filters, page, GridRequest.MaxPageSize, culture, roles, userName, ct, under);
            if (total > maxRows) throw new GridQueryException($"The data source '{source}' has more than {maxRows} rows; narrow the request.");
            rows.AddRange(items);
            if (items.Count > 0 && rows.Count < total) continue;
            Keep(run, source + "\n", key, own ? rows.Select(GridRows.Of).ToList() : rows, filters);
            return rows;
        }
    }

    // SCRUM-1384: an answer for the values of one page of rows takes the place of the one before it, so a read in pages does not fill the memory with them
    private static void Keep(Dictionary<string, List<Dictionary<string, object?>>> run, string of, string key, List<Dictionary<string, object?>> rows, List<KeyValuePair<string, string?>> filters)
    {
        if (RowsPipelineEach.AsksMany(filters)) foreach (var old in run.Keys.Where(k => k.StartsWith(of, StringComparison.Ordinal)).ToList()) run.Remove(old);
        run[key] = rows;
    }

    /// <summary>One page of a grid data source as the user sees it, and how many rows there are; refused as <see cref="ReadAsync"/>.</summary>
    internal static async Task<(List<Dictionary<string, object?>> Rows, int Total)> PageAsync(DataSourceExecutor executor, string source, List<KeyValuePair<string, string?>> filters, int page, int size, string culture,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct, string? under = null)
    {
        var query = filters.Append(new("pageSize", size.ToString(CultureInfo.InvariantCulture))).Append(new("page", page.ToString(CultureInfo.InvariantCulture)));
        var result = await executor.QueryAsync(source, query, culture, roles, userName, "core", ct, under);
        if (result.Status == DataStatus.Forbidden) throw new UnauthorizedAccessException();
        if (result.Status != DataStatus.Ok || result.Items is not { } items) throw new GridQueryException(result.Error ?? $"The data source '{source}' could not be read.");
        return (items.Select(GridRows.Of).ToList(), result.Total);
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        if (Depth.Value >= MaxDepth) throw new GridQueryException("A rows-pipeline reads itself.");
        Depth.Value++;
        try
        {
            var given = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var filter in request.Grid.Filters) given[filter.Field] = filter.Value;
            if (!Given(request.Parameters.GetValueOrDefault("needs"), given)) return ([], 0);
            var stages = Stages(request.Parameters);
            var maxRows = int.TryParse(request.Parameters.GetValueOrDefault("maxRows"), NumberStyles.None, CultureInfo.InvariantCulture, out var most) ? Math.Clamp(most, 1, MaxRows) : DefaultRows;
            var args = JsonNode.Parse(request.Parameters.GetValueOrDefault("args") ?? "{}") as JsonObject;
            if (Filters(args, given) is not { } filters) return ([], 0);
            var pass = EntityJson.Names(JsonNode.Parse(request.Parameters.GetValueOrDefault("pass") ?? "[]"));
            foreach (var name in pass)
                foreach (var key in new[] { name, "f." + name })
                    if (request.Query?.GetValueOrDefault(key) is { Length: > 0 } value) filters.Add(new(key, value));

            // what a source, a stage or a pass took is not asked of the finished rows again
            var taken = new HashSet<string>(pass, StringComparer.OrdinalIgnoreCase);
            foreach (var used in Regex.Matches((args?.ToJsonString() ?? "") + stages.ToJsonString(), @"\bparam[:.]([A-Za-z][A-Za-z0-9_-]*)").Select(m => m.Groups[1].Value)) taken.Add(used);
            var run = Run.Value ??= new(StringComparer.Ordinal);
            var latest = "finished\n" + request.Parameters.GetValueOrDefault("source") + "\n";
            var finishedKey = latest + string.Join('\n', request.Parameters.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value).Concat(filters.Concat(given).Select(f => f.Key + "=" + f.Value)));
            if (run.GetValueOrDefault(finishedKey) is { } done) return GridRows.Page(done, request.Grid, taken, search: !pass.Contains("q"));

            using var scope = ActionScope.Open(scopes);
            var executor = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
            var under = request.Parameters.GetValueOrDefault(RecordAccess.Permission);
            var now = DateTime.Now;
            Task<(List<Dictionary<string, object?>> Rows, int Total)> Base(int page, int size)
                => PageAsync(executor, request.Parameters.GetValueOrDefault("source")!, filters, page, size, request.Culture, request.Roles, request.UserName, ct, under);
            Task<List<Dictionary<string, object?>>> Through(JsonArray some, List<Dictionary<string, object?>> over) => RowsPipelineEach.RunAsync(some, over, given, now, maxRows,
                (source, narrowed) => ReadAsync(executor, source, narrowed, maxRows, request.Culture, request.Roles, request.UserName, ct, under, own: false), request.Culture);
            // SCRUM-1384: a row for each row of the source, and nothing asked of the finished rows: the page is the same page of the source
            if (request.Grid.Sort.Count == 0 && (string.IsNullOrWhiteSpace(request.Grid.Search) || pass.Contains("q")) && request.Grid.Filters.All(f => taken.Contains(f.Field)) && RowsPipelineBatches.RowForRow(stages))
            {
                var (rows, total) = await Base(request.Grid.Page, request.Grid.PageSize);
                return (RowsPipelineStages.Shown(await Through(stages, rows)).Cast<object>().ToList(), total);
            }
            var finished = RowsPipelineStages.Shown(await RowsPipelineBatches.RunAsync(stages, maxRows, async page =>
            {
                var (rows, total) = await Base(page, GridRequest.MaxPageSize);
                return (rows, rows.Count > 0 && total > page * GridRequest.MaxPageSize);
            }, Through));
            Keep(run, latest, finishedKey, finished, filters);
            return GridRows.Page(finished, request.Grid, taken, search: !pass.Contains("q"));
        }
        finally { Depth.Value--; }
    }
}
