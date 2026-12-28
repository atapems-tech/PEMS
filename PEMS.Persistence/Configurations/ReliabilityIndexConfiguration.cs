using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class WorkOrderReliabilityIndexConfiguration() : Mapping<WorkOrder>(builder =>
{
    builder.HasIndex(x => new { x.Status, x.CompletionDate })
        .HasDatabaseName("IX_WorkOrders_Status_CompletionDate");
});

/// <summary>The report of preventive, corrective and emergency work in a span of time.</summary>
public sealed class WorkOrderMaintenanceIntelligenceIndexConfiguration() : Mapping<WorkOrder>(builder =>
{
    builder.HasIndex(x => new { x.WorkOrderType, x.CreatedDate })
        .HasDatabaseName("IX_WorkOrders_WorkOrderType_CreatedDate");
});

/// <summary>تقویم نگهداری برای هر بازه‌ی تاریخی (روز/هفته/ماه) روی (PlannedStart, PlannedFinish) فیلتر می‌کند - این ایندکس دقیقاً همان الگوی Query تازه را
/// پوشش می‌دهد، بدون بارگذاری کل جدول.</summary>
public sealed class WorkOrderCalendarIndexConfiguration() : Mapping<WorkOrder>(builder =>
{
    builder.HasIndex(x => new { x.PlannedStart, x.PlannedFinish })
        .HasDatabaseName("IX_WorkOrders_PlannedStart_PlannedFinish");
});
