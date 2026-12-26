using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class TableExtractionBatchConfiguration() : Mapping<TableExtractionBatch>(builder =>
{
    builder.Restrict(x => x.SourceAttachment, x => x.CreatedBy);
});

public sealed class TableExtractionRowConfiguration() : Mapping<TableExtractionRow>(builder =>
{
    builder.HasOne(x => x.Batch)
        .WithMany(b => b.Rows)
        .HasForeignKey(x => x.TableExtractionBatchId)
        .OnDelete(DeleteBehavior.Cascade);

    builder.Restrict(x => x.MatchedEquipment, x => x.ResultInstrument, x => x.ReviewedBy);

    builder.HasIndex(x => x.TagNumber);
});
