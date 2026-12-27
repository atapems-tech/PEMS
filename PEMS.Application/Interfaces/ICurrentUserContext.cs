namespace PEMS.Application.Interfaces;

/// <summary>The current user for the search providers, which filter by it (for example the user's own notifications). They live in PEMS.Persistence, which may
/// not depend on PEMS.Web and its ICurrentUserService; so the interface stands here, in the layer that uses it, and PEMS.Web implements it.</summary>
public interface ICurrentUserContext
{
    int? UserId { get; }
    int? EmployeeId { get; }

    // طبق «PEMS Phase 2A — Global Search Security»: Providerهایی که باید همون مجوز/محدودیت
    // دیسیپلینی صفحه‌ی اصلی موجودیت را تکرار کنند (مثلاً LetterSearchProvider باید همون
    // قانون محرمانگی LetterService.SearchAsync را رعایت کند) به نقش‌های کاربر جاری نیاز
    // دارند - IPermissionService.HasPermissionAsync/IAccessControlService.AuthorizeForRolesAsync
    // هر دو IEnumerable<string> roles می‌گیرند، نه UserId.
    IReadOnlyList<string> Roles { get; }
}
