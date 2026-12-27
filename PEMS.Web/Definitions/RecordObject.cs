using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// one record as ONE JSON object for a script of a page (a context drawer). A data source of kind provider:
//   { "kind": "provider", "provider": "record-object", "parameters": {
//       "recordType": "help.article",
//       "require": ["key"],                                                 request parameters that must not be blank (a blank one answers { found: false })
//       "where": { "help-key": "param:key", "is-published": true },          the record where (param: values from the request)
//       "sort": [ { "first": { "article-type": "Page" } }, "display-order" ], which row wins when several match: rows with the value first, then fields
//       ("-field" = descending)
//       "fields": { "code": "code", "title": "title" }, JSON name to field (a text field with a Persian twin reads in the reader's language)
//       "add": { "url": "/docs/article?code={code|url}", "languageCode": "$language" }, JSON name to a text with {field} ({field|url} escaped), or "$language"
//       "lists": { "related": { "linkedFrom": "related", "where": { "is-published": true }, "fields": { "code": "code", "title": "title" }, "limit": 20 } },
//       "flags": { "hasVisual": { "recordType": "help.visual", "parent": "article", "where": { "is-published": true } } },
//       "found": "found" } }
// It is served by GET /x/{key} (the file host). No matching row answers { "found": false }; else found is true, with the fields, the added texts, each list as
// an array of objects (the rows a link-list field of the record points to, read with their own read right and row access) and each flag as a bool (a child row
// exists). Gate: the model's read right.

