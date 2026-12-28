using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>کد بازیابی یکبارمصرف حساب مدیر (SCRUM-355 / ۳۵۳.۲). هر مجموعه ۱۰ کد است که فقط یک بار (هنگام تولید) نمایش داده می‌شود؛ در این جدول فقط هش PBKDF2
/// و نمک هر کد ذخیره می‌شود - هرگز خود کد. فقط‌افزودنی: ردیف حذف نمی‌شود؛ تنها <see cref="UsedAtUtc"/> (مصرف) و <see cref="RevokedAtUtc"/> (باطل شدن با تولید
/// مجموعه‌ی جدید) یک بار از null به مقدار تغییر می‌کنند. هر دو concurrency token هستند تا یک کد در دو درخواست هم‌زمان دو بار مصرف نشود.</summary>
public class AdminRecoveryCode
{
    public int AdminRecoveryCodeId { get; set; }

    public int UserId { get; set; }

    public Guid BatchId { get; set; }

    [Secret]
    public byte[] CodeHash { get; set; } = Array.Empty<byte>();

    [Secret]
    public byte[] Salt { get; set; } = Array.Empty<byte>();

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UsedAtUtc { get; set; }

    public DateTime? RevokedAtUtc { get; set; }
}
