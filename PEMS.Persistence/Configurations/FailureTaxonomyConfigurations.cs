using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// طبق «PEMS Phase 2 — Equipment Classification + ISO 14224 Failure Taxonomy + PM/Job Plan
/// Intelligence»: پیکربندی EF Core تاکسونومی خرابی + PMTemplate + پیوندهای افزودنی.
/// </summary>
public sealed class FailureModeConfiguration() : Mapping<FailureMode>(builder =>
{
    builder.Length(50, x => x.Code);
    builder.Length(200, x => x.Name, x => x.NameFa);

    builder.HasIndex(x => x.Code).IsUnique();

    builder.Restrict(x => x.EquipmentClass, x => x.FailureEffect, x => x.FailureConsequence);
});

public sealed class FailureCauseConfiguration() : Mapping<FailureCause>(builder =>
{
    builder.Length(50, x => x.Code);
    builder.Length(200, x => x.Name, x => x.NameFa);

    builder.HasIndex(x => x.Code).IsUnique();
});

public sealed class FailureMechanismConfiguration() : Mapping<FailureMechanism>(builder =>
{
    builder.Length(50, x => x.Code);
    builder.Length(200, x => x.Name, x => x.NameFa);

    builder.HasIndex(x => x.Code).IsUnique();
});

public sealed class FailureEffectConfiguration() : Mapping<FailureEffect>(builder =>
{
    builder.Length(50, x => x.Code);
    builder.Length(200, x => x.Name, x => x.NameFa);

    builder.HasIndex(x => x.Code).IsUnique();
});

public sealed class FailureConsequenceConfiguration() : Mapping<FailureConsequence>(builder =>
{
    builder.Length(50, x => x.Code);
    builder.Length(200, x => x.Name, x => x.NameFa);
    builder.Length(30, x => x.Category);

    builder.HasIndex(x => x.Code).IsUnique();
});

public sealed class FailureModeCauseConfiguration() : Mapping<FailureModeCause>(builder =>
{
    builder.HasKey(x => new { x.FailureModeId, x.FailureCauseId });

    builder.PartOf(x => x.FailureMode, x => x.Causes);

    builder.RowOf(x => x.FailureCause, x => x.Modes);
});

public sealed class FailureCauseMechanismConfiguration() : Mapping<FailureCauseMechanism>(builder =>
{
    builder.HasKey(x => new { x.FailureCauseId, x.FailureMechanismId });

    builder.PartOf(x => x.FailureCause, x => x.Mechanisms);

    builder.RowOf(x => x.FailureMechanism, x => x.Causes);
});

// طبق بند ۱۹: ارتباط افزودنی/اختیاری WorkOrder/FailureRecord → تاکسونومی مرجع جدید
public sealed class WorkOrderFailureTaxonomyLinkConfiguration() : Mapping<WorkOrder>(builder =>
{
    builder.HasOne(x => x.FailureModeRef)
        .WithMany()
        .HasForeignKey(x => x.FailureModeId)
        .OnDelete(DeleteBehavior.Restrict);

    builder.HasOne(x => x.FailureCauseRef)
        .WithMany()
        .HasForeignKey(x => x.FailureCauseId)
        .OnDelete(DeleteBehavior.Restrict);
});

public sealed class FailureRecordFailureTaxonomyLinkConfiguration() : Mapping<FailureRecord>(builder =>
{
    builder.HasOne(x => x.FailureModeRef)
        .WithMany()
        .HasForeignKey(x => x.FailureModeId)
        .OnDelete(DeleteBehavior.Restrict);

    builder.HasOne(x => x.FailureCauseRef)
        .WithMany()
        .HasForeignKey(x => x.FailureCauseId)
        .OnDelete(DeleteBehavior.Restrict);
});

// طبق بند ۶: سلسله‌مراتب اختیاری EquipmentClass (Self-Reference)
public sealed class EquipmentClassHierarchyConfiguration() : Mapping<EquipmentClass>(builder =>
{
    builder.RowOf(x => x.ParentEquipmentClass, x => x.ChildEquipmentClasses);
});

public sealed class PMTemplateConfiguration() : Mapping<PMTemplate>(builder =>
{
    builder.Length(50, x => x.Code);
    builder.Length(200, x => x.Name, x => x.NameFa);
    builder.Length(20, x => x.TriggerType);
    builder.Length(30, x => x.MeterType, x => x.ApplicableCriticalityClasses);

    builder.HasIndex(x => x.Code).IsUnique();

    builder.Restrict(x => x.EquipmentClass, x => x.MaintenanceStrategyType, x => x.MaintenanceType, x => x.JobPlan, x => x.StandardReference);
});

// طبق بند ۲۳: پیوندهای افزودنی/اختیاری JobPlan → Master Data جدید
public sealed class JobPlanMasterDataLinkConfiguration() : Mapping<JobPlan>(builder =>
{
    builder.Restrict(x => x.EquipmentClass, x => x.MaintenanceActivity, x => x.StandardReference);
});
