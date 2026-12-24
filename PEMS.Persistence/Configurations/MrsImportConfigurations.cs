using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class MrsImportBatchConfiguration : IEntityTypeConfiguration<MrsImportBatch>
{
    public void Configure(EntityTypeBuilder<MrsImportBatch> builder)
    {
        builder.ToTable("MrsImportBatches");
        builder.HasKey(x => x.MrsImportBatchId);

        builder.Property(x => x.SourceFileName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.SourceSheet).HasMaxLength(255);
        builder.Property(x => x.Status).HasMaxLength(30).IsRequired();

        builder.Restrict(x => x.ImportedBy, x => x.SourceAttachment);
    }
}

public class MrsImportRowMetadataConfiguration : IEntityTypeConfiguration<MrsImportRowMetadata>
{
    public void Configure(EntityTypeBuilder<MrsImportRowMetadata> builder)
    {
        builder.ToTable("MrsImportRowMetadata");
        builder.HasKey(x => x.MrsImportRowMetadataId);

        builder.Property(x => x.OriginalHeader).HasMaxLength(255).IsRequired();
        builder.Property(x => x.CanonicalField).HasMaxLength(100);
        builder.Property(x => x.Value).HasMaxLength(1000);

        builder.HasOne(x => x.Row).WithMany(x => x.Metadata).HasForeignKey(x => x.MrsImportRowId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => new { x.MrsImportRowId, x.CanonicalField });
    }
}

public class MrsImportRowConfiguration : IEntityTypeConfiguration<MrsImportRow>
{
    public void Configure(EntityTypeBuilder<MrsImportRow> builder)
    {
        builder.ToTable("MrsImportRows");
        builder.HasKey(x => x.MrsImportRowId);

        builder.Property(x => x.RawQtyReceived).HasColumnType("decimal(18,3)");
        builder.Property(x => x.RawQtyIssued).HasColumnType("decimal(18,3)");
        builder.Property(x => x.RawInventory).HasColumnType("decimal(18,3)");
        builder.Property(x => x.MatchStatus).HasMaxLength(30).IsRequired();
        builder.Property(x => x.ReviewStatus).HasMaxLength(30).IsRequired();

        builder.HasOne(x => x.Batch).WithMany(x => x.Rows).HasForeignKey(x => x.MrsImportBatchId).OnDelete(DeleteBehavior.Cascade);
        builder.Restrict(x => x.ResolvedWarehouse, x => x.MatchedMaterialItem, x => x.ReviewedBy, x => x.ResultMaterialItem, x => x.ResultInventoryTransaction);
    }
}
