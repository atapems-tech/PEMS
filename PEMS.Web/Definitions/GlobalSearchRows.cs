using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Web.Navigation;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1087: the grid source <c>global-search</c>: what the command palette finds for the search text of the request (<c>?q=</c>), as rows <c>{ type, label, sub, url }</c>: the group title, the
/// two lines of the hit and its page. Only what the reader may open, with the checks of <see cref="GlobalSearchService"/>; a text under two characters finds nothing. <c>perType</c> (1 to 20, else 15)
/// is the most rows of one group.
/// </summary>
public sealed class GlobalSearchRowsProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    private const int PerType = 15, MostPerType = 20;

    public string Key => "global-search";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        KindChecks.UnknownProperties(parameters ?? [], "", CatalogInputs.Of("source:" + Key), errors);
        if (parameters?["perType"] is { } node && !(node is JsonValue v && v.TryGetValue<int>(out var most) && most is >= 1 and <= MostPerType))
            errors.Add(new("/perType", "wrong-type", "Def_Err_Type", $"perType is a whole number from 1 to {MostPerType}."));
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var most = int.TryParse(request.Parameters.GetValueOrDefault("perType"), out var given) ? given : PerType;
        var groups = await scope.ServiceProvider.GetRequiredService<CommandPaletteService>().SearchAsync(request.Grid.Search, most, ct);
        var rows = groups.SelectMany(g => g.Items.Select(i => new Dictionary<string, object?> { ["type"] = g.Title, ["label"] = i.Label, ["sub"] = i.Sub ?? "", ["url"] = i.Url })).ToList();
        return GridRows.Page(rows, request.Grid, new HashSet<string>(StringComparer.OrdinalIgnoreCase), search: false);   // the text is asked already
    }
}
