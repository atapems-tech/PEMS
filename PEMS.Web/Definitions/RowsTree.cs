using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1111 (ERP finish B3): the rows of grid data sources as nested JSON for a script of a page (a chart, a picker). A data source of kind provider, served by GET /x/{key}:
//   { "kind": "provider", "provider": "rows-tree", "permission": "X.View", "parameters": {
//       "source": "chart-groups", "pass": ["disciplineId"],               the rows of this grid source; request parameters handed on to it
//       "id": "id", "parent": "parentId", "children": "children",         a tree in the rows themselves: a row is put into the children of the row its parent column names
//       "lists": { "teams": { "source": "chart-teams", "on": "groupId",   the rows of another source, put into each row whose id their "on" column holds; a list has the same inputs again
//                  "id": "id", "parent": "parentId", "lists": { ... } } } } }
// With "source" alone the answer is the flat list. Every source is read as the signed-in user (its own permission, roles, gate and row access): a refused first source refuses the answer, a
// refused list is empty. A row whose parent is not among the rows is a root; the rows of a loop are left out. The columns are those of the sources ("as", computed).
public sealed class RowsTreeProvider : IDataSourceProvider
{
    public const string ProviderKey = "rows-tree";
    public const int MaxDepth = 4, MaxLists = 5, MaxPass = 10;
    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:rows-tree"), ListProperties = CatalogInputs.Of("source:rows-tree.list");
    private static readonly Regex Name = new("^[A-Za-z][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>A tree has no choices; it is read through <c>GET /x/{key}</c>.</summary>
    public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldOption>>([]);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) { errors.Add(new("/source", "required", "Def_Err_Required", "source is required.")); return errors; }
        if (parameters["pass"] is { } pass && (pass is not JsonArray names || names.Count is < 1 or > MaxPass || names.Any(n => !IsName(n))))
            errors.Add(new("/pass", "wrong-type", "Def_Err_Type", $"pass is a list of 1 to {MaxPass} request parameter names handed on to the first source."));
        CheckLevel(parameters, "", Properties, 1, errors);
        return errors;
    }

    private static bool IsName(JsonNode? node) => EntityJson.Str(node) is { } text && Name.IsMatch(text);

    private static void CheckLevel(JsonObject level, string at, CatalogInputs allowed, int depth, List<DefinitionFieldError> errors)
    {
        foreach (var p in level) if (!allowed.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not an input of rows-tree here."));
        if (!Slug.IsValid(EntityJson.Str(level["source"]))) errors.Add(new(at + "/source", "required", "Def_Err_Required", "source is the key of a grid data source."));
        foreach (var name in new[] { "id", "parent", "children", "on" })
            if (level[name] is { } column && !IsName(column)) errors.Add(new($"{at}/{name}", "invalid-name", "Def_Err_Key", $"{name} is a column of the rows (children: the name of the new list)."));
        if (level["id"] is null && (level["parent"] is not null || level["lists"] is not null)) errors.Add(new(at + "/id", "required", "Def_Err_Required", "id is the column a parent or a list points to."));
        if (level["lists"] is not { } lists) return;
        if (lists is not JsonObject named || named.Count is 0 or > MaxLists || depth >= MaxDepth) { errors.Add(new(at + "/lists", "wrong-type", "Def_Err_Type", $"lists is an object of 1 to {MaxLists} lists, at most {MaxDepth} levels deep.")); return; }
        foreach (var (name, node) in named)
        {
            var there = $"{at}/lists/{name}";
            if (!Name.IsMatch(name) || node is not JsonObject list) { errors.Add(new(there, "wrong-type", "Def_Err_Type", "A list is an object with source and on.")); continue; }
            if (list["on"] is null) errors.Add(new(there + "/on", "required", "Def_Err_Required", "on is the column of the list's rows that holds the id of the row they belong to."));
            CheckLevel(list, there, ListProperties, depth + 1, errors);
        }
    }

    /// <summary>The nested rows for the signed-in user; null when the first source refuses the user.</summary>
    public static async Task<JsonArray?> ReadAsync(IServiceProvider services, JsonObject parameters, DataSourceRequest request, IReadOnlyDictionary<string, string?> query, CancellationToken ct)
    {
        var executor = services.GetRequiredService<DataSourceExecutor>();
        if (await executor.AccessAsync(EntityJson.Str(parameters["source"]) ?? "", request.Culture, request.Roles, request.UserName, "core", ct) != DataStatus.Ok) return null;
        var passed = RowsUnionProvider.Passed(EntityJson.Names(parameters["pass"]).ToList(), query);
        var rows = new Dictionary<string, IReadOnlyList<JsonObject>>(StringComparer.Ordinal);
        async Task ReadLevelAsync(JsonObject level, string at, IReadOnlyList<KeyValuePair<string, string?>> values)
        {
            var read = await RowsUnionList.AllAsync(executor, EntityJson.Str(level["source"])!, values, request.Culture, request.Roles, request.UserName, ct);
            rows[at] = read.Select(r => JsonSerializer.SerializeToNode(r, Web)).OfType<JsonObject>().ToList();
            foreach (var (name, list) in level["lists"] as JsonObject ?? []) if (list is JsonObject inner) await ReadLevelAsync(inner, $"{at}/{name}", []);
        }
        await ReadLevelAsync(parameters, "", passed);
        return Build(parameters, at => rows.GetValueOrDefault(at) ?? []);
    }

    /// <summary>The nested answer from the rows of each level (<c>""</c> the first source, <c>/teams</c> a list, <c>/teams/positions</c> a list of a list). Pure.</summary>
    public static JsonArray Build(JsonObject parameters, Func<string, IReadOnlyList<JsonObject>> rowsOf)
        => new([.. Level(parameters, "", rowsOf)[""]]);

    /// <summary>The finished rows of a level by the value of its <c>on</c> column (<c>""</c> for the first level).</summary>
    private static ILookup<string, JsonNode?> Level(JsonObject level, string at, Func<string, IReadOnlyList<JsonObject>> rowsOf)
    {
        string? id = EntityJson.Str(level["id"]), parent = EntityJson.Str(level["parent"]), on = at.Length == 0 ? null : EntityJson.Str(level["on"]);
        var children = EntityJson.Str(level["children"]) ?? "children";
        var lists = (level["lists"] as JsonObject ?? []).Where(l => l.Value is JsonObject).ToDictionary(l => l.Key, l => Level((JsonObject)l.Value!, $"{at}/{l.Key}", rowsOf), StringComparer.Ordinal);
        var rows = rowsOf(at);
        var ids = id is null ? [] : rows.Select(r => Text(r, id)).Where(k => k.Length > 0).ToHashSet(StringComparer.Ordinal);
        var below = parent is null ? null : rows.Where(r => Text(r, parent) is var p && p.Length > 0 && ids.Contains(p)).ToLookup(r => Text(r, parent), StringComparer.Ordinal);
        JsonNode Finish(JsonObject row)
        {
            var made = (JsonObject)row.DeepClone();
            var own = id is null ? "" : Text(row, id);
            foreach (var (name, found) in lists) made[name] = new JsonArray([.. found[own].Select(n => n!.DeepClone())]);
            if (below is not null) made[children] = new JsonArray([.. below[own].Select(Finish)]);
            return made;
        }
        var roots = below is null ? rows : rows.Where(r => Text(r, parent!) is var p && (p.Length == 0 || !ids.Contains(p)));
        return roots.ToLookup(r => on is null ? "" : Text(r, on), r => (JsonNode?)Finish(r), StringComparer.Ordinal);
    }

    private static string Text(JsonObject row, string column) => row[column] is JsonValue value ? Convert.ToString(EntityJson.Str(value) ?? value.ToJsonString(), CultureInfo.InvariantCulture) ?? "" : "";
}
