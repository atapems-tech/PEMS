namespace PEMS.Persistence.Identity;

/// <summary>نام‌های ثابت نقش‌هایی که خود پلتفرم به نام می‌پرسد؛ به جای رشته‌ی خام در کد استفاده شود. فهرست نقش‌های پایه با عنوان و توضیح در تعریف
/// platform-roles (مجموعه‌مجوز ماژول admin) است، نه اینجا.</summary>
public static class SystemRoles
{
    public const string SystemAdmin = "SystemAdmin";
    public const string EngineeringManager = "EngineeringManager";
    public const string EngineeringSupervisor = "EngineeringSupervisor";
    public const string DisciplineEngineer = "DisciplineEngineer";
    public const string DocumentController = "DocumentController";
    public const string MaintenanceEngineer = "MaintenanceEngineer";
    public const string ContractManager = "ContractManager";
    public const string QAManager = "QAManager";
    public const string Viewer = "Viewer";

    public const string Legal = "Legal";
    public const string Finance = "Finance";
    public const string HSE = "HSE";

    /// <summary>The names of all of them: a built-in role is never deleted.</summary>
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal)
    {
        SystemAdmin, EngineeringManager, EngineeringSupervisor, DisciplineEngineer, DocumentController, MaintenanceEngineer, ContractManager, QAManager, Viewer,
        Legal, Finance, HSE
    };
}
