using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>The reference taxonomy of failures after ISO 14224: mode, cause, mechanism, effect, consequence. The free texts of FailureRecord and the codes
/// of WorkOrder stay as they are; old records remain valid. Mode to cause and cause to mechanism are many-to-many (the join tables below); mode to effect
/// and mode to consequence are single for simplicity.</summary>
public class FailureMode : BaseEntity
{
    public int FailureModeId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameFa { get; set; }

    public string? Description { get; set; }

    // طبق بند ۱۳: این حالت خرابی معمولاً برای کدام Equipment Class معنادار است (اختیاری -
    // برخی حالت‌ها عمومی هستند و به همه‌ی کلاس‌ها اعمال می‌شوند)
    public int? EquipmentClassId { get; set; }
    public EquipmentClass? EquipmentClass { get; set; }

    public int? FailureEffectId { get; set; }
    public FailureEffect? FailureEffect { get; set; }

    public int? FailureConsequenceId { get; set; }
    public FailureConsequence? FailureConsequence { get; set; }

    public bool IsSystemDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public int DisplayOrder { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<FailureModeCause> Causes { get; set; } = new List<FailureModeCause>();
}

public class FailureCause : BaseEntity
{
    public int FailureCauseId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameFa { get; set; }

    public string? Description { get; set; }

    public bool IsSystemDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public int DisplayOrder { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<FailureModeCause> Modes { get; set; } = new List<FailureModeCause>();
    public ICollection<FailureCauseMechanism> Mechanisms { get; set; } = new List<FailureCauseMechanism>();
}

public class FailureMechanism : BaseEntity
{
    public int FailureMechanismId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameFa { get; set; }

    public string? Description { get; set; }

    public bool IsSystemDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public int DisplayOrder { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<FailureCauseMechanism> Causes { get; set; } = new List<FailureCauseMechanism>();
}

public class FailureEffect : BaseEntity
{
    public int FailureEffectId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameFa { get; set; }

    public string? Description { get; set; }

    public bool IsSystemDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public int DisplayOrder { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public class FailureConsequence : BaseEntity
{
    public int FailureConsequenceId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameFa { get; set; }

    public string? Description { get; set; }

    // SAFETY, ENVIRONMENT, PRODUCTION, QUALITY, COST, NONE
    public string Category { get; set; } = string.Empty;

    public bool IsSystemDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public int DisplayOrder { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

/// <summary>طبق بند ۱۲: رابطه‌ی چند-به-چند Failure Mode ↔ Failure Cause.</summary>
public class FailureModeCause
{
    public int FailureModeId { get; set; }
    public FailureMode? FailureMode { get; set; }

    public int FailureCauseId { get; set; }
    public FailureCause? FailureCause { get; set; }
}

/// <summary>طبق بند ۱۲: رابطه‌ی چند-به-چند Failure Cause ↔ Failure Mechanism.</summary>
public class FailureCauseMechanism
{
    public int FailureCauseId { get; set; }
    public FailureCause? FailureCause { get; set; }

    public int FailureMechanismId { get; set; }
    public FailureMechanism? FailureMechanism { get; set; }
}
