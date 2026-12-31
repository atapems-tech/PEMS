using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Navigation;

namespace PEMS.Web.Definitions;

/// <summary>The grid source <c>global-search</c>: what the command palette finds for the search text of the request (<c>?q=</c>), as rows <c>{ type, label,
/// sub, url }</c>: the group title, with the number of all hits when only the first ones are shown, the two lines of the hit and its page.</summary>
public sealed class GlobalSearchRowsProvider(IServiceScopeFactory scopes) : DefinitionHandler("global-search"), IGridDataProvider
{
    private const int PerType = 15;

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var groups = await scope.ServiceProvider.GetRequiredService<CommandPaletteService>().SearchAsync(request.Grid.Search, PerType, ct);
        return GridRows.Page(Rows(groups), request.Grid, new HashSet<string>(StringComparer.OrdinalIgnoreCase), search: false);   // the text is asked already
    }

    /// <summary>The hits as rows. Pure.</summary>
    public static List<Dictionary<string, object?>> Rows(IEnumerable<CommandPaletteGroup> groups)
        => groups.SelectMany(g => g.Items.Select(i => new Dictionary<string, object?> { ["type"] = Title(g), ["label"] = i.Label, ["sub"] = i.Sub ?? "",
            ["url"] = i.Url })).ToList();

    private static string Title(CommandPaletteGroup g) => g.Total <= g.Items.Count ? g.Title
        : FileReading.Say(EngineText("search.firstOfAll", g.Title, g.Items.Count, g.Total + (g.Total < RecordSearchProvider.MaxTypedRows ? "" : "+")));
}
