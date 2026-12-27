using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>The analysis layer of FMEA and RCM; the failure taxonomy is not repeated: an FMEAItem links its mode, cause, mechanism, effect and consequence
/// to one analysis and one FMECA score. An analysis belongs to an equipment class, not to an equipment (there are more than twenty thousand). RCMDecision
/// is advice for the class: it never makes a MaintenanceStrategy by itself, an engineer decides.</summary>
public class FunctionalRequirement : BaseEntity
{
    public int FunctionalRequirementId { get; set; }

    public int EquipmentClassId { get; set; }
    public EquipmentClass? EquipmentClass { get; set; }

    public string Code { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? RequiredFunction { get; set; }
    public string? PerformanceRequirement { get; set; }

    // طبق بند ۱۱: اگر مقدار مهندسی معتبری موجود نیست، Null می‌ماند - هرگز جعل نمی‌شود
    public decimal? MinimumPerformance { get; set; }
    public decimal? MaximumPerformance { get; set; }
    public string? Unit { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<FunctionalFailure> FunctionalFailures { get; set; } = new List<FunctionalFailure>();
}

public class FunctionalFailure : BaseEntity
{
    public int FunctionalFailureId { get; set; }

    public int FunctionalRequirementId { get; set; }
    public FunctionalRequirement? FunctionalRequirement { get; set; }

    public string Code { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? FailureDefinition { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
