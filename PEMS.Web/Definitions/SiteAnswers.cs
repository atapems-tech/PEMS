using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1087: two answers of GET /x/{key} (FileHostController) that need no operation.
//
// rows-json: the rows of a grid data source as JSON, for the scripts of a page.
//   { "kind": "provider", "provider": "rows-json", "parameters": {
//       "source": "orders-newest", "args": { "state": "param:state?" }, "maxRows": 15,      args as in rows-pipeline; at most MaxRows rows (50 when left out), the first ones of the source
//       "first": true,                                                                       the first row as one object instead of a list (404 without a row)
//       "texts": { "openUrl": "/p/order?id={id}" } } }                                       more columns: a text with {column} in it, each value escaped for an address
//   The source is read as the signed-in user, with its own permission, gate and row access; a refused source is a 403.
//
// link-to: leads the browser on to the page of something, a path of this site only.
//   { "kind": "provider", "provider": "link-to", "parameters": { "target": "notification", "id": "param:id", "else": "/p/notifications" } }
//   target: the key of a registered ILinkTarget, which finds the page of the thing with that id for the signed-in user.
//   else: where to go when there is no such page (404 when left out). The page it leads to asks its own rights.
public sealed class RowsJsonProvider : IDataSourceProvider
{
    public const string ProviderKey = "rows-json";
    public const int DefaultRows = 50, MaxRows = 500;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:rows-json");
    private static readonly Regex Name = new("^[A-Za-z][A-Za-z0-9_-]{0,60}$", RegexOptions.Compiled), Slot = new(@"\{([A-Za-z][A-Za-z0-9_-]*)\}", RegexOptions.Compiled);

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>It has no choices; it is read through <c>GET /x/{key}</c>.</summary>
    public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldOption>>([]);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var p = parameters ?? [];
        var errors = Properties.Unknown(p).Select(name => new DefinitionFieldError("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of rows-json.")).ToList();
        if (!Slug.IsValid(EntityJson.Str(p["source"]))) errors.Add(new("/source", "required", "Def_Err_Required", "source is the key of a grid data source."));
        if (p["args"] is { } args && (args is not JsonObject map || map.Any(a => EntityJson.Str(a.Value) is not { } text || !text.StartsWith("param:", StringComparison.Ordinal) && !text.StartsWith("literal:", StringComparison.Ordinal))))
            errors.Add(new("/args", "wrong-type", "Def_Err_Type", "args maps a filter of the source to param:name, param:name? or literal:text."));
        if (p["maxRows"] is { } max && !(max is JsonValue v && v.TryGetValue<int>(out var n) && n is >= 1 and <= MaxRows)) errors.Add(new("/maxRows", "wrong-type", "Def_Err_Type", $"maxRows is a whole number from 1 to {MaxRows}."));
        if (p["first"] is { } first && !(first is JsonValue f && f.TryGetValue<bool>(out _))) errors.Add(new("/first", "wrong-type", "Def_Err_Type", "first is true or false."));
        if (p["texts"] is { } texts && (texts is not JsonObject named || named.Any(t => !Name.IsMatch(t.Key) || EntityJson.Str(t.Value) is not { Length: > 0 and <= 300 })))
            errors.Add(new("/texts", "wrong-type", "Def_Err_Type", "texts maps a new column to a text with {column} in it."));
        return errors;
    }

    /// <summary>The rows with the columns of <paramref name="texts"/> added; a value in a text is escaped for an address. Pure.</summary>
    public static List<Dictionary<string, object?>> WithTexts(IEnumerable<object> rows, JsonObject? texts)
        => rows.Select(GridRows.Of).Select(row =>
        {
            foreach (var (name, template) in texts ?? [])
                row[name] = Slot.Replace(EntityJson.Str(template) ?? "", m => Uri.EscapeDataString(Convert.ToString(row.GetValueOrDefault(m.Groups[1].Value), CultureInfo.InvariantCulture) ?? ""));
            return row;
        }).ToList();

    /// <summary>The answer (null: nothing to answer, a 404), or that the source refuses this reader.</summary>
    public static async Task<(object? Answer, bool Refused)> ReadAsync(IServiceProvider services, JsonObject parameters, DataSourceRequest request, CancellationToken ct)
    {
        var given = new Dictionary<string, string?>(request.Query ?? new Dictionary<string, string?>(), StringComparer.OrdinalIgnoreCase);
        if (RowsPipelineProvider.Filters(parameters["args"] as JsonObject, given) is not { } filters) return (null, false);
        var first = parameters["first"] is JsonValue f && f.TryGetValue<bool>(out var one) && one;
        var max = first ? 1 : parameters["maxRows"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : DefaultRows;
        filters.Add(new("pageSize", max.ToString(CultureInfo.InvariantCulture)));
        var result = await services.GetRequiredService<DataSourceExecutor>().QueryAsync(EntityJson.Str(parameters["source"])!, filters, request.Culture, request.Roles, request.UserName, "core", ct);
        if (result.Status == DataStatus.Forbidden) return (null, true);
        if (result.Status != DataStatus.Ok) return (null, false);
        var rows = WithTexts((result.Items ?? []).Take(max), parameters["texts"] as JsonObject);
        return (first ? rows.FirstOrDefault() : rows, false);
    }
}

