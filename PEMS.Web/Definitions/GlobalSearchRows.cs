using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Navigation;

namespace PEMS.Web.Definitions;

/// <summary>
/// the grid source <c>global-search</c>: what the command palette finds for the search text of the request (<c>?q=</c>), as rows <c>{ type, label, sub, url
/// }</c>: the group title, the two lines of the hit and its page. Only what the reader may open, with the checks of <see cref="GlobalSearchService"/>; a text
/// under two characters finds nothing.
/// </summary>
public sealed class GlobalSearchRowsProvider(IServiceScopeFactory scopes) : DefinitionHandler("global-search"), IGridDataProvider
{
    /// <summary>The most rows of one group.</summary>
    private const int PerType = 15;

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        KindChecks.UnknownProperties(parameters ?? [], "", CatalogInputs.Of("source:" + Key), errors);
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var groups = await scope.ServiceProvider.GetRequiredService<CommandPaletteService>().SearchAsync(request.Grid.Search, PerType, ct);
        var rows = groups.SelectMany(g => g.Items.Select(i => new Dictionary<string, object?> { ["type"] = g.Title, ["label"] = i.Label, ["sub"] = i.Sub
            ?? "", ["url"] = i.Url })).ToList();
        return GridRows.Page(rows, request.Grid, new HashSet<string>(StringComparer.OrdinalIgnoreCase), search: false);   // the text is asked already
    }
}
