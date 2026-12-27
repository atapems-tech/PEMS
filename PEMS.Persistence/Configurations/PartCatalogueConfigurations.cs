using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

// پیکربندی EF «درخواست کاتالوگ قطعه» (Warehouse). همه‌ی FK ها به Employee/Equipment/MaterialUOM «Restrict» هستند
// (تاریخچه‌ی درخواست و تأییدها هرگز با حذف رکوردهای دیگر ناپدید نشود)؛ فقط فرزندانِ مالکیتیِ خودِ درخواست Cascade دارند.

public sealed class PartCatalogueTechnicalClassConfiguration() : Mapping<PartCatalogueTechnicalClass>(b =>
{
    b.HasKey(x => x.TechnicalClassId);
    b.Length(30, x => x.Code);
    b.Length(200, x => x.Description);
    b.HasIndex(x => x.Code).IsUnique();
    b.HasIndex(x => x.Description);
});

public sealed class PartCatalogueCommodityGroupConfiguration() : Mapping<PartCatalogueCommodityGroup>(b =>
{
    b.HasKey(x => x.CommodityGroupId);
    b.Length(30, x => x.Code);
    b.Length(200, x => x.Description);
    b.HasIndex(x => x.Code).IsUnique();
});

public sealed class PartCatalogueProductFamilyConfiguration() : Mapping<PartCatalogueProductFamily>(b =>
{
    b.HasKey(x => x.ProductFamilyId);
    b.Length(30, x => x.Code);
    b.Length(200, x => x.Description);
    b.HasIndex(x => x.Code).IsUnique();
});

public sealed class PartCatalogueSectionConfiguration() : Mapping<PartCatalogueSection>(b =>
{
    b.HasKey(x => x.SectionId);
    b.Length(60, x => x.Code);
    b.Length(100, x => x.NameFa);
    b.HasIndex(x => x.Code).IsUnique();
});

public sealed class PartCatalogueManufacturerConfiguration() : Mapping<PartCatalogueManufacturer>(b =>
{
    b.HasKey(x => x.ManufacturerId);
    b.Length(200, x => x.Name, x => x.NormalizedName);
    b.HasIndex(x => x.NormalizedName);
    b.HasIndex(x => x.Name);
});

public sealed class PartCatalogueSupplierConfiguration() : Mapping<PartCatalogueSupplier>(b =>
{
    b.HasKey(x => x.SupplierId);
    b.Length(300, x => x.Name, x => x.NormalizedName);
    b.HasIndex(x => x.NormalizedName);
    b.HasIndex(x => x.Name);
});

public sealed class PartCatalogueCurrencyConfiguration() : Mapping<PartCatalogueCurrency>(b =>
{
    b.HasKey(x => x.CurrencyId);
    b.Length(10, x => x.Code);
    b.Length(60, x => x.Name, x => x.NameFa);
    b.HasIndex(x => x.Code).IsUnique();
});

public sealed class PartCatalogueStockGradeConfiguration() : Mapping<PartCatalogueStockGrade>(b =>
{
    b.HasKey(x => x.StockGradeId);
    b.Length(400, x => x.Description, x => x.DescriptionFa);
    b.HasIndex(x => x.Grade).IsUnique();
});

public sealed class PartCataloguePlanningMethodConfiguration() : Mapping<PartCataloguePlanningMethod>(b =>
{
    b.HasKey(x => x.PlanningMethodId);
    b.Length(5, x => x.Code);
    b.Length(200, x => x.Description);
    b.HasIndex(x => x.Code).IsUnique();
});

public sealed class PartCatalogueTypeDesignationConfiguration() : Mapping<PartCatalogueTypeDesignation>(b =>
{
    b.HasKey(x => x.TypeDesignationId);
    b.Length(60, x => x.Code);
    b.HasIndex(x => x.Code).IsUnique();
});

public sealed class PartCatalogueApproverAssignmentConfiguration() : Mapping<PartCatalogueApproverAssignment>(b =>
{
    b.HasKey(x => x.ApproverAssignmentId);
    b.Length(50, x => x.StepKey);
    b.Restrict(x => x.Employee);
    b.HasIndex(x => new { x.StepKey, x.EmployeeId }).IsUnique();
});

