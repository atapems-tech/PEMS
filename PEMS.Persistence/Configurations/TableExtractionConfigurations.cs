using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class TableExtractionBatchConfiguration : IEntityTypeConfiguration<TableExtractionBatch>
{
    public void Configure(EntityTypeBuilder<TableExtractionBatch> builder)
    {
        builder.Restrict(x => x.SourceAttachment, x => x.CreatedBy);
    }
}

public class TableExtractionRowConfiguration : IEntityTypeConfiguration<TableExtractionRow>
{
    public void Configure(EntityTypeBuilder<TableExtractionRow> builder)
    {
        builder.HasOne(x => x.Batch)
            .WithMany(b => b.Rows)
            .HasForeignKey(x => x.TableExtractionBatchId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Restrict(x => x.MatchedEquipment, x => x.ResultInstrument, x => x.ReviewedBy);

        builder.HasIndex(x => x.TagNumber);
    }
}
