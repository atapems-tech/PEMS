using System.Collections;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Warehouse;

// SCRUM-1321 (W1-S): the material item and inventory reads as named queries of the warehouse module, and the stock movements of the material item page as the one function
// warehouse.post-inventory over MaterialStockService (kept): the movement is an argument, and each movement needs the permission its operation had (receive MaterialItem.Create,
// adjust and transfer MaterialItem.Edit).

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

public sealed class MaterialItemStocksQuery : NamedListQuery
{
    public override string Name => "warehouse.material-item-stocks";
    protected override string? Right => "MaterialItem.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<MaterialItemPages>(call).StocksAsync(Arg<int>(call, "materialItemId"));
}

public sealed class MaterialItemTransactionsQuery : NamedListQuery
{
    public override string Name => "warehouse.material-item-transactions";
    protected override string? Right => "MaterialItem.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<MaterialItemPages>(call).TransactionsAsync(Arg<int>(call, "materialItemId"));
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

/// <summary>
/// warehouse.post-inventory: one stock movement of a material item over MaterialStockService (receive, adjust to a counted quantity, or transfer between warehouses), with the arguments and
/// the answers the three operations had. An unknown movement is refused.
/// </summary>
public sealed class PostInventoryFunction : NamedCommand
{
    public const string Receive = "receive";
    public const string Adjust = "adjust";
    public const string Transfer = "transfer";

    public override string Name => "warehouse.post-inventory";
    protected override string? Right => "MaterialItem.Edit";

    public override string? Permission(IReadOnlyDictionary<string, object?> input)
        => string.Equals(input.GetValueOrDefault("movement") as string, Receive, StringComparison.OrdinalIgnoreCase) ? "MaterialItem.Create" : Right;

    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var stock = call.Services.GetRequiredService<IMaterialStockService>();
        var movement = (Arg<string?>(call, "movement", null) ?? "").ToLowerInvariant();
        var (ok, error) = movement switch
        {
            Receive => await stock.ReceiveAsync(Arg<int>(call, "materialItemId"), Arg<int>(call, "warehouseId"), Arg<int?>(call, "storageLocationId", null), Arg<decimal>(call, "quantity"),
                Arg<string?>(call, "reason", null), Arg<int?>(call, "employeeId", null)),
            Adjust => await stock.AdjustAsync(Arg<int>(call, "materialItemId"), Arg<int>(call, "warehouseId"), Arg<int?>(call, "storageLocationId", null), Arg<decimal>(call, "newOnHandQuantity"),
                Arg<string?>(call, "reason", null), Arg<int?>(call, "employeeId", null)),
            Transfer => await stock.TransferAsync(Arg<int>(call, "materialItemId"), Arg<int>(call, "fromWarehouseId"), Arg<int?>(call, "fromStorageLocationId", null), Arg<int>(call, "toWarehouseId"),
                Arg<int?>(call, "toStorageLocationId", null), Arg<decimal>(call, "quantity"), Arg<string?>(call, "reason", null), Arg<int?>(call, "employeeId", null)),
            _ => (false, (string?)null)
        };
        if (!ok && error is null && movement is not (Receive or Adjust or Transfer))
            return NamedFunctionResult.Refused($"The stock movement '{movement}' is not known.", $"حرکت موجودی «{movement}» شناخته نیست.");
        return Answer(ok, error);
    }
}
