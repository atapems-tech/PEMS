namespace PEMS.Application.Organization;

public sealed record OrgOpResult(bool Success, string? ErrorKey = null, string? Detail = null)
{
    public static OrgOpResult Ok() => new(true);
    public static OrgOpResult Fail(string key, string? detail = null) => new(false, key, detail);
}

/// <summary>درخواست تخصیص کارمند به سمت (مدیریت سازمان). هیچ شناسه‌ی مدیر/تأییدکننده‌ای در آن نیست؛ مدیر از سلسله‌مراتب سمت‌ها به‌دست می‌آید.</summary>
public sealed record OrganizationAssignmentRequest(
    int PositionId, int EmployeeId, bool IsPrimary, DateTime StartDate, DateTime? EndDate, string? Notes);

/// <summary>SCRUM-1111: the organization pages are definitions of the organization models; this is the one write the user administration still asks for.</summary>
public interface IOrganizationHierarchyService
{
    /// <summary>A position for an employee: the position must be active and free, the employee active, with at most one active primary position.</summary>
    Task<OrgOpResult> AssignAsync(OrganizationAssignmentRequest request, CancellationToken ct = default);
}
