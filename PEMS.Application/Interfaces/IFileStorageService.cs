namespace PEMS.Application.Interfaces;

/// <summary>Key برگشتی یک رشته‌ی نسبی است (نه مسیر فیزیکی مطلق، نه URL عمومی) - تنها از طریق این سرویس قابل تبدیل به بایت واقعی است.</summary>
public interface IFileStorageService
{
    /// <summary>ذخیره‌ی محتوا؛ logicalFolder فقط برای سازمان‌دهی است (مثل پوشه‌بندی امروز: vdr/comments، letters، moc،...) - نام فایل فیزیکی همیشه GUID
    /// تولیدشده توسط خودِ سرویس است، هرگز از ورودی کاربر مشتق نمی‌شود (جلوگیری ساختاری از Path Traversal).</summary>
    Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content);

    Task<Stream> OpenReadAsync(string key);

    Task<bool> ExistsAsync(string key);

    Task DeleteAsync(string key);
}
