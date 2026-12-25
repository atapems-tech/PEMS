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
