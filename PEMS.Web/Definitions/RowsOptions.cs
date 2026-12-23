using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1349 (batch B5): the <c>rows-options</c> provider: the choices of a form field are the rows of a grid data source, whatever its provider is (a list, a rows-pipeline):
/// <c>{ "provider": "rows-options", "parameters": { "source": "open-orders", "args": { "site": "param:site?" }, "value": "id", "label": "{number} - {title}", "maxRows": 500 } }</c>.
/// <c>value</c> names the column that is posted (default <c>id</c>), <c>label</c> is the text of a choice with {column} places. The rows are read with the rights of the reader, so a source
/// they may not read gives no choices; <c>args</c> take the values of the request (the field's optionsArgs) as in a rows-pipeline.
/// </summary>
public sealed class RowsOptionsProvider(IServiceScopeFactory scopes) : IDataSourceProvider, IAccessGate<DataSourceRequest>
{
    public const string ProviderKey = "rows-options";
    public const int DefaultRows = 1000, MaxRows = 5000;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:rows-options");

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) return [new("/source", "required", "Def_Err_Required", "source is the key of a grid data source.")];
        foreach (var name in Properties.Unknown(parameters)) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of rows-options."));
        RowsReadAction.CheckSource(parameters, MaxRows, errors);
        if (parameters["value"] is { } value && EntityJson.Str(value) is not { Length: > 0 }) errors.Add(new("/value", "wrong-type", "Def_Err_Type", "value is the name of a column of the source."));
        if (EntityJson.Str(parameters["label"]) is not { Length: > 0 }) errors.Add(new("/label", "required", "Def_Err_Required", "label is the text of a choice, with {column} places."));
        return errors;
    }

    public async Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return request.Parameters.GetValueOrDefault("source") is not { } source
            || await scope.ServiceProvider.GetRequiredService<DataSourceExecutor>().AccessAsync(source, request.Culture, request.Roles, request.UserName, "core", ct) == DataStatus.Ok;
    }

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (request.Parameters.GetValueOrDefault("source") is not { } source) return [];
        var args = request.Parameters.GetValueOrDefault("args") is { Length: > 0 } text ? JsonNode.Parse(text) as JsonObject : null;
        if (RowsPipelineProvider.Filters(args, request.Query ?? new Dictionary<string, string?>()) is not { } filters) return [];
        var maxRows = int.TryParse(request.Parameters.GetValueOrDefault("maxRows"), out var most) ? most : DefaultRows;
        using var scope = ActionScope.Open(scopes);
        List<Dictionary<string, object?>> rows;
        try { rows = await RowsPipelineProvider.ReadAsync(scope.ServiceProvider.GetRequiredService<DataSourceExecutor>(), source, filters, maxRows, request.Culture, request.Roles, request.UserName, ct); }
        catch (UnauthorizedAccessException) { return []; }
        return Options(rows, request.Parameters.GetValueOrDefault("value") ?? "id", request.Parameters.GetValueOrDefault("label") ?? "");
    }

    /// <summary>The choices of the rows; a row without a value is no choice. Pure.</summary>
    public static IReadOnlyList<FieldOption> Options(IReadOnlyList<Dictionary<string, object?>> rows, string value, string label)
        => rows.Select(r => new FieldOption { Value = RowsReadAction.Show(r.GetValueOrDefault(value)) ?? "", Label = TranslatableText.Literal(RowsReadAction.Fill(label, r)) }).Where(o => o.Value.Length > 0).ToList();
}
