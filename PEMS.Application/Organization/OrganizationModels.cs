namespace PEMS.Application.Organization;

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
    public const string AssignmentNotYetEffective = "ASSIGNMENT_NOT_YET_EFFECTIVE";
    public const string RootPosition = "ROOT_POSITION_NO_PARENT";
    public const string PositionWithoutDepartment = "POSITION_WITHOUT_DEPARTMENT";
    public const string DepartmentInactive = "POSITION_DEPARTMENT_INACTIVE";
    public const string SelfManager = "HOLDER_IS_REQUESTER";
    /// <summary>بیش از یک دارنده‌ی هم‌زمانِ معتبر برای یک سمت (قاعده‌ی کسب‌وکار: یک دارنده؛ ایندکس یکتا نیز مانع است، این بررسی برای داده‌ی واردشده بدون ایندکس/قدیمی است).</summary>
    public const string MultipleActiveHolders = "MULTIPLE_ACTIVE_HOLDERS";
}
