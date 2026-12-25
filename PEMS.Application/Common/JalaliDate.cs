using System.Globalization;

namespace PEMS.Application.Common;

/// <summary>
/// تبدیل‌های تاریخ جلالی (شمسی) برای شماره‌گذاری و نمایش. ذخیره‌سازی در پایگاه داده همیشه میلادی است؛ جلالی فقط برای سال شماره‌ی نامه‌ی وارده
/// (سال شمسی از ۱ فروردین شروع می‌شود) و نمایش به کاربر استفاده می‌شود.
/// </summary>
public static class JalaliDate
{
    private static readonly PersianCalendar Calendar = new();

    /// <summary>نمایش «۱۴۰۵/۰۲/۰۵» با ارقام لاتین (yyyy/MM/dd).</summary>
    public static string Format(DateTime date)
    {
        return $"{Calendar.GetYear(date):D4}/{Calendar.GetMonth(date):D2}/{Calendar.GetDayOfMonth(date):D2}";
    }
}
