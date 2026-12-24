using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

// SCRUM-1374 (batch B10): semantic-search, a data source whose rows are the records near in meaning to a text:
//   { "kind": "grid", "provider": "semantic-search", "parameters": { "text": "q", "top": 8, "types": ["Item"], "least": 0.6 } }
// text names the filter of the request with the text (f.q); without that filter the search box of a grid (q) is the text. top is the number of nearest entries asked for (10), of which types (the
// entry types of the model input "index") and least (the least similarity, 0 to 1) keep some. The columns: id (1, 2, ...), sourceType, sourceId, content, similarityScore and percent.
// No text, or no model to compare with: no rows. An entry holds the text of a record as it was written, without the row access of its reader: give a source with confidential types a permission.
public sealed class SemanticSearchProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public const string ProviderKey = "semantic-search";
    public const int DefaultTop = 10, MaxTop = 100;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:semantic-search");

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var name in Properties.Unknown(parameters ?? [])) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of semantic-search."));
        if (EntityJson.Str(parameters?["text"]) is not { Length: > 0 and <= 64 }) errors.Add(new("/text", "required", "Def_Err_Required", "text is the name of the filter with the text."));
        if (parameters?["top"] is { } top && !(top is JsonValue number && number.TryGetValue<int>(out var most) && most is >= 1 and <= MaxTop)) errors.Add(new("/top", "out-of-range", "Def_Err_Range", $"top is a whole number from 1 to {MaxTop}."));
        if (parameters?["least"] is { } least && !(least is JsonValue share && share.TryGetValue<double>(out var part) && part is >= 0 and <= 1)) errors.Add(new("/least", "out-of-range", "Def_Err_Range", "least is a number from 0 to 1."));
        if (parameters?["types"] is { } types && (types is not JsonArray { Count: > 0 } list || list.Any(t => EntityJson.Str(t) is not { Length: > 0 }))) errors.Add(new("/types", "wrong-type", "Def_Err_Type", "types is a list of entry types."));
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var p = request.Parameters;
        var named = p.GetValueOrDefault("text") ?? "";
        var filter = request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, named, StringComparison.OrdinalIgnoreCase));
        var text = (filter is null ? request.Grid.Search : filter.Value)?.Trim();
        if (string.IsNullOrEmpty(text)) return ([], 0);
        using var scope = ActionScope.Open(scopes);
        var top = int.TryParse(p.GetValueOrDefault("top"), NumberStyles.None, CultureInfo.InvariantCulture, out var most) ? Math.Clamp(most, 1, MaxTop) : DefaultTop;
        var least = double.TryParse(p.GetValueOrDefault("least"), NumberStyles.Float, CultureInfo.InvariantCulture, out var share) ? share : -1;
        var found = await scope.ServiceProvider.GetRequiredService<IKnowledgeBaseService>().SearchAsync(text, top);
        return GridRows.Page(Rows(found, EntityJson.Names(JsonNode.Parse(p.GetValueOrDefault("types") ?? "[]")), least), request.Grid, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { named }, search: false);
    }

    /// <summary>The found entries as rows, the nearest first: of the named types (all when none is named) and at least this near. Pure.</summary>
    public static List<Dictionary<string, object?>> Rows(IEnumerable<KnowledgeBaseSearchResultDto> found, IReadOnlyCollection<string> types, double least)
        => found.Where(f => (types.Count == 0 || types.Contains(f.SourceType)) && f.SimilarityScore >= least).Select((f, i) => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = i + 1, ["sourceType"] = f.SourceType, ["sourceId"] = f.SourceId, ["content"] = f.Content, ["similarityScore"] = f.SimilarityScore, ["percent"] = Math.Round(f.SimilarityScore * 100),
        }).ToList();
}
