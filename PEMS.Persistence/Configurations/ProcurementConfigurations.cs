using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>پیکربندی خانواده‌ی Procurement (MR, MRQ, ProcurementPackage و اعضای آن) - طبق استاندارد جدید (Volume V): یک کلاس به‌ازای هر Entity، همه در یک
/// فایل چون به‌شدت به‌هم مرتبط‌اند.</summary>
public sealed class MaterialRequisitionConfiguration() : Mapping<MaterialRequisition>(builder =>
{
    // a check in the program alone cannot stop two requests at the same time
    builder.HasIndex(x => x.MRNumber).IsUnique();

    builder.Restrict(x => x.Project, x => x.Discipline, x => x.ResponsibleEngineer, x => x.RelatedDocument);

    builder.RowOf(x => x.ProcurementPackage, x => x.MaterialRequisitions);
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
