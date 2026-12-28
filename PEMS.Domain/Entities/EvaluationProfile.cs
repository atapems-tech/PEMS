using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>The limits a reading is judged by, in a versioned profile and not on the monitoring point: there may be several by equipment class, operating
/// condition and standard, and a new version never changes the meaning of an old reading (ConditionReading keeps the version it was judged by). Separate
/// from GasParameterLimit, which belongs to the gas test of the work permits.</summary>
public class EvaluationProfile : BaseEntity
{
    public int EvaluationProfileId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameFa { get; set; }

    public int? StandardReferenceId { get; set; }
    public StandardReference? StandardReference { get; set; }

    public int? EquipmentClassId { get; set; }
    public EquipmentClass? EquipmentClass { get; set; }

    public string VariableType { get; set; } = string.Empty;

    public string? OperatingCondition { get; set; }

    public int Version { get; set; } = 1;

    public DateTime EffectiveFrom { get; set; } = DateTime.Now;
    public DateTime? EffectiveTo { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public List<EvaluationLimit> Limits { get; set; } = new();
}

public class EvaluationLimit : BaseEntity
{
    public int EvaluationLimitId { get; set; }

    public int EvaluationProfileId { get; set; }
    public EvaluationProfile? EvaluationProfile { get; set; }

    public string Status { get; set; } = string.Empty;

    public decimal? LowValue { get; set; }
    public decimal? HighValue { get; set; }

    public bool LowInclusive { get; set; } = true;
    public bool HighInclusive { get; set; } = true;

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
