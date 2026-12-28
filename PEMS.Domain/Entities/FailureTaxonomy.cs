using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class FailureMode : MasterListEntity
{
    public int FailureModeId { get; set; }

    public int? EquipmentClassId { get; set; }
    public EquipmentClass? EquipmentClass { get; set; }

    public int? FailureEffectId { get; set; }
    public FailureEffect? FailureEffect { get; set; }

    public int? FailureConsequenceId { get; set; }
    public FailureConsequence? FailureConsequence { get; set; }

    public ICollection<FailureModeCause> Causes { get; set; } = new List<FailureModeCause>();
}

public class FailureCause : MasterListEntity
{
    public int FailureCauseId { get; set; }

    public ICollection<FailureModeCause> Modes { get; set; } = new List<FailureModeCause>();
    public ICollection<FailureCauseMechanism> Mechanisms { get; set; } = new List<FailureCauseMechanism>();
}

public class FailureMechanism : MasterListEntity
{
    public int FailureMechanismId { get; set; }

    public ICollection<FailureCauseMechanism> Causes { get; set; } = new List<FailureCauseMechanism>();
}

public class FailureEffect : MasterListEntity
{
    public int FailureEffectId { get; set; }
}

public class FailureConsequence : MasterListEntity
{
    public int FailureConsequenceId { get; set; }

    // SAFETY, ENVIRONMENT, PRODUCTION, QUALITY, COST, NONE
    public string Category { get; set; } = string.Empty;
}

public class FailureModeCause
{
    public int FailureModeId { get; set; }
    public FailureMode? FailureMode { get; set; }

    public int FailureCauseId { get; set; }
    public FailureCause? FailureCause { get; set; }
}

public class FailureCauseMechanism
{
    public int FailureCauseId { get; set; }
    public FailureCause? FailureCause { get; set; }

    public int FailureMechanismId { get; set; }
    public FailureMechanism? FailureMechanism { get; set; }
}
