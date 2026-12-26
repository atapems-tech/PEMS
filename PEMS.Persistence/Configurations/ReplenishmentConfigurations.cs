using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public class NetDemandRunConfiguration : IEntityTypeConfiguration<NetDemandRun>
{
    public void Configure(EntityTypeBuilder<NetDemandRun> builder)
    {
        builder.ToTable("NetDemandRuns");
        builder.HasKey(x => x.NetDemandRunId);

        builder.Property(x => x.RequestKey).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(20).IsRequired();
        builder.Property(x => x.FailureMessage).HasMaxLength(500);
        builder.Property(x => x.ScopeMaterialItemIds).HasMaxLength(2000);
        builder.Property(x => x.ScopeWarehouseIds).HasMaxLength(2000);
        builder.Property(x => x.NotDefinitiveSummary).HasMaxLength(4000);

        // اجرای هم‌کلید فقط یک‌بار ثبت می‌شود (Idempotency)
        builder.HasIndex(x => x.RequestKey).IsUnique().HasFilter("[RequestKey] IS NOT NULL").HasDatabaseName("UX_NetDemandRuns_RequestKey");
    }
}

public class ReplenishmentRecommendationConfiguration : IEntityTypeConfiguration<ReplenishmentRecommendation>
{
    public void Configure(EntityTypeBuilder<ReplenishmentRecommendation> builder)
    {
        builder.ToTable("ReplenishmentRecommendations");
        builder.HasKey(x => x.ReplenishmentRecommendationId);

        builder.Property(x => x.Status).HasMaxLength(20).IsRequired();
        foreach (var p in new[] { nameof(ReplenishmentRecommendation.OnHandQuantity), nameof(ReplenishmentRecommendation.ReservedQuantity),
                     nameof(ReplenishmentRecommendation.UsableQuantity), nameof(ReplenishmentRecommendation.GrossEligibleDemand),
                     nameof(ReplenishmentRecommendation.CoveredByReservations), nameof(ReplenishmentRecommendation.UnreservedDemand),
                     nameof(ReplenishmentRecommendation.ShortageQuantity), nameof(ReplenishmentRecommendation.RecommendedQuantity),
                     nameof(ReplenishmentRecommendation.DismissedShortageQuantity) })
            builder.Property(p).HasColumnType("decimal(18,3)");

        builder.Property(x => x.NoticeCodes).HasMaxLength(500);
        builder.Property(x => x.BlockingIssueCodes).HasMaxLength(500);
        builder.Property(x => x.InputFingerprint).HasMaxLength(64).IsRequired();
        builder.Property(x => x.DismissedReason).HasMaxLength(500);
        builder.Property(x => x.DismissedSourceKeys).HasMaxLength(4000);
        builder.Property(x => x.ClosedReason).HasMaxLength(100);

        builder.Restrict(x => x.MaterialItem, x => x.Warehouse);
        builder.HasOne<NetDemandRun>().WithMany().HasForeignKey(x => x.FirstRunId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<NetDemandRun>().WithMany().HasForeignKey(x => x.LastRunId).OnDelete(DeleteBehavior.Restrict);

        // حداکثر یک توصیه‌ی «زنده» (Open یا Dismissed) برای هر (متریال، انبار)؛ توصیه‌ی بسته/تبدیل‌شده مانع توصیه‌ی تازه نیست
        builder.HasIndex(x => new { x.MaterialItemId, x.WarehouseId })
            .IsUnique()
            .HasFilter("[Status] IN (N'Open', N'Dismissed')")
            .HasDatabaseName("UX_ReplenishmentRecommendations_Live");
        builder.HasIndex(x => x.Status);
        builder.HasIndex(x => x.LastRunId);
    }
}

