namespace PEMS.Application.Interfaces;

public interface IVendorService
{
    // پیدا کردن Vendor بر اساس نام (case-insensitive) یا ساخت خودکار آن - برای Import استفاده می‌شود
    Task<int> FindOrCreateByNameAsync(string name);
}
