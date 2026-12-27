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
