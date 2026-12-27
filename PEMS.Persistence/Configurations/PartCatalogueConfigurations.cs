using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

public sealed class PartCatalogueRequestAttributeConfiguration() : Mapping<PartCatalogueRequestAttribute>(b =>
{
    b.HasKey(x => x.RequestAttributeId);
    b.Length(100, x => x.Name);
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

/// <summary>The table of the model reliability.kpi-target: one row for each KPI key.</summary>
public sealed class KpiTargetConfiguration() : Mapping<KpiTarget>(b =>
{
    b.Length(60, x => x.KpiKey);
    b.HasIndex(x => x.KpiKey).IsUnique();
    b.Property(x => x.TargetValue).HasPrecision(18, 4);
    b.Property(x => x.WarnValue).HasPrecision(18, 4);
});
