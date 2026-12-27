using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>The approval matrix by the value and criticality of a contract. No money limit is seeded: the company sets its own. Without any rule the contract
/// flow uses the role gate alone; once one rule exists, a combination that no rule matches is refused, never silently approved.</summary>
public class ContractApprovalAuthorityRule : BaseEntity
{
    public int ContractApprovalAuthorityRuleId { get; set; }

    public decimal? MinValue { get; set; }

    public decimal? MaxValue { get; set; }

    public string? CriticalityClass { get; set; }

    public string RequiredApproverRole { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int Priority { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
