using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Procurement;

/// <summary>
/// SCRUM-470, owner decision 2026-10-30: Procurement Manager issues approved purchase orders (PurchaseOrder Approve).
/// A database where the procurement roles already exist gets these rights too, without a change to one an administrator set.
/// </summary>
public class PurchaseOrderRoleGrantTests
{
    [Fact]
    public async Task ExistingProcurementRoles_GetPurchaseOrderRights()
    {
        var ctx = PemsDbContextFactory.CreateInMemory(nameof(ExistingProcurementRoles_GetPurchaseOrderRights));
        // another role already has rights of purchase orders, the procurement roles have none
        await StoredRights.SetAsync(ctx, SystemRoles.ContractManager, held: true, "PurchaseOrder.View", "PurchaseOrder.Create", "PurchaseOrder.Edit");

        await ShippedPermissionSets.ApplyDefaultsAsync(ctx);

        Assert.Equal(["Approve", "View"], await StoredRights.HeldAsync(ctx, BaseRoles.ProcurementManager, "PurchaseOrder"));
        Assert.Equal(["Create", "Edit", "View"], await StoredRights.HeldAsync(ctx, BaseRoles.ProcurementBuyer, "PurchaseOrder"));
    }

    [Fact]
    public async Task ARightAnAdministratorSwitchedOff_IsKeptOff()
    {
        var ctx = PemsDbContextFactory.CreateInMemory(nameof(ARightAnAdministratorSwitchedOff_IsKeptOff));
        await StoredRights.SetAsync(ctx, BaseRoles.ProcurementManager, held: false, "PurchaseOrder.Approve");

        await ShippedPermissionSets.ApplyDefaultsAsync(ctx);

        Assert.Equal(["View"], await StoredRights.HeldAsync(ctx, BaseRoles.ProcurementManager, "PurchaseOrder"));
    }
}
