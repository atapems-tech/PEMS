using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class WorkflowDefinitionConfiguration() : Mapping<WorkflowDefinition>(builder =>
{
    builder.Length(200, x => x.Name, x => x.NameFa);
    builder.Length(100, x => x.Category, x => x.Module);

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

    // a definition has version N only once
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

    // Two keys lead to WorkflowStage (FromStage and ToStage), and SQL Server allows only one cascade path to a table: without Restrict the migration fails with
    // "may cause cycles or multiple cascade paths".
    builder.RowOf(x => x.FromStage, x => x.OutgoingTransitions);

    builder.RowOf(x => x.ToStage, x => x.IncomingTransitions);
});

public sealed class WorkflowInstanceConfiguration() : Mapping<WorkflowInstance>(builder =>
{
    builder.Length(100, x => x.Module, x => x.BusinessObjectType);
    builder.Length(30, x => x.Status);

    builder.HasIndex(x => new { x.Module, x.BusinessObjectType, x.BusinessObjectId, x.Status });
    builder.Length(250, x => x.EntityKey);
    builder.HasIndex(x => x.EntityKey);

    // At most one running instance for each record, held by the database and not only by timing or the row version of the record. This counts for instances
    // started with a binding; old ones (without a binding or an EntityKey) and finished ones are not in this index.
    builder.HasIndex(x => x.EntityKey, "UX_WorkflowInstances_Binding_EntityKey_Running")
        .IsUnique()
        .HasFilter("[EntityKey] IS NOT NULL AND [WorkflowBindingId] IS NOT NULL AND [Status] = N'Running'");

    builder.RestrictBy(x => x.Version, x => x.WorkflowVersionId);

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

    builder.RestrictBy(x => x.Stage, x => x.WorkflowStageId);

    // the most important index for "waiting for me"; it also guards parallel reviews against a race
    builder.HasIndex(x => new { x.AssignedToEmployeeId, x.Status });
});

public sealed class WorkflowHistoryConfiguration() : Mapping<WorkflowHistory>(builder =>
{
    builder.Length(50, x => x.ActionType);

    // rows are only added, never changed or deleted; the code holds to it, the database does not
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

    builder.HasIndex(x => new { x.EmployeeId, x.IsSelected });
    builder.HasIndex(x => new { x.WorkflowInstanceStageId, x.EmployeeId }).IsUnique();
});
