namespace PEMS.Application.Interfaces;

/// <summary>پیاده‌سازی واقعی بر پایه‌ی Microsoft.AspNetCore.DataProtection است (تنها مکانیزم رمزنگاری سمت سرور که هم‌اکنون در خودِ فریم‌ورک ASP.NET Core موجود
/// است؛ پیش از این هیچ الگوی رمزنگاری مشابهی در پروژه استفاده نشده بود - این یک قابلیت واقعاً جدید است، نه بسط یک الگوی قبلی).</summary>
public interface ICredentialProtector
{
    string Protect(string plaintext);

    string Unprotect(string protectedValue);
}
