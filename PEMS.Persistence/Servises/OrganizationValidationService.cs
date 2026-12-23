using PEMS.Domain.Entities;

namespace PEMS.Persistence.Services;

/// <summary>SCRUM-1111: the checks of the structure are sources of the organization models. What is left is the one rule the actor resolution reads: an assignment counts when it is active,
/// has started and has not ended.</summary>
public static class OrganizationValidationService
{
    public static bool IsEffective(EmployeeAssignment a, DateTime now) =>
        a.IsActive && a.StartDate <= now && (!a.EndDate.HasValue || a.EndDate.Value >= now);
}
