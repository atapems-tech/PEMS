using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class WorkflowActorResponsibility : BaseEntity
{
    public int WorkflowActorResponsibilityId { get; set; }

    public string ResponsibilityKey { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;
    public string? DisplayNameFa { get; set; }
    public string? Description { get; set; }

    public string Kind { get; set; } = ActorResponsibilityKinds.PositionScope;

    public string? RequiredModule { get; set; }
    public string? RequiredAction { get; set; }

    public string? RoleName { get; set; }

    /// <summary>محدوده‌ی سازمانی: None | Department | Discipline، یا محدوده‌ای که یک مدل منبع آن است (storage.persons). ScopeValue فهرست Idها با
    /// کاما.</summary>
    public string ScopeType { get; set; } = ActorResponsibilityScopes.None;
    public string? ScopeValue { get; set; }

    public int? ManagerLevel { get; set; }

    public string SelectionStrategy { get; set; } = ActorSelectionStrategies.Queue;

    public bool IsActive { get; set; } = true;

    public ICollection<WorkflowActorResponsibilityPosition> Positions { get; set; } = new List<WorkflowActorResponsibilityPosition>();
}

public class WorkflowActorResponsibilityPosition
{
    public int WorkflowActorResponsibilityPositionId { get; set; }
    public int WorkflowActorResponsibilityId { get; set; }
    public WorkflowActorResponsibility? Responsibility { get; set; }
    public int PositionId { get; set; }
    public Position? Position { get; set; }
    public int Priority { get; set; }
}

public static class ActorResponsibilityKinds
{
    public const string PositionScope = "PositionScope";
    public const string RequesterManager = "RequesterManager";
    public const string RecordField = "RecordField";
}

public static class ActorResponsibilityScopes
{
    public const string None = "None";
    public const string Department = "Department";
    public const string Discipline = "Discipline";

}

public static class ActorSelectionStrategies
{
    public const string Queue = "Queue";
    public const string SingleActor = "SingleActor";
}
