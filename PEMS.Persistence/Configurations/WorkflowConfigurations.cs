using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class WorkflowDefinitionConfiguration() : Mapping<WorkflowDefinition>(builder =>
{
    builder.Length(200, x => x.Name, x => x.NameFa);
    builder.Length(100, x => x.Category, x => x.Module);

    // یک ماژول نمی‌تواند دو تعریف گردش‌کار هم‌نام در یک دسته داشته باشد
    builder.HasIndex(x => new { x.Module, x.Category, x.Name }).IsUnique();

    builder.HasMany(x => x.Versions)
        .WithOne(x => x.Definition)
        .HasForeignKey(x => x.WorkflowDefinitionId)
        .OnDelete(DeleteBehavior.Restrict);
});

public sealed class WorkflowVersionConfiguration() : Mapping<WorkflowVersion>(builder =>
{
    builder.Length(30, x => x.Status);
    builder.Property(x => x.RowVersion).IsRowVersion();

    // هر تعریف فقط یک نسخه‌ی N دارد
    builder.HasIndex(x => new { x.WorkflowDefinitionId, x.VersionNumber }).IsUnique();

    builder.HasMany(x => x.Stages)
        .WithOne(x => x.Version)
        .HasForeignKey(x => x.WorkflowVersionId)
        .OnDelete(DeleteBehavior.Restrict);

    builder.HasMany(x => x.Transitions)
        .WithOne(x => x.Version)
        .HasForeignKey(x => x.WorkflowVersionId)
        .OnDelete(DeleteBehavior.Restrict);
});

public sealed class WorkflowStageConfiguration() : Mapping<WorkflowStage>(builder =>
{
    builder.Length(200, x => x.Name);
    builder.Length(30, x => x.StageType, x => x.ApprovalStrategy);
    builder.Length(100, x => x.ResponsibleRole, x => x.ResponsibilityKey);
    builder.Length(500, x => x.EntryCondition);

    builder.HasIndex(x => new { x.WorkflowVersionId, x.StageOrder });
});

public sealed class WorkflowTransitionConfiguration() : Mapping<WorkflowTransition>(builder =>
{
    builder.Length(50, x => x.ActionType);

    // ==============================================================================
    // WorkflowTransition دو FK جداگانه به همان جدول WorkflowStage دارد (FromStage و
    // ToStage). SQL Server اجازه‌ی چند مسیر Cascade Delete به یک جدول را نمی‌دهد - باید
    // صریحاً Restrict تنظیم شود، وگرنه Migration با خطای "may cause cycles or multiple
    // cascade paths" رد می‌شود.
    // ==============================================================================
    builder.RowOf(x => x.FromStage, x => x.OutgoingTransitions);

    builder.RowOf(x => x.ToStage, x => x.IncomingTransitions);
});

public sealed class WorkflowInstanceConfiguration() : Mapping<WorkflowInstance>(builder =>
{
    builder.Length(100, x => x.Module, x => x.BusinessObjectType);
    builder.Length(30, x => x.Status);

    // پرکاربردترین کوئری موتور: «Instance فعال این رکورد کسب‌وکاری کدام است؟»
    builder.HasIndex(x => new { x.Module, x.BusinessObjectType, x.BusinessObjectId, x.Status });
    builder.Length(250, x => x.EntityKey);
    builder.HasIndex(x => x.EntityKey);

    // Concurrency Gate: «حداکثر یک Instance در حال اجرا برای هر موجودیت» برای Instance هایی که با Binding صریح شروع شده‌اند
    // (همان قاعده‌ای که Runtime در سطح برنامه دارد) به‌صورت فیزیکی در دیتابیس تضمین می‌شود، نه فقط با زمان‌بندی/RowVersion موجودیت.
    // Instance های Legacy (بدون Binding یا بدون EntityKey) و Instance های پایان‌یافته در این Index نیستند؛ رفتار ماژول‌های
    // مهاجرت‌نشده تغییری نمی‌کند.
    builder.HasIndex(x => x.EntityKey, "UX_WorkflowInstances_Binding_EntityKey_Running")
        .IsUnique()
        .HasFilter("[EntityKey] IS NOT NULL AND [WorkflowBindingId] IS NOT NULL AND [Status] = N'Running'");

    builder.HasOne(x => x.Version)
        .WithMany()
        .HasForeignKey(x => x.WorkflowVersionId)
        .OnDelete(DeleteBehavior.Restrict);

    builder.Restrict(x => x.CurrentStage);

    builder.HasMany(x => x.InstanceStages)
        .WithOne(x => x.Instance)
        .HasForeignKey(x => x.WorkflowInstanceId)
        .OnDelete(DeleteBehavior.Restrict);

    builder.HasMany(x => x.History)
        .WithOne(x => x.Instance)
        .HasForeignKey(x => x.WorkflowInstanceId)
        .OnDelete(DeleteBehavior.Restrict);
});

public sealed class WorkflowInstanceStageConfiguration() : Mapping<WorkflowInstanceStage>(builder =>
{
    builder.Length(30, x => x.Status);
    builder.Length(100, x => x.AssignedToRole);
    builder.Length(50, x => x.ResolutionState);

    builder.HasMany(x => x.Candidates)
        .WithOne(x => x.InstanceStage)
        .HasForeignKey(x => x.WorkflowInstanceStageId)
        .OnDelete(DeleteBehavior.Cascade);

    builder.HasOne(x => x.Stage)
        .WithMany()
        .HasForeignKey(x => x.WorkflowStageId)
        .OnDelete(DeleteBehavior.Restrict);

    // مهم‌ترین ایندکس برای «کارهای در انتظار من» و جلوگیری از Race Condition در بازبینی موازی
    builder.HasIndex(x => new { x.AssignedToEmployeeId, x.Status });
});

public sealed class WorkflowHistoryConfiguration() : Mapping<WorkflowHistory>(builder =>
{
    builder.Length(50, x => x.ActionType);

    // طبق سند Baseline: "Nothing may ever be deleted." - این جدول Append-only است.
    // اجرای واقعی این محدودیت (منع UPDATE/DELETE) در لایه‌ی سرویس (WorkflowRuntimeService)
    // تضمین می‌شود، نه در این پیکربندی؛ محدودیت سطح دیتابیس (مثلاً Trigger) در فاز بعدی
    // قابل افزودن است اگر لازم شود.
});

public sealed class WorkflowBindingConfiguration() : Mapping<WorkflowBinding>(builder =>
{
    builder.Length(100, x => x.Module, x => x.EntityType, x => x.Context);

    builder.HasIndex(x => new { x.Module, x.EntityType, x.Context, x.IsActive });

    builder.HasOne(x => x.Definition).WithMany()
        .HasForeignKey(x => x.WorkflowDefinitionId).OnDelete(DeleteBehavior.Restrict);
    builder.Restrict(x => x.PinnedVersion);
});

public sealed class WorkflowInstanceStageCandidateConfiguration() : Mapping<WorkflowInstanceStageCandidate>(builder =>
{
    builder.Length(500, x => x.Reason);

    // «کارهای در انتظار من» و بررسی مجوز اقدام
    builder.HasIndex(x => new { x.EmployeeId, x.IsSelected });
    builder.HasIndex(x => new { x.WorkflowInstanceStageId, x.EmployeeId }).IsUnique();
});