public sealed class PartCatalogueRequestConfiguration() : Mapping<PartCatalogueRequest>(b =>
{
    b.Length(40, x => x.RequestNumber, x => x.RouteStatus);
    b.Length(10, x => x.RequestType);
    b.Length(20, x => x.Status, x => x.AssetType);
    b.Length(50, x => x.CurrentStepKey, x => x.ExistingPartNumber, x => x.AssignedPartNumber);
    b.HasIndex(x => x.WorkflowInstanceId);
    b.Length(100, x => x.RoutingBlockReason, x => x.ManufacturerPartNumber, x => x.SupplierPartNumber, x => x.SparePartSerialNo);
    b.Length(200, x => x.NewManufacturerName, x => x.OldManufacturerName);
    b.Length(100, x => x.EquipmentSerialNo, x => x.ManufacturerDrawingNo, x => x.DocumentNo, x => x.StorageVolume);
    b.Length(100, x => x.OldManufacturerPartNumber);

    b.Stored("decimal(18,2)", x => x.PartPrice);
    b.Stored("decimal(18,4)", x => x.MinimumStock, x => x.MaxConsumptionRate, x => x.FirstPurchaseQuantity, x => x.IssuedQty);

    // شماره‌ی درخواست تا قبل از کلیک «شماره‌دهی» Null است → ایندکس یکتای فیلترشده
    b.HasIndex(x => x.RequestNumber).IsUnique().HasFilter("[RequestNumber] IS NOT NULL");
    b.HasIndex(x => new { x.Status, x.Urgent, x.CreatedDate });
    b.HasIndex(x => x.CurrentStepKey);
    b.HasIndex(x => x.ExistingPartNumber);

    b.HasOne(x => x.Requester).WithMany().HasForeignKey(x => x.RequesterEmployeeId).OnDelete(DeleteBehavior.Restrict);
    b.Restrict(x => x.Section, x => x.TechnicalClass, x => x.CommodityGroup1, x => x.CommodityGroup2, x => x.ProductFamily,
        x => x.UnitOfMeasure, x => x.Manufacturer,
        x => x.Supplier, x => x.Currency, x => x.TypeDesignation, x => x.PlanningMethod, x => x.StockGrade);
});

public sealed class PartCatalogueRequestEquipmentConfiguration() : Mapping<PartCatalogueRequestEquipment>(b =>
{
    b.HasKey(x => x.RequestEquipmentId);
    b.Length(300, x => x.EquipmentText);
    b.Stored("decimal(18,4)", x => x.InstalledQuantity);
    b.HasOne(x => x.Request).WithMany(r => r.Equipment).HasForeignKey(x => x.PartCatalogueRequestId).OnDelete(DeleteBehavior.Cascade);
    b.Restrict(x => x.Equipment);
});

public sealed class PartCatalogueRequestAttributeConfiguration() : Mapping<PartCatalogueRequestAttribute>(b =>
{
    b.HasKey(x => x.RequestAttributeId);
    b.Length(100, x => x.Name);
    b.HasOne(x => x.Request).WithMany(r => r.Attributes).HasForeignKey(x => x.PartCatalogueRequestId).OnDelete(DeleteBehavior.Cascade);
    b.HasIndex(x => new { x.PartCatalogueRequestId, x.Name });
});

public sealed class WorkflowActorResponsibilityConfiguration() : Mapping<WorkflowActorResponsibility>(b =>
{
    b.Length(100, x => x.ResponsibilityKey, x => x.RoleName);
    b.Length(200, x => x.DisplayName, x => x.DisplayNameFa, x => x.ScopeValue);
    b.Length(500, x => x.Description);
    b.Length(30, x => x.Kind, x => x.ScopeType);
    b.Length(60, x => x.RequiredModule, x => x.RequiredAction);
    b.Length(20, x => x.SelectionStrategy);
    b.HasIndex(x => x.ResponsibilityKey).IsUnique();
});

public sealed class WorkflowActorResponsibilityPositionConfiguration() : Mapping<WorkflowActorResponsibilityPosition>(b =>
{
    b.HasOne(x => x.Responsibility).WithMany(x => x.Positions).HasForeignKey(x => x.WorkflowActorResponsibilityId).OnDelete(DeleteBehavior.Cascade);
    b.Restrict(x => x.Position);
    b.HasIndex(x => new { x.WorkflowActorResponsibilityId, x.PositionId }).IsUnique();
});

/// <summary>تنظیمات سراسری ماژول (یک ردیف): روش تولید شماره‌ی قطعه و قالب آن.</summary>
public sealed class PartCatalogueSettingsConfiguration() : Mapping<PartCatalogueSettings>(b =>
{
    b.ToTable("PartCatalogueSettings", t => t.HasCheckConstraint("CK_PartCatalogueSettings_Method", "[PartNoGenerationMethod] IN ('MANUAL','API')"));
    b.Property(x => x.SingletonKey).HasDefaultValue(1);
    b.HasIndex(x => x.SingletonKey).IsUnique();   // حداکثر یک ردیف تنظیمات
    b.Property(x => x.PartNoGenerationMethod).HasMaxLength(20).IsRequired().HasDefaultValue(PartNoGenerationMethods.Manual);
    b.Length(50, x => x.PartNoFormat);
});

/// <summary>The table of the model reliability.kpi-target: one row for each KPI key.</summary>
public sealed class KpiTargetConfiguration() : Mapping<KpiTarget>(b =>
{
    b.Length(60, x => x.KpiKey);
    b.HasIndex(x => x.KpiKey).IsUnique();
    b.Property(x => x.TargetValue).HasPrecision(18, 4);
    b.Property(x => x.WarnValue).HasPrecision(18, 4);
});
