using System.Collections;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Warehouse;

// SCRUM-1321 (W1-S): the material item and inventory reads as named queries of the warehouse module. SCRUM-1250 (ERP round 1): the stock lines and the recent movements of a material are
// sources of the models warehouse.stock and warehouse.movement, and the stock movements of the material page are their record.post actions (model warehouse.stock).

public sealed class MaterialItemsQuery : NamedListQuery
{
    public override string Name => "warehouse.material-items";
    protected override string? Right => "MaterialItem.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct)
        => await Make<MaterialItemPages>(call).ListAsync(Arg<string?>(call, "q", null), Arg<int?>(call, "categoryId", null), Arg(call, "lowStockOnly", false), Arg(call, "criticalOnly", false));
}

public sealed class MaterialItemQuery : NamedListQuery
{
    public override string Name => "warehouse.material-item";
    protected override string? Right => "MaterialItem.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<MaterialItemPages>(call).DetailAsync(Arg<int>(call, "materialItemId"));
}

public sealed class MaterialItemImportsQuery : NamedListQuery
{
    public override string Name => "warehouse.material-item-imports";
    protected override string? Right => "MaterialItem.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<MaterialItemPages>(call).ImportsAsync(Arg<int>(call, "materialItemId"));
}

public sealed class InventorySummaryQuery : NamedListQuery
{
    public override string Name => "warehouse.inventory-summary";
    protected override string? Right => "MaterialItem.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<InventorySummary>(call).SummaryAsync();
}
