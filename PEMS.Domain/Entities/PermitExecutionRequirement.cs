using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class PermitExecutionRequirement : BaseEntity
{
    public int PermitExecutionRequirementId { get; set; }

    public string PermitType { get; set; } = string.Empty;

    public bool RequireIsolationVerified { get; set; }
    public bool RequireValidGasTest { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
