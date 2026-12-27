using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class MrsImportBatchConfiguration() : Mapping<MrsImportBatch>(builder =>
{
    builder.Length(255, x => x.SourceFileName, x => x.SourceSheet);
    builder.Length(30, x => x.Status);

    builder.Restrict(x => x.ImportedBy, x => x.SourceAttachment);
});

public sealed class MrsImportRowConfiguration() : Mapping<MrsImportRow>(builder =>
{
    builder.Stored("decimal(18,3)", x => x.RawQtyReceived, x => x.RawQtyIssued, x => x.RawInventory);
    builder.Length(30, x => x.MatchStatus, x => x.ReviewStatus);

    builder.HasOne(x => x.Batch).WithMany(x => x.Rows).HasForeignKey(x => x.MrsImportBatchId).OnDelete(DeleteBehavior.Cascade);
    builder.Restrict(x => x.ResolvedWarehouse, x => x.MatchedMaterialItem, x => x.ReviewedBy, x => x.ResultMaterialItem, x => x.ResultInventoryTransaction);
});
