using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class NetDemandRunConfiguration() : Mapping<NetDemandRun>(builder =>
{
    builder.Length(64, x => x.RequestKey);
    builder.Length(20, x => x.Status);
    builder.Length(500, x => x.FailureMessage);
    builder.Length(2000, x => x.ScopeMaterialItemIds, x => x.ScopeWarehouseIds);
    builder.Length(4000, x => x.NotDefinitiveSummary);

    // اجرای هم‌کلید فقط یک‌بار ثبت می‌شود (Idempotency)
    builder.HasIndex(x => x.RequestKey).IsUnique().HasFilter("[RequestKey] IS NOT NULL").HasDatabaseName("UX_NetDemandRuns_RequestKey");
});

public sealed class ReplenishmentRecommendationConfiguration() : Mapping<ReplenishmentRecommendation>(builder =>
{
    builder.Length(20, x => x.Status);
    foreach (var p in new[] { nameof(ReplenishmentRecommendation.OnHandQuantity), nameof(ReplenishmentRecommendation.ReservedQuantity),
                 nameof(ReplenishmentRecommendation.UsableQuantity), nameof(ReplenishmentRecommendation.GrossEligibleDemand),
                 nameof(ReplenishmentRecommendation.CoveredByReservations), nameof(ReplenishmentRecommendation.UnreservedDemand),
                 nameof(ReplenishmentRecommendation.ShortageQuantity), nameof(ReplenishmentRecommendation.RecommendedQuantity),
                 nameof(ReplenishmentRecommendation.DismissedShortageQuantity) })
        builder.Property(p).HasColumnType("decimal(18,3)");

    builder.Length(500, x => x.NoticeCodes, x => x.BlockingIssueCodes, x => x.DismissedReason);
    builder.Length(64, x => x.InputFingerprint);
    builder.Length(4000, x => x.DismissedSourceKeys);
    builder.Length(100, x => x.ClosedReason);

    builder.Restrict(x => x.MaterialItem, x => x.Warehouse);
    builder.HasOne<NetDemandRun>().WithMany().HasForeignKey(x => x.FirstRunId).OnDelete(DeleteBehavior.Restrict);
    builder.HasOne<NetDemandRun>().WithMany().HasForeignKey(x => x.LastRunId).OnDelete(DeleteBehavior.Restrict);

    // حداکثر یک توصیه‌ی «زنده» (Open یا Dismissed) برای هر (متریال، انبار)؛ توصیه‌ی بسته/تبدیل‌شده مانع توصیه‌ی تازه نیست
    builder.HasIndex(x => new { x.MaterialItemId, x.WarehouseId })
        .IsUnique()
        .HasFilter("[Status] IN (N'Open', N'Dismissed')")
        .HasDatabaseName("UX_ReplenishmentRecommendations_Live");
    builder.HasIndex(x => x.Status);
});
