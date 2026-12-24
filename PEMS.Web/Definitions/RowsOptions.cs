using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1111 (ERP finish B3): the rows of a grid data source as the choices of a form field, for a label that takes more than one model (a looked-up name, a count, a computed text):
//   { "kind": "provider", "provider": "rows-options", "permission": "X.View", "parameters": { "source": "free-places", "value": "id", "label": "{unitName} - {title}" } }
// The rows are read as the signed-in user (the source's own permission, roles and row access; none when it refuses), in the order of the source. An empty part of the label drops itself with
// its joining text, as the label of a lookup does. A row without a value is no choice.
public sealed class RowsOptionsProvider(IServiceScopeFactory? scopes = null) : IDataSourceProvider
{
    public const string ProviderKey = "rows-options";
    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:rows-options");
    private static readonly Regex Column = new("^[A-Za-z][A-Za-z0-9]{0,63}$", RegexOptions.Compiled);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of rows-options."));
        if (!Slug.IsValid(EntityJson.Str(parameters?["source"]))) errors.Add(new("/source", "required", "Def_Err_Required", "source is the key of a grid data source."));
        if (EntityJson.Str(parameters?["value"]) is not { } value || !Column.IsMatch(value)) errors.Add(new("/value", "required", "Def_Err_Required", "value is the column of the rows that is posted."));
        if (!RecordLookups.IsLabel(EntityJson.Str(parameters?["label"]))) errors.Add(new("/label", "required", "Def_Err_Required", "label is a column of the rows, or a template of columns such as \"{unitName} - {title}\"."));
        return errors;
    }

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (scopes is null || request.Parameters.GetValueOrDefault("source") is not { } source) return [];
        using var scope = ActionScope.Open(scopes);
        var rows = await RowsUnionList.AllAsync(scope.ServiceProvider.GetRequiredService<DataSourceExecutor>(), source, [], request.Culture, request.Roles, request.UserName, ct);
        return Options(rows, request.Parameters.GetValueOrDefault("value") ?? "id", request.Parameters.GetValueOrDefault("label") ?? "id");
    }

    /// <summary>The choices of the rows, in their order. Pure.</summary>
    public static IReadOnlyList<FieldOption> Options(IEnumerable<object> rows, string value, string label)
        => rows.OfType<IReadOnlyDictionary<string, object?>>().Select(r => RecordOptionsProvider.Option(value, label, r)).Where(o => !string.IsNullOrEmpty(o.Value)).ToList();
}
