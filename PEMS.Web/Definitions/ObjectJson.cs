using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1087: object-json, an answer of GET /x/{key} (FileHostController): one JSON object put together from grid data sources, for a script of a page that wants all its data at once.
//   { "kind": "provider", "provider": "object-json", "parameters": {
//       "failed": "failedSections",
//       "object": {
//         "orderId": "if(isEmpty(param.orderId), null, number(param.orderId))",                                       an expression
//         "orders": { "name": "Orders", "permission": ["Order.View", "Order.Approve"],                                an object of its own; null without one of the permissions
//                     "from": [ { "source": "orders-totals", "args": { "project": "param:projectId?" } } ],            the columns of the first row of each source become properties
//                     "object": { "share": "round(figures.open * 100 / figures.total, 0)",
//                                 "byState": { "rows": "orders-by-state", "columns": { "label": "row.state", "value": "row.number" } } } },
//         "attention": { "list": [ { "when": "figures.orders.late > 0", "columns": { "key": "'Late'", "rank": "0", "count": "figures.orders.late" } } ], "sort": ["rank", "-count"] } } } }
// The parts are worked out in their order. A part is
//   a text            an expression over figures (the parts before it in the same object), param, user, site (site.now: the moment of the answer) and hasPermission('Module.Action');
//   { "object" }      an object, with "from" the first rows it starts with;
//   { "rows" }        the rows of a grid source, "columns" (name to an expression, also over row) in place of its own columns, at most "maxRows";
//   { "list" }        rows worked out from the figures, in the shape of the rows of the provider figures, in the order of "sort".
// Of a part that is not a text:
//   "when"            the part is empty (null, or no rows) while the expression does not hold;
//   "permission"      one Module.Action or several, of which the reader holds at least one; else the part is empty. The sources inside are read under that permission (as the sources of a
//                     rows-pipeline are), so they need no permission of their own, and nobody reads them on their own without the right of their model;
//   "name"            a part that cannot be read is left empty and its name stands in the property "failed"; without a name the part around it fails, and at the top the whole answer.
public sealed class ObjectJsonProvider : IDataSourceProvider
{
    public const string ProviderKey = "object-json";
    public const int MaxParts = 60, MaxDepth = 4, MaxRows = 500, DefaultRows = 200;
    public static readonly string[] Roots = [.. FiguresProvider.Roots, "row"];
    private static readonly Regex Name = new("^[A-Za-z][A-Za-z0-9_-]{0,60}$", RegexOptions.Compiled), Permission = new(@"^[A-Za-z][A-Za-z0-9]*\.[A-Za-z][A-Za-z0-9]*$", RegexOptions.Compiled);
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:object-json"), PartInputs = CatalogInputs.Of("object-json.part"), FromInputs = CatalogInputs.Of("object-json.from");

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>It has no choices; it is read through <c>GET /x/{key}</c>.</summary>
    public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldOption>>([]);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        void Wrong(string at, string message) => errors.Add(new(at, "wrong-type", "Def_Err_Type", message));
        void Known(JsonObject node, CatalogInputs inputs, string at) { foreach (var name in inputs.Unknown(node)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not an input here.")); }
        void Expression(JsonNode? node, string at, IReadOnlyCollection<string> roots)
        {
            if (EntityJson.Str(node) is not { Length: > 0 } source) Wrong(at, "An expression is expected.");
            else if (!ExpressionCompiler.TryCompile(source, out _, out var problem, roots)) errors.Add(new(at, problem!.Code, "Def_Err_Expression", problem.Message));
        }
        void Source(JsonNode? key, JsonNode? args, string at, string input)
        {
            if (!Slug.IsValid(EntityJson.Str(key))) errors.Add(new($"{at}/{input}", "required", "Def_Err_Required", $"{input} is the key of a grid data source."));
            if (args is not null && (args is not JsonObject map || map.Any(a => EntityJson.Str(a.Value) is not { } text || !(text.StartsWith("param:", StringComparison.Ordinal) && text.TrimEnd('?').Length > 6 || text.StartsWith("literal:", StringComparison.Ordinal)))))
                Wrong(at + "/args", "args maps a filter of the source to param:name, param:name? or literal:text.");
        }
        void Object(JsonNode? node, string at, int depth)
        {
            if (node is not JsonObject { Count: > 0 and <= MaxParts } parts || depth > MaxDepth) { errors.Add(new(at, "required", "Def_Err_Required", $"object names 1 to {MaxParts} parts, at most {MaxDepth} deep.")); return; }
            foreach (var (name, part) in parts) Part(part, $"{at}/{name}", name, depth);
        }
        void Part(JsonNode? node, string at, string name, int depth)
        {
            if (!Name.IsMatch(name)) Wrong(at, "A part has a name of letters, digits, - and _.");
            if (node is not JsonObject part) { Expression(node, at, FiguresProvider.Roots); return; }
            Known(part, PartInputs, at);
            if (new[] { "object", "rows", "list" }.Count(k => part[k] is not null) != 1) { Wrong(at, "A part is an expression, or has one of object, rows and list."); return; }
            if (part["when"] is { } when) Expression(when, at + "/when", FiguresProvider.Roots);
            if (part["name"] is { } called && EntityJson.Str(called) is not { Length: > 0 and <= 60 }) Wrong(at + "/name", "name is a short text.");
            if (part["permission"] is { } asked && (Permissions(asked) is not { Count: > 0 and <= 5 } several || several.Any(p => !Permission.IsMatch(p)))) errors.Add(new(at + "/permission", "invalid-name", "Def_Err_Key", "permission is Module.Action, or a list of up to five."));
            if (part["from"] is { } from)
            {
                if (part["object"] is null || from is not JsonArray { Count: > 0 and <= 10 } sources) Wrong(at + "/from", "from lists the sources an object starts with, 1 to 10.");
                else
                    for (var i = 0; i < sources.Count; i++)
                        if (sources[i] is JsonObject one) { Known(one, FromInputs, $"{at}/from/{i}"); Source(one["source"], one["args"], $"{at}/from/{i}", "source"); }
                        else Wrong($"{at}/from/{i}", "An entry of from is { source, args }.");
            }
            if (part["object"] is { } inner) Object(inner, at + "/object", depth + 1);
            if (part["list"] is { } list)
            {
                foreach (var error in FiguresProvider.CheckRows(list, at + "/list", null)) errors.Add(error);
                if (part["sort"] is { } sort && (sort is not JsonArray { Count: > 0 } order || order.Any(o => EntityJson.Str(o) is not { } by || !Name.IsMatch(by.TrimStart('-'))))) Wrong(at + "/sort", "sort lists columns, with - for descending.");
            }
            else if (part["sort"] is not null) Wrong(at + "/sort", "sort belongs to list; the rows of a source come in its own order.");
            if (part["rows"] is not { } key)
            {
                foreach (var extra in new[] { "args", "columns", "maxRows" }.Where(k => part[k] is not null)) Wrong($"{at}/{extra}", $"{extra} belongs to rows.");
                return;
            }
            Source(key, part["args"], at, "rows");
            if (part["maxRows"] is { } max && !(max is JsonValue v && v.TryGetValue<int>(out var n) && n is >= 1 and <= MaxRows)) Wrong(at + "/maxRows", $"maxRows is a whole number from 1 to {MaxRows}.");
            if (part["columns"] is not { } columns) return;
            if (columns is not JsonObject { Count: > 0 } named || named.Any(c => !Name.IsMatch(c.Key))) { Wrong(at + "/columns", "columns maps a name to an expression over row."); return; }
            foreach (var (column, expression) in named) Expression(expression, $"{at}/columns/{column}", Roots);
        }

        var p = parameters ?? [];
        Known(p, Properties, "");
        if (p["failed"] is { } failed && (EntityJson.Str(failed) is not { } property || !Name.IsMatch(property))) Wrong("/failed", "failed is the name of a property.");
        Object(p["object"], "/object", 1);
        return errors;
    }

    private static List<string>? Permissions(JsonNode? node) => node switch
    {
        JsonArray list => list.Select(EntityJson.Str).OfType<string>().ToList() is { } named && named.Count == list.Count ? named : null,
        not null => EntityJson.Str(node) is { } one ? [one] : null,
        _ => [],
    };

    /// <summary>A source that could not be read; the named part around it answers it.</summary>
    private sealed class PartFailedException(string source, DataStatus status, Exception? inner = null) : Exception($"The data source '{source}' was not read ({status}).", inner)
    {
        public DataStatus Status => status;
    }

    private sealed record Reading(IServiceProvider Services, DataSourceExecutor Executor, DataSourceRequest Request, IReadOnlyDictionary<string, string?> Given, IReadOnlyDictionary<string, object?> Param,
        IReadOnlyDictionary<string, object?> User, IReadOnlyDictionary<string, object?> Site, IReadOnlyCollection<string> Held, List<string> Failed, ILogger? Logger, CancellationToken Ct);

    /// <summary>The object (null: a source of an unnamed part could not be read, a 404), or that such a source refuses this reader.</summary>
    public static async Task<(IReadOnlyDictionary<string, object?>? Answer, bool Refused)> ReadAsync(IServiceProvider services, JsonObject parameters, DataSourceRequest request, CancellationToken ct)
    {
        if (parameters["object"] is not JsonObject parts) return (null, false);
        var given = new Dictionary<string, string?>(request.Query ?? new Dictionary<string, string?>(), StringComparer.OrdinalIgnoreCase);
        var site = ValuesComputeStep.Site(services.GetService<IConfiguration>());
        site["now"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        var failed = new List<string>();
        var reading = new Reading(services, services.GetRequiredService<DataSourceExecutor>(), request, given, given.ToDictionary(g => g.Key, g => (object?)g.Value, StringComparer.Ordinal),
            new Dictionary<string, object?> { ["roles"] = request.Roles.ToList(), ["name"] = request.UserName }, site, await FiguresProvider.HeldAsync(services, Expressions(parts), request.Roles),
            failed, services.GetService<ILogger<ObjectJsonProvider>>(), ct);
        try
        {
            var answer = await ObjectAsync(reading, parts, null, null);
            if (EntityJson.Str(parameters["failed"]) is { } property) answer[property] = failed;
            return (answer, false);
        }
        catch (PartFailedException ex) { return (null, ex.Status == DataStatus.Forbidden); }
    }

    // every text that may ask hasPermission: the parts, their when, columns and lists
    private static IEnumerable<string?> Expressions(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Expressions(p.Value)),
        JsonArray a => a.SelectMany(Expressions),
        _ => [EntityJson.Str(node)],
    };

    private static async Task<Dictionary<string, object?>> ObjectAsync(Reading reading, JsonObject parts, JsonArray? from, string? under)
    {
        var made = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var start in (from ?? []).OfType<JsonObject>())
            foreach (var (name, value) in (await RowsAsync(reading, EntityJson.Str(start["source"])!, start["args"] as JsonObject, 1, under)).FirstOrDefault() ?? []) made[name] = value;
        foreach (var (name, node) in parts)
            made[name] = node is JsonObject part ? await PartAsync(reading, part, made, under) : Value(reading, EntityJson.Str(node) ?? "null", made, null);
        return made;
    }

