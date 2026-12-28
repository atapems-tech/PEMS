using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// Rows-pipeline, a data source whose rows are worked out from the rows of other grid data sources, in the stages of RowsPipelineStages. A join or union stage
// may also hand on a value of its rows, row:column, a join the values of all its rows, rows:column. pass: request parameters handed on as they came. maxRows.
public sealed class RowsPipelineProvider(IServiceScopeFactory scopes) : DefinitionHandler(ProviderKey), IGridDataProvider, IAccessGate<GridDataRequest>,
    IReadsUnderPermission
{
    public const string ProviderKey = "rows-pipeline";
    public const int MaxStages = 80, MaxColumns = 40, DefaultRows = 5000, MaxRows = 50000, MaxDepth = 6;
    // the rows already read in one request: a source asked twice, or page by page, is worked out once
    private static readonly AsyncLocal<Dictionary<string, List<Dictionary<string, object?>>>?> Run = new();
    private static readonly AsyncLocal<int> Depth = new();   // a pipeline over a pipeline is allowed, one over itself ends here

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        new RowsPipelineChecks(errors).Check(parameters);
    }

    private static JsonArray Stages(IReadOnlyDictionary<string, string?> parameters)
        => JsonNode.Parse(parameters.GetValueOrDefault("stages") ?? "[]") as JsonArray ?? [];

    private static JsonObject? Reads(JsonNode? stage) => (stage?["join"] ?? stage?["union"]) as JsonObject;

    /// <summary>The sources a request reads: its own, the ones of its join and union stages, and a shared list of stages that could not be put in, so that one
    /// is refused. With what the request gives (<paramref name="given"/>), only those it asks.</summary>
    public static IReadOnlyList<string> Sources(IReadOnlyDictionary<string, string?> parameters, IReadOnlyDictionary<string, string?>? given = null)
        => Stages(parameters).OfType<JsonObject>()
            .Where(s => given is null || Reads(s) is not { } other || RowsPipelineEach.Asked(other, RowsPipelineEach.Param(given), Clock.Now))
            .Select(s => Str(Reads(s)?["source"] ?? s["stages"]))
            .Prepend(parameters.GetValueOrDefault("source"))
            .OfType<string>().Distinct(StringComparer.Ordinal).ToList();

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        if (Depth.Value >= MaxDepth) return false;
        Depth.Value++;
        try
        {
            using var scope = ActionScope.Open(scopes);
            var executor = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
            foreach (var source in Sources(request.Parameters, Given(request)))
                if (await executor.AccessAsync(source, request.Culture, request.Roles, request.UserName, "core", ct,
                    request.Parameters.GetValueOrDefault(RecordAccess.Permission)) != DataStatus.Ok) return false;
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
            var text = Str(node) ?? "";
            if (text.StartsWith("literal:", StringComparison.Ordinal)) { filters.Add(new("f." + name, text[8..])); continue; }
            var optional = text.EndsWith('?');
            var value = given.GetValueOrDefault(optional ? text[6..^1] : text[6..]);
            if (!string.IsNullOrWhiteSpace(value)) filters.Add(new("f." + name, value));
            else if (!optional) return null;
        }
        return filters;
    }

    private static Dictionary<string, string?> Given(GridDataRequest request)
    {
        var given = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var filter in request.Grid.Filters) given[filter.Field] = filter.Value;
        return given;
    }

    /// <summary>Whether the request gives at least one of the parameters <c>needs</c> names (none named: yes). Pure.</summary>
    public static bool Given(string? needs, IReadOnlyDictionary<string, string?> given)
        => string.IsNullOrEmpty(needs) || EntityJson.Names(JsonNode.Parse(needs)).Any(n => !string.IsNullOrWhiteSpace(given.GetValueOrDefault(n)));

    /// <summary>Every row of a grid data source as the user sees it: a refused source throws <see cref="UnauthorizedAccessException"/>, more than
    /// <paramref name="maxRows"/> rows a <see cref="GridQueryException"/>.</summary>
    internal static async Task<List<Dictionary<string, object?>>> ReadAsync(DataSourceExecutor executor, string source,
        List<KeyValuePair<string, string?>> filters, int maxRows, string culture,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct, string? under = null, bool own = true)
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

    // an answer for the values of one page of rows takes the place of the one before it, so a read in pages does not fill the memory with them
    private static void Keep(Dictionary<string, List<Dictionary<string, object?>>> run, string of, string key, List<Dictionary<string, object?>> rows,
        List<KeyValuePair<string, string?>> filters)
    {
        if (RowsPipelineEach.AsksMany(filters)) foreach (var old in run.Keys.Where(k => k.StartsWith(of, StringComparison.Ordinal)).ToList()) run.Remove(old);
        run[key] = rows;
    }

    /// <summary>One page of a grid data source as the user sees it, and how many rows there are; refused as <see cref="ReadAsync"/>.</summary>
    internal static async Task<(List<Dictionary<string, object?>> Rows, int Total)> PageAsync(DataSourceExecutor executor, string source,
        List<KeyValuePair<string, string?>> filters, int page, int size, string culture,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct, string? under = null)
    {
        var query = filters.Append(new("pageSize", size.ToString(CultureInfo.InvariantCulture)))
            .Append(new("page", page.ToString(CultureInfo.InvariantCulture)));
        var result = await executor.QueryAsync(source, query, culture, roles, userName, "core", ct, under);
        if (result.Status == DataStatus.Forbidden) throw new UnauthorizedAccessException();
        if (result.Status != DataStatus.Ok || result.Items is not { } items)
            throw new GridQueryException(result.Error ?? $"The data source '{source}' could not be read.");
        return (items.Select(GridRows.Of).ToList(), result.Total);
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        if (Depth.Value >= MaxDepth) throw new GridQueryException("A rows-pipeline reads itself.");
        Depth.Value++;
        try
        {
            var given = Given(request);
            if (!Given(request.Parameters.GetValueOrDefault("needs"), given)) return ([], 0);
            var stages = Stages(request.Parameters);
            var maxRows = int.TryParse(request.Parameters.GetValueOrDefault("maxRows"), NumberStyles.None, CultureInfo.InvariantCulture, out var most)
                ? Math.Clamp(most, 1, MaxRows) : DefaultRows;
            var args = JsonNode.Parse(request.Parameters.GetValueOrDefault("args") ?? "{}") as JsonObject;
            var pass = EntityJson.Names(JsonNode.Parse(request.Parameters.GetValueOrDefault("pass") ?? "[]"));
            if (Filters(args, given) is not { } filters) return ([], 0);
            filters.AddRange(pass.SelectMany(name => new[] { name, "f." + name }).Where(key => request.Query?.GetValueOrDefault(key) is { Length: > 0 })
                .Select(key => new KeyValuePair<string, string?>(key, request.Query![key])));
            var taken = Taken(args, stages, pass);
            var run = Run.Value ??= new(StringComparer.Ordinal);
            var latest = "finished\n" + request.Parameters.GetValueOrDefault("source") + "\n";
            var finishedKey = latest + string.Join('\n',
                request.Parameters.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value)
                .Concat(filters.Concat(given).Select(f => f.Key + "=" + f.Value)));
            if (run.GetValueOrDefault(finishedKey) is { } done) return GridRows.Page(done, request.Grid, taken, search: !pass.Contains("q"));

            using var scope = ActionScope.Open(scopes);
            var executor = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
            var under = request.Parameters.GetValueOrDefault(RecordAccess.Permission);
            var now = Clock.Now;
            Task<(List<Dictionary<string, object?>> Rows, int Total)> Base(int page, int size)
                => PageAsync(executor, request.Parameters.GetValueOrDefault("source")!, filters, page, size, request.Culture, request.Roles, request.UserName,
                    ct, under);
            Task<List<Dictionary<string, object?>>> Through(JsonArray some, List<Dictionary<string, object?>> over)
                => RowsPipelineEach.RunAsync(some, over, given, now, maxRows,
                (source, narrowed) => ReadAsync(executor, source, narrowed, maxRows, request.Culture, request.Roles, request.UserName, ct, under, own: false),
                    request.Culture);
            // a row for each row of the source, and nothing asked of the finished rows: the page is the same page of the source
            if (request.Grid.Sort.Count == 0 && (string.IsNullOrWhiteSpace(request.Grid.Search) || pass.Contains("q"))
                && request.Grid.Filters.All(f => taken.Contains(f.Field)) && RowsPipelineBatches.RowForRow(stages))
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

    // what a source, a stage or a pass took is not asked of the finished rows again
    private static HashSet<string> Taken(JsonObject? args, JsonArray stages, IEnumerable<string> pass)
        => new(Regex.Matches((args?.ToJsonString() ?? "") + stages.ToJsonString(), @"\bparam[:.]([A-Za-z][A-Za-z0-9_-]*)")
            .Select(m => m.Groups[1].Value).Concat(pass), StringComparer.OrdinalIgnoreCase);
}
