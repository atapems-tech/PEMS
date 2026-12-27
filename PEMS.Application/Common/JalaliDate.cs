using System.Globalization;

namespace PEMS.Application.Common;

/// <summary>تبدیل‌های تاریخ جلالی (شمسی) برای شماره‌گذاری و نمایش.</summary>
public static class JalaliDate
{
    private static readonly PersianCalendar Calendar = new();

    public static string Format(DateTime date)
    {
        return $"{Calendar.GetYear(date):D4}/{Calendar.GetMonth(date):D2}/{Calendar.GetDayOfMonth(date):D2}";
    }
}