    private static async Task<object?> PartAsync(Reading reading, JsonObject part, IReadOnlyDictionary<string, object?> figures, string? under)
    {
        object? Empty() => part["object"] is null ? new List<Dictionary<string, object?>>() : null;
        if (EntityJson.Str(part["when"]) is { } when && Value(reading, when, figures, null) is not true) return Empty();
        if (part["permission"] is { } asked)
        {
            under = null;
            foreach (var one in Permissions(asked) ?? [])
                if (one.Split('.') is [var module, var action] && await reading.Services.GetRequiredService<IPermissionService>().HasPermissionAsync(reading.Request.Roles, module, action)) { under = one; break; }
            if (under is null) return Empty();
        }
        try
        {
            if (part["object"] is JsonObject inner) return await ObjectAsync(reading, inner, part["from"] as JsonArray, under);
            if (part["list"] is JsonArray list)
            {
                var rows = FiguresProvider.Rows(list, figures, Context(reading, figures, null), reading.Request.Culture);
                return part["sort"] is JsonArray sort ? RowsPipelineStages.Sorted(rows, sort) : rows;
            }
            var max = part["maxRows"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : DefaultRows;
            var read = await RowsAsync(reading, EntityJson.Str(part["rows"])!, part["args"] as JsonObject, max, under);
            return part["columns"] is not JsonObject columns ? read
                : read.Select(row => columns.ToDictionary(c => c.Key, c => Value(reading, EntityJson.Str(c.Value) ?? "null", figures, row), StringComparer.Ordinal)).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException && EntityJson.Str(part["name"]) is not null)
        {
            var name = EntityJson.Str(part["name"])!;
            reading.Logger?.LogWarning(ex, "The part {Part} of the answer could not be read.", name);
            if (!reading.Failed.Contains(name)) reading.Failed.Add(name);
            return Empty();
        }
    }

    private static async Task<List<Dictionary<string, object?>>> RowsAsync(Reading reading, string source, JsonObject? args, int max, string? under)
    {
        if (RowsPipelineProvider.Filters(args, reading.Given) is not { } filters) return [];   // a required value of the request is not given
        filters.Add(new("pageSize", max.ToString(CultureInfo.InvariantCulture)));
        DataResult result;
        try { result = await reading.Executor.QueryAsync(source, filters, reading.Request.Culture, reading.Request.Roles, reading.Request.UserName, "core", reading.Ct, under); }
        catch (Exception ex) when (ex is not OperationCanceledException) { throw new PartFailedException(source, DataStatus.Invalid, ex); }
        return result.Status == DataStatus.Ok ? (result.Items ?? []).Take(max).Select(GridRows.Of).ToList() : throw new PartFailedException(source, result.Status);
    }

    private static ExpressionContext Context(Reading reading, IReadOnlyDictionary<string, object?> figures, Dictionary<string, object?>? row)
        => row is null ? FiguresProvider.Context(figures, reading.Param, reading.User, reading.Site, reading.Held)
            : new(new Dictionary<string, object?> { ["figures"] = figures, ["param"] = reading.Param, ["user"] = reading.User, ["site"] = reading.Site, ["row"] = row }, DateTime.Now) { Permissions = reading.Held };

    private static object? Value(Reading reading, string expression, IReadOnlyDictionary<string, object?> figures, Dictionary<string, object?>? row)
        => FiguresProvider.Value(expression, Context(reading, figures, row), Roots);
}
