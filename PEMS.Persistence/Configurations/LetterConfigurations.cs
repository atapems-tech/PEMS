using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>
/// پیکربندی ماژول مکاتبات رسمی (Letter, LetterReferral, Notification، و FK جدید روی
/// DocumentAttachment) - طبق استاندارد جدید (Volume V): یک کلاس به‌ازای هر Entity.
/// </summary>
public sealed class LetterConfiguration() : Mapping<Letter>(builder =>
{
    builder.Restrict(x => x.Project, x => x.Discipline, x => x.ReceiverDepartment, x => x.ReceiverEmployee, x => x.RelatedDocument, x => x.RelatedMR,
        x => x.ParentLetter, x => x.CorrespondentParty, x => x.Contract);

    // جست‌وجوی ثبت تکراری (طرف مکاتبه + شماره‌ی نامه‌ی فرستنده) و رشته‌ی مکاتبه‌ی یک طرف؛ عمداً یکتا نیست (داده‌ی قدیمی ممکن است تکرار داشته باشد)
    builder.HasIndex(x => new { x.CorrespondentPartyId, x.SenderReference });
    builder.HasIndex(x => x.LetterNumber);
    builder.HasIndex(x => new { x.Status, x.IsActive });
    builder.HasIndex(x => x.RegisteredById);
    builder.HasIndex(x => x.SenderEmployeeId);

    // طبق بهینه‌سازی عملکرد: این‌ها دقیقاً همان فیلدهایی هستند که SearchAsync همیشه
    // با آن‌ها فیلتر/مرتب‌سازی می‌کند
    builder.HasIndex(x => new { x.IsActive, x.LetterDate });
    builder.HasIndex(x => x.Status);
    builder.HasIndex(x => x.LetterType);
});

public sealed class LetterReferralConfiguration() : Mapping<LetterReferral>(builder =>
{
    builder.PartOf(x => x.Letter, x => x.Referrals);

    builder.Restrict(x => x.ReferredToEmployee, x => x.ReferredToDepartment);
});

/// <summary>
/// طبق «PEMS Letter Details — Controlled Lifecycle» بند ۱۳: Restrict (نه Cascade) طبق قرارداد
/// این نشست - حذف یک نامه نباید تاریخچه‌ی تصمیمات بازبینی‌اش را خودکار پاک کند؛ IsActive برای
/// حذف نرم به‌کار می‌رود.
/// </summary>
public sealed class LetterReviewConfiguration() : Mapping<LetterReview>(builder =>
{
    builder.RowOf(x => x.Letter, x => x.Reviews);

    builder.HasIndex(x => new { x.LetterId, x.CreatedDate });
});

public sealed class NotificationConfiguration() : Mapping<Notification>(builder =>
{
    builder.HasIndex(x => new { x.UserId, x.IsRead });

    // صندوق فعال (DismissedDate IS NULL) مرتب بر اساس تاریخ؛ (UserId,IsRead) برای شمارنده کافی است
    builder.HasIndex(x => new { x.UserId, x.DismissedDate, x.CreatedDate });
});

public sealed class DocumentAttachmentLetterConfiguration() : Mapping<DocumentAttachment>(builder =>
{
    builder.RowOf(x => x.Letter, x => x.Attachments);
});

public sealed class DocumentAttachmentTechnicalQueryConfiguration() : Mapping<DocumentAttachment>(builder =>
{
    builder.RowOf(x => x.TechnicalQuery, x => x.Attachments);
});

public sealed class DocumentAttachmentMOCConfiguration() : Mapping<DocumentAttachment>(builder =>
{
    builder.RowOf(x => x.MOC, x => x.Attachments);
});
