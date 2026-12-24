using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1349, 1111 (batches B5 and B3): the <c>rows-options</c> provider: the choices of a form field are the rows of a grid data source, whatever its provider is (a list, a rows-pipeline), for
/// a label that takes more than one model (a looked-up name, a count, a computed text):
/// <c>{ "provider": "rows-options", "parameters": { "source": "open-orders", "args": { "site": "param:site?" }, "value": "id", "label": "{number} - {title}", "maxRows": 500 } }</c>.
/// <c>value</c> names the column that is posted (default <c>id</c>); <c>label</c> is a column, or a text with {column} places in which an empty part drops itself with its joining text, as the label
/// of a lookup does. The rows are read as the signed-in user, in the order of the source, so a source they may not read gives no choices; <c>args</c> take the values of the request (the
/// field's optionsArgs) as in a rows-pipeline. A row without a value is no choice.
/// </summary>
public sealed class RowsOptionsProvider(IServiceScopeFactory? scopes = null) : IDataSourceProvider, IAccessGate<DataSourceRequest>
{
    public const string ProviderKey = "rows-options";
    public const int DefaultRows = 5000, MaxRows = 5000;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:rows-options");
    private static readonly Regex Column = new("^[A-Za-z][A-Za-z0-9]{0,63}$", RegexOptions.Compiled);

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) return [new("/source", "required", "Def_Err_Required", "source is the key of a grid data source.")];
        foreach (var name in Properties.Unknown(parameters)) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of rows-options."));
        RowsReadStep.CheckSource(parameters, MaxRows, errors);
        if (parameters["value"] is { } value && !(EntityJson.Str(value) is { } column && Column.IsMatch(column))) errors.Add(new("/value", "wrong-type", "Def_Err_Type", "value is the name of a column of the source."));
        if (!RecordLookups.IsLabel(EntityJson.Str(parameters["label"]))) errors.Add(new("/label", "required", "Def_Err_Required", "label is a column of the rows, or a text with {column} places such as \"{unitName} - {title}\"."));
        return errors;
    }

    public async Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (scopes is null || request.Parameters.GetValueOrDefault("source") is not { } source) return true;
        using var scope = ActionScope.Open(scopes);
        return await scope.ServiceProvider.GetRequiredService<DataSourceExecutor>().AccessAsync(source, request.Culture, request.Roles, request.UserName, "core", ct) == DataStatus.Ok;
    }

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (scopes is null || request.Parameters.GetValueOrDefault("source") is not { } source) return [];
        var args = request.Parameters.GetValueOrDefault("args") is { Length: > 0 } text ? JsonNode.Parse(text) as JsonObject : null;
        if (RowsPipelineProvider.Filters(args, request.Query ?? new Dictionary<string, string?>()) is not { } filters) return [];
        var maxRows = int.TryParse(request.Parameters.GetValueOrDefault("maxRows"), out var most) ? most : DefaultRows;
        using var scope = ActionScope.Open(scopes);
        List<Dictionary<string, object?>> rows;
        try { rows = await RowsPipelineProvider.ReadAsync(scope.ServiceProvider.GetRequiredService<DataSourceExecutor>(), source, filters, maxRows, request.Culture, request.Roles, request.UserName, ct); }
        catch (UnauthorizedAccessException) { return []; }
        return Options(rows, request.Parameters.GetValueOrDefault("value") ?? "id", request.Parameters.GetValueOrDefault("label") ?? "id");
    }

    /// <summary>The choices of the rows, in their order. Pure.</summary>
    public static IReadOnlyList<FieldOption> Options(IEnumerable<object> rows, string value, string label)
        => rows.OfType<IReadOnlyDictionary<string, object?>>().Select(r => RecordOptionsProvider.Option(value, label, r)).Where(o => !string.IsNullOrEmpty(o.Value)).ToList();
}
