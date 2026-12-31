using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Web.Definitions;

/// <summary><c>definition-product</c>: the lines in which an installation's own copy of a definition differs from the product's, as cards (<c>bindings.fill</c>
/// into <c>items</c>), those of a product update first; the buttons of the source take a line over. A definition nobody changed has none.</summary>
public sealed class ProductLinesProvider(IServiceScopeFactory scopes) : StudioProvider(scopes, "definition-product")
{
    protected override async Task<IReadOnlyList<JsonObject>> RowsAsync(IServiceProvider services, StudioView view, GridDataRequest request,
        CancellationToken ct)
        => (await DefinitionDesigner.ProductLinesAsync(services.GetRequiredService<IDefinitionService>(), view.Served, view.Culture, ct))
            .Select(line => Card(view, line, Json(request, "buttons"))).ToList();

    private static JsonObject Card(StudioView view, ProductLine line, JsonNode? buttons) => new()
    {
        ["key"] = $"{view.Reference}|{JsonPointer.Parent(line.Path)}|{JsonPointer.Segments(line.Path)[^1]}",
        ["title"] = line.Place, ["subtitle"] = Told(view, line),
        ["marks"] = line.Updated ? new JsonArray(StudioView.Mark(view.Say(EngineText("studio.productChanged")), "info")) : [],
        ["buttons"] = line.CanTake ? DefinitionCardsProvider.Buttons(view, buttons) : [],
    };

    private static string Told(StudioView view, ProductLine line) => view.Say(line.Kind switch
    {
        ProductLine.Moved => EngineText("studio.productOrder"),
        ProductLine.Added => EngineText("studio.productOnly", line.Product),
        ProductLine.Removed => EngineText("studio.ownOnly", line.Own),
        _ => EngineText("studio.ownAndProduct", line.Own, line.Product),
    });
}
