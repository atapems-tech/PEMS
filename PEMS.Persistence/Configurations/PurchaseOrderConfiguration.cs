using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class PurchaseOrderConfiguration() : Mapping<PurchaseOrder>(builder =>
{
    builder.Restrict(x => x.Project, x => x.Vendor);

    builder.RowOf(x => x.Contract, x => x.PurchaseOrders);

    builder.Property(x => x.Value)
        .HasPrecision(18, 2);

    builder.Restrict(x => x.MaterialRequisition);
    builder.Length(256, x => x.SubmittedByUserName, x => x.ApprovedByUserName);
    builder.Length(100, x => x.ApproverRole);
    builder.Length(1000, x => x.RejectionReason);
});
