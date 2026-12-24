namespace PEMS.Application.Organization;

/// <summary>نتیجه‌ی پیمایش سلسله‌مراتب: یا دارندگان معتبر، یا یک مشکل ساختاری (IssueCode)، یا «مافوق ندارد» (NoSuperior).</summary>
public sealed class ManagerChainResult
{
    public string? IssueCode { get; set; }
    public string? Detail { get; set; }
    public bool NoSuperior { get; set; }
    public int? RequesterPositionId { get; set; }
    public int? ResolvedPositionId { get; set; }
    public List<int> HolderEmployeeIds { get; } = new();
    public List<string> Path { get; } = new();
    public bool Resolved => IssueCode == null && !NoSuperior && HolderEmployeeIds.Count > 0;
}

/// <summary>زمینه‌ی سازمانی یک کارمند (فقط‌خواندنی): Department/Discipline/Domain از Employee، و سمت اصلی از EmployeeAssignment فعالِ اصلی.</summary>
public sealed record OrganizationalContext(
    int EmployeeId, bool Exists, bool IsActive,
    int? DepartmentId, int? DisciplineId, string? OrganizationDomain,
    int? PrimaryPositionId, string? PrimaryPositionTitle, int? PositionDepartmentId, int? ParentPositionId);

/// <summary>
/// مرز پایدار و نازک «حل سازمانی»؛ موتور دوم نیست و منطق را کپی نمی‌کند: به قطعات موجود
/// (OrganizationManagerChain، سلسله‌مراتب Department، EmployeeAssignment) تفویض می‌کند.
/// هیچ ماژولی نباید Employee→Manager / Department→Manager / Team→Manager را خودش پیاده‌سازی کند.
/// </summary>
public interface IOrganizationResolver
{
    /// <summary>Department، Discipline، Domain و سمت اصلیِ معتبر کارمند.</summary>
    Task<OrganizationalContext> GetContextAsync(int employeeId, DateTime? asOf = null, CancellationToken ct = default);

    /// <summary>هویت سازمانی برای حاکمیت Work Order: (دامنه از سلسله‌مراتب Department، Discipline). (null,null) اگر کارمند نباشد.</summary>
    Task<(string? Domain, int? DisciplineId)> GetDomainAndDisciplineAsync(int? employeeId, CancellationToken ct = default);

    /// <summary>دامنه‌ی مؤثر یک Department (خودش یا نزدیک‌ترین والد دارای دامنه).</summary>
    Task<string?> ResolveDomainAsync(int departmentId, CancellationToken ct = default);

    /// <summary>مدیر مستقیم (level 1) / مافوق (level ≥ 2) از سلسله‌مراتب سمت‌ها.</summary>
    Task<ManagerChainResult> ResolveManagerAsync(int employeeId, int level = 1, DateTime? asOf = null, CancellationToken ct = default);

    /// <summary>دارندگان معتبر (تخصیص فعال، در بازه‌ی تاریخ، کارمند فعال) یک سمت.</summary>
    Task<IReadOnlyList<int>> GetPositionHoldersAsync(int positionId, DateTime? asOf = null, CancellationToken ct = default);
}

/// <summary>کدهای تشخیصی ساختار سازمانی (مشترک بین Validator، Resolver، Import و صفحه‌ی Diagnostics).</summary>
public static class OrganizationIssueCodes
{
    public const string SelfParent = "SELF_PARENT";
    public const string HierarchyCycle = "HIERARCHY_CYCLE";
    public const string ParentPositionInactive = "PARENT_POSITION_INACTIVE";
    public const string ParentPositionVacant = "PARENT_POSITION_VACANT";
    public const string HolderEmployeeInactive = "HOLDER_EMPLOYEE_INACTIVE";
    public const string EmployeeNoPrimaryPosition = "EMPLOYEE_NO_PRIMARY_POSITION";
    public const string MultiplePrimaryPositions = "MULTIPLE_PRIMARY_POSITIONS";
    public const string PrimaryPositionInactive = "PRIMARY_POSITION_INACTIVE";
    public const string AssignmentExpired = "ASSIGNMENT_EXPIRED";
    public const string RootPosition = "ROOT_POSITION_NO_PARENT";
    public const string SelfManager = "HOLDER_IS_REQUESTER";
}
