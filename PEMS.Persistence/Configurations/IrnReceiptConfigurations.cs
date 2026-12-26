using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class IrnReceiptConfiguration() : Mapping<IrnReceipt>(builder =>
{
    builder.Length(50, x => x.IrnNumber);
    builder.Length(30, x => x.Status);

    builder.HasIndex(x => x.IrnNumber).IsUnique();

    builder.Restrict(x => x.Vendor, x => x.Warehouse, x => x.PurchaseOrder, x => x.MrsImportBatch, x => x.ReceivedBy);
});

public sealed class IrnReceiptLineConfiguration() : Mapping<IrnReceiptLine>(builder =>
{
    builder.Stored("decimal(18,3)", x => x.ReceivedQuantity, x => x.AcceptedQuantity, x => x.RejectedQuantity, x => x.HoldQuantity);
    builder.Ignore(x => x.HasOpenHold);

    // SCRUM-473: receiving against the PO line, the buyer's rejection decision (D6b) and the Hold resolution (D7)
    builder.Length(20, x => x.RejectionAction);
    builder.Length(256, x => x.RejectionDecidedByUserName, x => x.HoldResolvedByUserName);
    builder.Stored("decimal(18,3)", x => x.HoldAcceptedQuantity, x => x.HoldRejectedQuantity);
    builder.Length(1000, x => x.HoldResolutionNotes);
    builder.RowOf(x => x.PurchaseOrderLine, x => x.ReceiptLines);

    builder.PartOf(x => x.IrnReceipt, x => x.Lines);
    builder.Restrict(x => x.MaterialItem, x => x.Uom, x => x.StorageLocation);
});