public sealed class RecordObjectProvider(IServiceScopeFactory? scopes = null) : DefinitionHandler(ProviderKey), IDataSourceProvider,
    IAccessGate<DataSourceRequest>
{
    /// <summary>The gate the surface asks: the read right of the model the parameters name (the read itself checks it again with the row access).</summary>
    public Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct) => scopes is null ? Task.FromResult(true)
        : RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public const string ProviderKey = "record-object";
    public const int MaxNames = 30, MaxLists = 5, MaxListRows = 200, DefaultListRows = 50;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:record-object");
    private static readonly Regex JsonName = new("^[A-Za-z][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);
    private static readonly Regex Slot = new(@"\{([A-Za-z][A-Za-z0-9-]*)(\|url)?\}", RegexOptions.Compiled);

    /// <summary>An object source has no choices; it is read through <c>GET /x/{key}</c>.</summary>
    public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldOption>>([]);

    private static void CheckMap(JsonNode? node, string at, bool required, List<DefinitionFieldError> errors)
    {
        if (node is null) { if (required) errors.Required(at, "fields is an object: a JSON name to a field of the record."); return; }
        if (node is not JsonObject map || map.Count is 0 or > MaxNames || map.Any(m => !JsonName.IsMatch(m.Key) || !RecordSql.IsName(Str(m.Value))))
            errors.WrongType(at, $"fields is an object of 1 to {MaxNames} entries: a JSON name to a field of the record.");
    }

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        if (parameters is null) return;
        errors.ExpectOnly(parameters, Properties, "", "a parameter of record-object");
        CheckMap(parameters["fields"], "/fields", true, errors);
        if (parameters["where"] is not JsonObject where || !RecordFilter.IsWhere(where))
            errors.Required("/where", "where picks the record. " + RecordFilter.WhereShape);
        if (parameters["require"] is { } require
            && (require is not JsonArray names || names.Count is 0 or > 5 || names.Any(n => Str(n) is not { Length: > 0 } name || !JsonName.IsMatch(name))))
            errors.WrongType("/require", "require is a list of 1 to 5 request parameter names that must not be blank.");
        if (parameters["sort"] is { } sort
            && (sort is not JsonArray entries || entries.Count is 0 or > 5 || entries.Any(e => !(Str(e) is { } s && RecordSql.IsName(s.TrimStart('-'))
                || e is JsonObject { Count: 1 } o && o["first"] is JsonObject { Count: 1 } first && RecordSql.IsName(first.First().Key)
                    && first.First().Value is null or JsonValue))))
            errors.WrongType("/sort", "sort is a list of 1 to 5 entries: a field, \"-field\", or { \"first\": { field: value } }.");
        if (parameters["add"] is { } add
            && (add is not JsonObject added || added.Count is 0 or > MaxNames
            || added.Any(a => !JsonName.IsMatch(a.Key) || Str(a.Value) is not { Length: > 0 and <= 500 })))
            errors.WrongType("/add", "add is an object: a JSON name to a text with {field} slots ({field|url} escaped), or \"$language\".");
        if (parameters["found"] is { } found && (Str(found) is not { } foundName || !JsonName.IsMatch(foundName)))
            errors.WrongType("/found", "found is the JSON name of the yes/no answer (found when left out).");
        if (parameters["lists"] is { } lists)
        {
            if (lists is not JsonObject named || named.Count is 0 or > MaxLists) errors.WrongType("/lists", $"lists is an object of 1 to {MaxLists} lists.");
            else foreach (var (name, node) in named)
            {
                var at = "/lists/" + name;
                if (!JsonName.IsMatch(name) || node is not JsonObject list || !RecordSql.IsName(Str(list["linkedFrom"]))
                    || CatalogInputs.Of("source:record-object.list").Unknown(list).Any()
                    || list["where"] is { } lw && !RecordFilter.IsWhere(lw) || list["limit"] is { } limit
                        && !(limit is JsonValue lv && lv.TryGetValue<int>(out var n) && n is >= 1 and <= MaxListRows))
                { errors.WrongType(at, $"A list is {{ linkedFrom (a link-list field of the record), where, fields, limit (1 to {MaxListRows}) }}."); continue; }
                CheckMap(list["fields"], at + "/fields", true, errors);
            }
        }
        if (parameters["flags"] is { } flags)
        {
            if (flags is not JsonObject named || named.Count is 0 or > MaxLists) errors.WrongType("/flags", $"flags is an object of 1 to {MaxLists} flags.");
            else foreach (var (name, node) in named)
                if (!JsonName.IsMatch(name) || node is not JsonObject flag || !RecordSql.IsTypeKey(Str(flag["recordType"]))
                    || !RecordSql.IsName(Str(flag["parent"]))
                    || CatalogInputs.Of("source:record-object.flag").Unknown(flag).Any() || flag["where"] is { } fw && !RecordFilter.IsWhere(fw))
                    errors.WrongType("/flags/" + name, "A flag is { recordType, parent, where }: a row of the child model points to the record.");
        }
        var all = new[] { "fields", "add", "lists", "flags" }.SelectMany(k => (parameters[k] as JsonObject)?.Select(p => p.Key) ?? [])
            .Append(Str(parameters["found"]) ?? "found").ToList();
        if (all.Count != all.Distinct(StringComparer.Ordinal).Count())
            errors.Duplicate("/fields", "A JSON name is used once among fields, add, lists, flags and found.");
    }

    /// <summary>The ORDER BY of the pick: rows with a <c>first</c> value before the others, then the sort fields, then the id.</summary>
    public static string OrderSql(RecordType type, JsonArray? sort, RecordFilter filter, string? culture)
    {
        var order = new List<string>();
        foreach (var entry in sort ?? [])
        {
            if (entry is JsonObject o && o["first"] is JsonObject first && first.FirstOrDefault() is { Key: { } field } pair
                && RecordFields.Of(type, field) is { } preferred)
            {
                var value = RecordValues.ConvertHeld(preferred, AsText(pair.Value), null);
                if (value is not (null or EntityJson.NotConvertible))
                    order.Add($"CASE WHEN {RecordSql.Column(type, field)} = {filter.Param(value)} THEN 0 ELSE 1 END");
            }
            else if (Str(entry) is { } name && RecordFields.Of(type, name.TrimStart('-')) is not null)
                order.Add(RecordFields.Shown(type, name.TrimStart('-'), culture) + (name.StartsWith('-') ? " DESC" : " ASC"));
        }
        return string.Join(", ", RecordGridProvider.WithId(order, RecordSql.Column(type, "id")));
    }

    /// <summary>An added text: <c>$language</c> is the reader's language; <c>{field}</c> the row's value, <c>{field|url}</c> the value escaped for an
    /// address.</summary>
    public static string Added(string template, IReadOnlyDictionary<string, object?> row, string culture)
        => template == "$language" ? (culture.Length >= 2 ? culture[..2] : culture)
            : Slot.Replace(template, m => { var text = EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(m.Groups[1].Value)));
                return m.Groups[2].Success ? Uri.EscapeDataString(text) : text; });

    private static JsonNode? Json(object? value) => RecordValues.Shown(value) switch
    {
        null => null,
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create(i),
        long l => JsonValue.Create(l),
        decimal d => JsonValue.Create(d),
        double d => JsonValue.Create(d),
        var other => JsonValue.Create(EntityJson.Show(other)),
    };

    /// <summary>One row's mapped fields as a JSON object (a field the reader may not read is null).</summary>
    public static JsonObject Mapped(JsonObject map, IReadOnlyDictionary<string, object?> row)
    {
        var result = new JsonObject();
        foreach (var (name, field) in map) result[name] = Json(row.GetValueOrDefault(Str(field) ?? ""));
        return result;
    }

    private static async Task<List<Dictionary<string, object?>>> RowsAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? where,
        Func<string, string?> parameter, Func<RecordFilter, string> order, int top,
        IReadOnlyList<string> names, DataSourceRequest request, CancellationToken ct)
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(filter, type, request.Roles, request.UserName);
        await filter.WhereAsync(services, where, parameter, request.UserName, ct);
        var hidden = type.HiddenFrom(request.Roles);
        var columns = names.Where(n => n != "id")
            .Select(n => hidden.Contains(n) || RecordFields.Of(type, n) is null ? "NULL" : RecordFields.Shown(type, n, request.Culture));
        var orderBy = order(filter);
        var sql = $"SELECT TOP ({top.ToString(CultureInfo.InvariantCulture)}) {string.Join(", ", new[] { RecordSql.Column(type, "id") }.Concat(columns))} FROM "
            + $"{RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {orderBy};";
        return await RecordDb.RowsAsync(db, sql, parameters, ["id", .. names.Where(n => n != "id")], ct);
    }

    /// <summary>The object of the request; null when the reader may not read the model (the host answers 403).</summary>
    internal static async Task<JsonObject?> ReadAsync(IServiceProvider services, JsonObject p, DataSourceRequest request, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        if (await registry.GetAsync(Str(p["recordType"]), ct) is not { } type || !await RecordAccess.CanReadAsync(services, type, request.Roles, ct))
            return null;
        type = await RecordRowAccess.BindAsync(services, type, request.Roles, ct);
        var foundName = Str(p["found"]) ?? "found";
        var none = new JsonObject { [foundName] = false };
        string? Query(string name) => request.Query?.GetValueOrDefault(name);
        if (EntityJson.Names(p["require"]).Any(name => string.IsNullOrWhiteSpace(Query(name)))) return none;
        var db = services.GetRequiredService<PEMSDbContext>();
        var map = p["fields"] as JsonObject ?? [];
        var added = p["add"] as JsonObject ?? [];
        // the row's own columns: the mapped fields and the fields the added texts read
        var names = map.Select(m => Str(m.Value) ?? "").Concat(added.SelectMany(a => Slot.Matches(Str(a.Value) ?? "").Select(m => m.Groups[1].Value)))
            .Where(n => n == "id" || RecordFields.Of(type, n) is not null).Distinct(StringComparer.Ordinal).ToList();
        var rows = await RowsAsync(services, db, type, p["where"] as JsonObject, Query,
            filter => OrderSql(type, p["sort"] as JsonArray, filter, request.Culture), 1, names, request, ct);
        if (rows.Count == 0 || RecordLookups.Id(rows[0]["id"]) is not { } id) return none;
        var row = rows[0];
        var result = new JsonObject { [foundName] = true };
        foreach (var (name, value) in Mapped(map, row).ToList()) result[name] = value?.DeepClone();
        foreach (var (name, template) in added) result[name] = Added(Str(template) ?? "", row, request.Culture);

        foreach (var (name, node) in p["lists"] as JsonObject ?? [])
        {
            var list = (JsonObject)node!;
            var items = new JsonArray();
            // the rows a link-list field of the record points to: rows of this model, under their own row access and the list's where
            var where = new JsonObject(((list["where"] as JsonObject)?.Select(w => KeyValuePair.Create(w.Key, w.Value?.DeepClone())) ?? [])
                .Where(w => w.Key != "id"))
            {
                ["id"] = new JsonObject { [RecordWhere.LinkedFrom] = new JsonObject { ["model"] = type.Key, ["field"] = Str(list["linkedFrom"]),
                    ["id"] = "param:record-object-id" } },
            };
            var listMap = list["fields"] as JsonObject ?? [];
            var listNames = listMap.Select(m => Str(m.Value) ?? "").Where(n => n == "id" || RecordFields.Of(type, n) is not null)
                .Distinct(StringComparer.Ordinal).ToList();
            var top = WholeNumber(list["limit"]) ?? DefaultListRows;
            foreach (var linked in await RowsAsync(services, db, type, where, n => n == "record-object-id" ? id.ToString(CultureInfo.InvariantCulture)
                : Query(n), _ => RecordSql.Column(type, "id") + " ASC", top, listNames, request, ct))
                items.Add(Mapped(listMap, linked));
            result[name] = items;
        }
        foreach (var (name, node) in p["flags"] as JsonObject ?? [])
        {
            var flag = (JsonObject)node!;
            result[name] = await registry.GetAsync(Str(flag["recordType"]), ct) is { } child
                && child.Field(Str(flag["parent"])) is { Type: "lookup" } parent && parent.Target == type.Key
                && await RecordAccess.CanReadAsync(services, child, request.Roles, ct)
                && await HasAsync(services, db, child, parent.Name, id, flag["where"] as JsonObject, Query, request, ct);
        }
        return result;
    }

    /// <summary>Whether the reader sees a row of <paramref name="child"/> under the record that also holds the where of the flag.</summary>
    private static async Task<bool> HasAsync(IServiceProvider services, PEMSDbContext db, RecordType child, string parent, int id, JsonObject? asked,
        Func<string, string?> query, DataSourceRequest request, CancellationToken ct)
    {
        child = await RecordRowAccess.BindAsync(services, child, request.Roles, ct);
        var where = new JsonObject((asked?.Select(w => KeyValuePair.Create(w.Key, w.Value?.DeepClone())) ?? []).Where(w => w.Key != parent))
        {
            [parent] = id,
        };
        return (await RowsAsync(services, db, child, where, query, _ => RecordSql.Column(child, "id") + " ASC", 1, [], request, ct)).Count > 0;
    }
}
