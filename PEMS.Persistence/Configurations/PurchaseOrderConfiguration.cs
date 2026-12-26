using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class PurchaseOrderConfiguration() : Mapping<PurchaseOrder>(builder =>
{
    builder.Restrict(x => x.Project, x => x.Vendor);

    builder.RowOf(x => x.Contract, x => x.PurchaseOrders);

    builder.Property(x => x.Value)
        .HasPrecision(18, 2);

    // SCRUM-470
    builder.Restrict(x => x.MaterialRequisition, x => x.AuthorityRule);
    builder.Length(256, x => x.SubmittedByUserName, x => x.ApprovedByUserName);
    builder.Length(100, x => x.ApproverRole);
    builder.Length(1000, x => x.RejectionReason);
});

/// <summary>SCRUM-470: purchase-order lines. An MR item sits on at most one line of a live PO (checked in the service).</summary>
public sealed class PurchaseOrderLineConfiguration() : Mapping<PurchaseOrderLine>(builder =>
{
    builder.Ignore(x => x.IsCatalogued);
    builder.Ignore(x => x.LineAmount);

    builder.Length(500, x => x.Description, x => x.FreeTextReason);
    builder.Length(100, x => x.PartNumber);
    builder.Length(50, x => x.Unit);
    builder.Stored("decimal(18,3)", x => x.Quantity);
    builder.Property(x => x.UnitPrice).HasPrecision(18, 2);

    builder.HasOne(x => x.PurchaseOrder).WithMany(x => x.Lines).HasForeignKey(x => x.PoId).OnDelete(DeleteBehavior.Cascade);
    builder.Restrict(x => x.MaterialRequisitionItem, x => x.MaterialItem, x => x.CommodityGroup);
    builder.HasIndex(x => new { x.PoId, x.LineNo }).IsUnique();

    // SCRUM-473: delivery warehouse and inspection release
    builder.Length(256, x => x.InspectionReleasedByUserName);
    builder.Restrict(x => x.Warehouse, x => x.InspectionTestPlan);
});

/// <summary>SCRUM-470: the PO authority table (separate from the contract rules).</summary>
public sealed class PurchaseOrderAuthorityRuleConfiguration() : Mapping<PurchaseOrderAuthorityRule>(builder =>
{
    builder.Property(x => x.MinAmount).HasPrecision(18, 2);
    builder.Property(x => x.MaxAmount).HasPrecision(18, 2);
    builder.Length(10, x => x.Currency);
    builder.Length(100, x => x.ApproverRole);
    builder.Length(500, x => x.Description);
    builder.HasIndex(x => new { x.Currency, x.Level });
});
