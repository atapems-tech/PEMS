using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

// SCRUM-1087: figures, a data source that names figures read from other grid data sources and gives them as one row, or as a list of rows worked out from them (a start page, a list of what
// needs attention, the steps of a set-up):
//   { "kind": "grid", "provider": "figures", "parameters": {
//       "figures": { "orders":   { "source": "orders-open", "column": "number", "else": 0 },
//                    "newest":   { "source": "orders-newest", "column": "title", "join": " | " },
//                    "progress": { "expr": "round(figures.orders * 100 / 20, 0)" } },
//       "rows": [ { "when": "hasPermission('Order.View') and figures.orders > 0",
//                   "columns": { "name": { "en": "{orders} open orders", "fa": "..." }, "count": "figures.orders", "url": "'/p/orders'" } } ] } }
// A figure is the column of the first row of its source, or with "join" that column of all its rows as one text. Each source is read as the signed-in user, with its own permission, gate and
// row access. A source the user may not read, one without a row and one that fails give the figure "else" (nothing when left out): one figure never takes the others along.
// args: the filters handed to the source (param:name, param:name?, literal:text), as in rows-pipeline. A figure "expr" is worked out from the figures before it.
// rows: each row stands when its "when" holds (always when left out). A column is a text { en, fa }, in which {figure} is the value of that figure, a list of texts { when, en, fa } of which
// the ones that stand are joined with "; " (a state in words, what is missing), or an expression over figures, param, user (user.roles; hasPermission('Module.Action')) and site (ValuesComputeStep).
// Rows without figures are a fixed list, such as the names of the parts of a page. Sources read by several figures with the same args are read once. Without rows the answer is the one row of the figures. "permission": the record sources that name none are read under it, as in rows-pipeline.
public sealed class FiguresProvider(IServiceScopeFactory scopes, ILogger<FiguresProvider>? logger = null) : IGridDataProvider, IReadsUnderPermission
{
    public const string ProviderKey = "figures";
    public const int MaxFigures = 60, MaxRows = 60, MaxColumns = 20, JoinedRows = 200;
    public static readonly string[] Roots = ["figures", "param", "user", "site"];
    private static readonly Regex Name = new("^[A-Za-z][A-Za-z0-9_-]{0,60}$", RegexOptions.Compiled);
    private static readonly Regex Placeholder = new(@"\{([A-Za-z][A-Za-z0-9_-]*)\}", RegexOptions.Compiled);
    private static readonly CatalogInputs Parameters = CatalogInputs.Of("source:figures"), FigureInputs = CatalogInputs.Of("figures.figure"), RowInputs = CatalogInputs.Of("figures.row");
    private static readonly AsyncLocal<int> Depth = new();   // figures over figures are allowed, one that reads itself ends here

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        void Wrong(string at, string message) => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));
        void Known(JsonObject node, CatalogInputs inputs, string at) { foreach (var name in inputs.Unknown(node)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not an input here.")); }
        void Expression(JsonNode? node, string at)
        {
            if (EntityJson.Str(node) is not { Length: > 0 } source) Wrong(at, "An expression over figures, param and user is expected.");
            else if (!ExpressionCompiler.TryCompile(source, out _, out var problem, Roots)) errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
        }

        var names = new HashSet<string>(StringComparer.Ordinal);

        if (parameters is null) { errors.Add(new("/figures", "required", "Def_Err_Required", "figures is required.")); return errors; }
        Known(parameters, Parameters, "");
        RecordAccess.CheckPermission(parameters[RecordAccess.Permission], "/permission", errors);
        if (parameters["figures"] is null && parameters["rows"] is not null) { }   // a fixed list
        else if (parameters["figures"] is not JsonObject { Count: > 0 and <= MaxFigures } figures) errors.Add(new("/figures", "required", "Def_Err_Required", $"figures is an object of 1 to {MaxFigures} named figures."));
        else
            foreach (var (name, node) in figures)
            {
                var at = "/figures/" + name;
                names.Add(name);
                if (!Name.IsMatch(name) || node is not JsonObject figure) { Wrong(at, "A figure is a name (letters, digits) and an object."); continue; }
                Known(figure, FigureInputs, at);
                if (figure["expr"] is { } expr)
                {
                    Expression(expr, at + "/expr");
                    if (figure["source"] is not null) Wrong(at, "A figure is read from a source or worked out with expr, not both.");
                    continue;
                }
                if (!Slug.IsValid(EntityJson.Str(figure["source"]))) errors.Add(new(at + "/source", "required", "Def_Err_Required", "source is the key of a grid data source."));
                if (EntityJson.Str(figure["column"]) is not { } column || !Name.IsMatch(column)) errors.Add(new(at + "/column", "required", "Def_Err_Required", "column is the column of the source the figure reads."));
                if (figure["args"] is { } args && (args is not JsonObject map || map.Any(a => EntityJson.Str(a.Value) is not { } text || !(text.StartsWith("param:", StringComparison.Ordinal) && text.TrimEnd('?').Length > 6 || text.StartsWith("literal:", StringComparison.Ordinal)))))
                    Wrong(at + "/args", "args maps a filter of the source to param:name, param:name? or literal:text.");
                if (figure["join"] is { } join && EntityJson.Str(join) is not { Length: > 0 and <= 10 }) Wrong(at + "/join", "join is the text between the values, 1 to 10 characters.");
            }
        if (parameters["rows"] is { } rows) errors.AddRange(CheckRows(rows, "/rows", names));
        return errors;
    }

    /// <summary>The check of a list of rows (<see cref="Rows"/>), also for a part of another engine with the same list; <paramref name="names"/> are the figures a text may show (null: not checked).</summary>
    public static List<DefinitionFieldError> CheckRows(JsonNode node, string place, IReadOnlySet<string>? names)
    {
        var errors = new List<DefinitionFieldError>();
        void Wrong(string at, string message) => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));
        void Known(JsonObject given, string at) { foreach (var name in RowInputs.Unknown(given)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not an input here.")); }
        void Expression(JsonNode? given, string at)
        {
            if (EntityJson.Str(given) is not { Length: > 0 } source) Wrong(at, "An expression over figures, param and user is expected.");
            else if (!ExpressionCompiler.TryCompile(source, out _, out var problem, Roots)) errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
        }
        void Words(JsonObject text, string at)
        {
            DataSourceDefinitionKind.CheckLabel(text, at, errors);
            if (names is null) return;
            foreach (var asked in text.SelectMany(t => Placeholder.Matches(EntityJson.Str(t.Value) ?? "")).Select(m => m.Groups[1].Value).Where(n => !names.Contains(n)).Distinct())
                errors.Add(new(at, "unknown-field", "Def_Err_UnknownField", $"'{asked}' is not one of the figures."));
        }

        if (node is not JsonArray { Count: > 0 and <= MaxRows } rows) { Wrong(place, $"rows is a list of 1 to {MaxRows} rows."); return errors; }
        for (var i = 0; i < rows.Count; i++)
        {
            var at = $"{place}/{i}";
            if (rows[i] is not JsonObject row) { Wrong(at, "A row is an object of columns and when."); continue; }
            Known(row, at);
            if (row["when"] is { } when) Expression(when, at + "/when");
            if (row["columns"] is not JsonObject { Count: > 0 and <= MaxColumns } columns || columns.Any(c => !Name.IsMatch(c.Key))) { Wrong(at + "/columns", $"columns is an object of 1 to {MaxColumns} columns."); continue; }
            foreach (var (name, value) in columns)
            {
                var column = $"{at}/columns/{name}";
                if (value is JsonObject text) Words(text, column);
                else if (value is JsonArray texts)
                    for (var t = 0; t < texts.Count; t++)
                    {
                        if (texts[t] is not JsonObject part) { Wrong($"{column}/{t}", "A text of a list is { when, en, fa }."); continue; }
                        if (part["when"] is { } stands) Expression(stands, $"{column}/{t}/when");
                        Words(Plain(part), $"{column}/{t}");
                    }
                else Expression(value, column);
            }
        }
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        if (Depth.Value >= RowsPipelineProvider.MaxDepth) throw new GridQueryException("The figures read themselves.");
        Depth.Value++;
        try
        {
            var given = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var filter in request.Grid.Filters) given[filter.Field] = filter.Value;
            var figures = JsonNode.Parse(request.Parameters.GetValueOrDefault("figures") ?? "{}") as JsonObject ?? [];
            var rows = JsonNode.Parse(request.Parameters.GetValueOrDefault("rows") ?? "null") as JsonArray;
            using var scope = ActionScope.Open(scopes);
            var executor = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
            var under = request.Parameters.GetValueOrDefault(RecordAccess.Permission);
            var held = await HeldAsync(scope.ServiceProvider, figures.Select(f => EntityJson.Str(f.Value?["expr"])).Concat(Expressions(rows)), request.Roles);
            var param = given.ToDictionary(g => g.Key, g => (object?)g.Value, StringComparer.Ordinal);
            var user = new Dictionary<string, object?> { ["roles"] = request.Roles.ToList(), ["name"] = request.UserName };

            var site = ValuesComputeStep.Site(scope.ServiceProvider.GetService<IConfiguration>());
            var roots = (IReadOnlyDictionary<string, object?> of) => Context(of, param, user, site, held);
            var read = new Dictionary<string, IReadOnlyList<Dictionary<string, object?>>>(StringComparer.Ordinal);
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (name, node) in figures)
                if (node is JsonObject figure)
                    values[name] = (EntityJson.Str(figure["expr"]) is { } expr ? Value(expr, roots(values)) : await ReadAsync(executor, read, name, figure, given, request, under, ct)) ?? Else(figure["else"]);

            var finished = rows is null ? [values] : Rows(rows, values, roots(values), request.Culture);
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var used in Regex.Matches(figures.ToJsonString() + rows?.ToJsonString(), @"\bparam[:.]([A-Za-z][A-Za-z0-9_-]*)").Select(m => m.Groups[1].Value)) taken.Add(used);
            return GridRows.Page(finished, request.Grid, taken);
        }
        finally { Depth.Value--; }
    }

    /// <summary>The rows that stand, in their order, with their columns worked out. Pure.</summary>
    public static List<Dictionary<string, object?>> Rows(JsonArray rows, IReadOnlyDictionary<string, object?> figures, ExpressionContext context, string? culture)
        => rows.OfType<JsonObject>().Where(row => Stands(row, context))
            .Select(row => (row["columns"] as JsonObject ?? []).ToDictionary(c => c.Key, c => c.Value switch
            {
                JsonObject text => Text(text, figures, culture),
                JsonArray texts => string.Join("; ", texts.OfType<JsonObject>().Where(t => Stands(t, context)).Select(t => Text(Plain(t), figures, culture))),
                _ => Value(EntityJson.Str(c.Value) ?? "null", context),
            }, StringComparer.Ordinal))
            .ToList();

    private static bool Stands(JsonObject node, ExpressionContext context) => EntityJson.Str(node["when"]) is not { } when || Holds(when, context);

    // a text of a list without its condition
    private static JsonObject Plain(JsonObject part) => new(part.Where(p => p.Key != "when").Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));

    /// <summary>The text in the reader's language with each {figure} replaced by its value (nothing for an empty one). Pure.</summary>
    public static string Text(JsonObject text, IReadOnlyDictionary<string, object?> figures, string? culture)
        => Placeholder.Replace(RecordLookups.LabelFor(text, culture), m => Convert.ToString(figures.GetValueOrDefault(m.Groups[1].Value), CultureInfo.InvariantCulture) ?? "");

    private async Task<object?> ReadAsync(DataSourceExecutor executor, Dictionary<string, IReadOnlyList<Dictionary<string, object?>>> done, string name, JsonObject figure, IReadOnlyDictionary<string, string?> given, GridDataRequest request, string? under, CancellationToken ct)
    {
        if (RowsPipelineProvider.Filters(figure["args"] as JsonObject, given) is not { } filters) return null;
        var join = EntityJson.Str(figure["join"]);
        filters.Add(new("pageSize", (join is null ? 1 : JoinedRows).ToString(CultureInfo.InvariantCulture)));
        var source = EntityJson.Str(figure["source"])!;
        var once = source + "|" + string.Join("|", filters.Select(f => f.Key + "=" + f.Value));
        try
        {
            if (!done.TryGetValue(once, out var items))
            {
                done[once] = [];   // a source that fails is not asked again by the next figure
                var result = await executor.QueryAsync(source, filters, request.Culture, request.Roles, request.UserName, "core", ct, under);
                done[once] = items = result.Status == DataStatus.Ok ? (result.Items ?? []).Select(GridRows.Of).ToList() : [];
            }
            if (items.Count == 0) return null;
            var column = EntityJson.Str(figure["column"])!;
            var read = items.Select(i => i.GetValueOrDefault(column));
            if (join is null) return read.First();
            var texts = read.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)).Where(t => !string.IsNullOrEmpty(t)).ToList();
            return texts.Count == 0 ? null : string.Join(join, texts);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "The figure {Figure} could not be read from {Source}.", name, source);
            return null;
        }
    }

    private static object? Else(JsonNode? node) => ExpressionValues.FromJson(node);

    /// <summary>What an expression of the provider reads.</summary>
    public static ExpressionContext Context(IReadOnlyDictionary<string, object?> figures, IReadOnlyDictionary<string, object?> param, IReadOnlyDictionary<string, object?> user, IReadOnlyDictionary<string, object?> site,
        IReadOnlyCollection<string> permissions)
        => new(new Dictionary<string, object?> { ["figures"] = figures, ["param"] = param, ["user"] = user, ["site"] = site }, DateTime.Now) { Permissions = permissions };

    /// <summary>The value of an expression; nothing when it cannot be worked out.</summary>
    internal static object? Value(string expression, ExpressionContext context, IReadOnlyCollection<string>? roots = null)
    {
        try
        {
            var value = ExpressionCompiler.Compile(expression, roots ?? Roots).Evaluate(context);
            return value is double n && !double.IsFinite(n) ? null : value;
        }
        catch (ExpressionException) { return null; }
    }

    private static bool Holds(string expression, ExpressionContext context)
    {
        try { return ExpressionCompiler.Compile(expression, Roots).EvaluateCondition(context); }
        catch (ExpressionException) { return false; }
    }

    // the texts of the rows that may ask hasPermission
    private static IEnumerable<string?> Expressions(JsonArray? rows)
        => (rows ?? []).OfType<JsonObject>().SelectMany(r => (r["columns"] as JsonObject ?? [])
            .SelectMany(c => c.Value is JsonArray texts ? texts.OfType<JsonObject>().Select(t => EntityJson.Str(t["when"])) : [c.Value is JsonObject ? null : EntityJson.Str(c.Value)]).Append(EntityJson.Str(r["when"])));

    /// <summary>The permissions the expressions ask for and the reader holds, each resolved once.</summary>
    internal static async Task<IReadOnlyCollection<string>> HeldAsync(IServiceProvider services, IEnumerable<string?> expressions, IReadOnlyCollection<string> roles)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asked in expressions.OfType<string>().SelectMany(e => ExpressionCompiler.TryCompile(e, out var compiled, out _) ? compiled!.Permissions : []).Distinct(StringComparer.Ordinal))
            if (asked.Split('.') is [var module, var action] && await services.GetRequiredService<IPermissionService>().HasPermissionAsync(roles, module, action)) held.Add(asked);
        return held;
    }
}
