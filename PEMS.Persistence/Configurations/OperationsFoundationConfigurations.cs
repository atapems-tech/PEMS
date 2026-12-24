using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// طبق «PEMS Operations Phase 2A — Foundational Hardening»: پیکربندی EF برای ProductionTarget و
/// ProductionDowntimeEvent - هم‌الگو دقیق با ProductionConfigurations.cs (فاز ۱).
/// </summary>
public class ProductionTargetConfiguration : IEntityTypeConfiguration<ProductionTarget>
{
    public void Configure(EntityTypeBuilder<ProductionTarget> builder)
    {
        builder.ToTable("ProductionTargets");
        builder.HasKey(x => x.ProductionTargetId);

        builder.Property(x => x.TargetQuantity).HasColumnType("decimal(18,3)");

        builder.HasIndex(x => x.TargetDate);
        builder.HasIndex(x => x.ProductionWorkCenterId);

        // طبق بخش ۶ سند فاز («Required constraints» - جلوگیری از هدف تکراری برای همون گرین
        // بعدی): یکتایی روی (تاریخ، مرکز کاری، متریال، شیفت). ShiftDefinitionId می‌تواند Null
        // باشد (هدف روزانه‌ی بدون شیفت مشخص) - چون SQL Server مقادیر NULL را در ایندکس یکتا
        // به‌عنوان متمایز در نظر می‌گیرد، این یعنی چند هدف Null-شیفت برای همون روز/مرکز/متریال
        // هنوز فنی مجاز می‌ماند؛ قاعده‌ی unique مدل production.target این حالت را
        // هم می‌بندد - طبق همون الگوی محافظت دوگانه‌ی BarcodeIdentity (ایندکس دیتابیس + بررسی
        // سطح سرویس، نه فقط یکی).
        builder.HasIndex(x => new { x.TargetDate, x.ProductionWorkCenterId, x.MaterialItemId, x.ShiftDefinitionId }).IsUnique();

        builder.Restrict(x => x.ProductionOrder, x => x.MaterialItem, x => x.ProductionWorkCenter, x => x.ShiftDefinition, x => x.Uom);
    }
}

public class ProductionDowntimeEventConfiguration : IEntityTypeConfiguration<ProductionDowntimeEvent>
{
    public void Configure(EntityTypeBuilder<ProductionDowntimeEvent> builder)
    {
        builder.ToTable("ProductionDowntimeEvents");
        builder.HasKey(x => x.ProductionDowntimeEventId);

        builder.Property(x => x.CauseCategory).HasMaxLength(30).IsRequired();

        builder.HasIndex(x => x.ProductionRunId);
        builder.HasIndex(x => x.ProductionWorkCenterId);
        builder.HasIndex(x => x.StartTime);

        builder.Restrict(x => x.ProductionRun, x => x.ProductionWorkCenter, x => x.Equipment, x => x.SourceWorkRequest, x => x.SourceWorkOrder);
    }
}
