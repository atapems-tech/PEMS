using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Documents;

// SCRUM-1320 (W1-D, area MdbOptions): the lists of the MDB form (SCRUM-718) as named queries of the module documents, the code moved unchanged from MdbOptionsOperations: the active
// vendors by name, the active equipment by tag, the purchase orders by number; no permission of their own (any signed-in user, as before).

public sealed record MdbOption(string Value, string Label);

public static class MdbOptionReads
{
    public static Task<List<MdbOption>> VendorsAsync(PEMSDbContext context)
        => context.Vendors.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new MdbOption(x.VendorId.ToString(), x.Name)).ToListAsync();

    public static Task<List<MdbOption>> EquipmentAsync(PEMSDbContext context)
        => context.Equipments.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.TagNumber).Select(x => new MdbOption(x.EquipmentId.ToString(), x.TagNumber)).ToListAsync();

    public static Task<List<MdbOption>> PurchaseOrdersAsync(PEMSDbContext context)
        => context.PurchaseOrders.AsNoTracking().OrderBy(x => x.PoNumber).Select(x => new MdbOption(x.PoId.ToString(), x.PoNumber)).ToListAsync();
}

public sealed class MdbVendorsQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.mdb-vendors";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await MdbOptionReads.VendorsAsync(call.Services.GetRequiredService<PEMSDbContext>()));
}

public sealed class MdbEquipmentQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.mdb-equipment";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await MdbOptionReads.EquipmentAsync(call.Services.GetRequiredService<PEMSDbContext>()));
}

public sealed class MdbPurchaseOrdersQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.mdb-purchase-orders";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await MdbOptionReads.PurchaseOrdersAsync(call.Services.GetRequiredService<PEMSDbContext>()));
}
