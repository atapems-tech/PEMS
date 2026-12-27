using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>The approval matrix by the value and criticality of a contract. No money limit is seeded: the company sets its own.
/// Without any rule the contract flow uses the role gate alone; once one rule exists, a combination that no rule matches is refused, never silently
/// approved.</summary>
public class ContractApprovalAuthorityRule : BaseEntity
{
    public int ContractApprovalAuthorityRuleId { get; set; }

    // null = بدون کف
    public decimal? MinValue { get; set; }

    // null = بدون سقف
    public decimal? MaxValue { get; set; }

    // null = برای هر بحرانی‌بودنی اعمال می‌شود؛ در غیر این صورت باید با Contract.CriticalityClass
    // یکی باشد (همان واژگان EquipmentCriticality: A/B/C)
    public string? CriticalityClass { get; set; }

    // نقش سیستمی الزامی برای تایید نهایی این بازه (یکی از SystemRoles)
    public string RequiredApproverRole { get; set; } = string.Empty;

    public string? Description { get; set; }

    // طبق گزارش سخت‌افزاری نهایی (Gap ۳): وقتی چند قاعده‌ی فعال روی یک ترکیب ارزش/بحرانی‌بودن
    // مطابقت دارند، این عدد تعیین‌کننده است - کوچک‌تر یعنی اولویت بالاتر (اول بررسی می‌شود).
    // پیش از این جلسه هیچ فیلدی برای رفع این ابهام وجود نداشت.
    public int Priority { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
