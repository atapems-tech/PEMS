namespace PEMS.Persistence.Identity;

/// <summary>
/// نام‌های ثابت نقش‌هایی که خود پلتفرم به نام می‌پرسد؛ به جای رشته‌ی خام در کد استفاده شود.
/// SCRUM-1151: فهرست نقش‌های پایه با عنوان و توضیح در تعریف platform-roles (مجموعه‌مجوز ماژول admin) است، نه اینجا.
/// </summary>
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

    // طبق ممیزی Package Procurement Contract Finalization (§F): سه نقش تازه، صرفاً برای پوشش‌دادن
    // رشته‌های نام‌برده‌شده‌ی صریح در بازبینی چند-رشته‌ای قرارداد (Legal/Finance/HSE) که پیش از این
    // هیچ نقشی برایشان وجود نداشت. هیچ ساختار سازمانی دیگری اختراع نشده.
    public const string Legal = "Legal";
    public const string Finance = "Finance";
    public const string HSE = "HSE";
}
