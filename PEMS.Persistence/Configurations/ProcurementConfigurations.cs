using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// پیکربندی خانواده‌ی Procurement (MR, MRQ, ProcurementPackage و اعضای آن) -
/// طبق استاندارد جدید (Volume V): یک کلاس به‌ازای هر Entity، همه در یک فایل چون به‌شدت
/// به‌هم مرتبط‌اند.
/// </summary>
public sealed class MaterialRequisitionConfiguration() : Mapping<MaterialRequisition>(builder =>
{
    // طبق ممیزی مستقل فاز ۶B Wave A (P1): یکتایی MRNumber قبلاً فقط سطح Application بود
    // (AnyAsync قبل از Insert) که در برابر Race Condition امن نیست - همون الگوی
    // WorkOrderAssignmentConfiguration.WorkOrderNumber. طول ستون توسط Convention پیش‌فرض
    // SQL Server برای ستون‌های ایندکس‌شده (nvarchar(450)) تعیین می‌شود.
    builder.HasIndex(x => x.MRNumber).IsUnique();

    builder.Restrict(x => x.Project, x => x.Discipline, x => x.ResponsibleEngineer, x => x.RelatedDocument);

    builder.RowOf(x => x.ProcurementPackage, x => x.MaterialRequisitions);
});

/// <summary>SCRUM-428: optional links of an MR item to the registered part it was resolved to (never cascades).</summary>
public sealed class MaterialRequisitionItemConfiguration() : Mapping<MaterialRequisitionItem>(builder =>
{
    builder.Ignore(x => x.IsCatalogued);

    builder.Restrict(x => x.MaterialItem, x => x.PartCatalogueRequest);

    // SCRUM-471: origin link to the pre-procurement item
    builder.Restrict(x => x.ProcurementDemand);
});

public sealed class MaterialRequisitionQuotationConfiguration() : Mapping<MaterialRequisitionQuotation>(builder =>
{
    builder.PartOf(x => x.MR, x => x.Quotations);

    builder.RowOf(x => x.ProcurementPackage, x => x.Quotations);

    builder.Property(x => x.QuotedAmount)
        .HasPrecision(18, 2);
});

public sealed class ProcurementPackageConfiguration() : Mapping<ProcurementPackage>(builder =>
{
    builder.Restrict(x => x.Project, x => x.Discipline);
});

public sealed class ProcurementApprovalConfiguration() : Mapping<ProcurementApproval>(builder =>
{
    builder.PartOf(x => x.ProcurementPackage, x => x.Approvals);
});

/// <summary>SCRUM-471: pre-procurement items. One live item per source (filtered unique index): no double raising, even under concurrency.</summary>
public sealed class ProcurementDemandConfiguration() : Mapping<ProcurementDemand>(builder =>
{
    builder.Length(40, x => x.SourceType);
    builder.Length(20, x => x.Status);
    builder.Length(500, x => x.Description);
    builder.Stored("decimal(18,3)", x => x.Quantity);
    builder.Length(1000, x => x.DecisionReason);
    builder.Length(256, x => x.RaisedByUserName, x => x.DecidedByUserName);

    builder.HasIndex(x => new { x.SourceType, x.SourceId }).IsUnique()
        .HasFilter("[Status] IN ('Open','Converted','Accepted')")
        .HasDatabaseName("UX_ProcurementDemands_LiveSource");
    builder.HasIndex(x => x.Status);
    builder.HasIndex(x => new { x.MaterialItemId, x.WarehouseId });

    builder.Restrict(x => x.MaterialItem, x => x.Uom, x => x.Warehouse, x => x.MaterialRequisition);
});