/// <summary>One kind of thing <c>link-to</c> can lead to, registered by its owner; the definition names it by its key.</summary>
public interface ILinkTarget
{
    string Key { get; }

    /// <summary>The page of the thing with this id for the user of the request; null when there is none.</summary>
    Task<string?> PathAsync(IServiceProvider services, int id, DataSourceRequest request, CancellationToken ct);
}

/// <summary>Leads on to the page of a registered <see cref="ILinkTarget"/> (see the head of the file).</summary>
public sealed class LinkToProvider(IEnumerable<ILinkTarget> targets) : IDataSourceProvider
{
    public const string ProviderKey = "link-to";
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:link-to");

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>It has no choices; it is read through <c>GET /x/{key}</c>.</summary>
    public Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct) => Task.FromResult<IReadOnlyList<FieldOption>>([]);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var p = parameters ?? [];
        var errors = Properties.Unknown(p).Select(name => new DefinitionFieldError("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of link-to.")).ToList();
        if (EntityJson.Str(p["target"]) is not { } target) errors.Add(new("/target", "required", "Def_Err_Required", "target names what to lead to."));
        else if (targets.All(t => t.Key != target)) errors.Add(new("/target", "unknown-target", "Def_Err_Required", $"'{target}' is not a target of link-to; there is: {string.Join(", ", targets.Select(t => t.Key).Order(StringComparer.Ordinal))}."));
        if (EntityJson.Str(p["id"]) is not { } id || !id.StartsWith("param:", StringComparison.Ordinal) || id.Length == 6) errors.Add(new("/id", "required", "Def_Err_Required", "id is param:name, the request value that holds the id."));
        if (p["else"] is { } other && Local(EntityJson.Str(other)) is null) errors.Add(new("/else", "wrong-type", "Def_Err_Type", "else is a path of this site."));
        return errors;
    }

    /// <summary>The path when it stays on this site (no open redirect), else null. Pure.</summary>
    public static string? Local(string? path) => !string.IsNullOrWhiteSpace(path) && path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal) && !path.Contains('\\') ? path : null;

    /// <summary>The path to go to; null when there is none.</summary>
    public static async Task<string?> PathAsync(IServiceProvider services, JsonObject parameters, DataSourceRequest request, CancellationToken ct)
    {
        var asked = EntityJson.Str(parameters["id"]) is { Length: > 6 } name ? request.Query?.GetValueOrDefault(name[6..]) : null;
        if (!int.TryParse(asked, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return null;
        var target = EntityJson.Str(parameters["target"]);
        var path = services.GetServices<ILinkTarget>().FirstOrDefault(t => t.Key == target) is { } to ? await to.PathAsync(services, id, request, ct) : null;
        return Local(path) ?? Local(EntityJson.Str(parameters["else"]));
    }
}
