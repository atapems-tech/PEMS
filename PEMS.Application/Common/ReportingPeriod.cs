namespace PEMS.Application.Common;

public enum PeriodType
{
    Day,
    Week,
    Month,
    CustomRange
}

/// <summary>The one place that computes a reporting period, so no report computes its own week or month.
/// Left out on purpose: the Jalali calendar (it belongs to the display; no Jalali date text is stored as the truth) and an "operational day" that starts at another hour (no approved business rule).
/// Day, week and month are plain calendar days of the server's time (00:00 to 23:59:59.999, as DateTime.Now everywhere else).
/// The start of the week has no default: the caller decides it, a guessed Saturday would be a business rule nobody approved.</summary>
public static class ReportingPeriod
{
    public readonly record struct Range(DateTime Start, DateTime End);

    /// <summary>
    /// بازه‌ی [Start, End) دقیق را برمی‌گرداند - End همیشه انحصاری است (شروع روز/بازه‌ی بعدی)،
    /// نه ۲۳:۵۹:۵۹.۹۹۹ (که با گرد کردن اعشار DateTime می‌تواند لبه‌ی بازه را از دست بدهد).
    /// Query هایی که از این بازه استفاده می‌کنند باید `>= Start &amp;&amp; &lt; End` بنویسند،
    /// نه `&lt;= End`.
    /// </summary>
    public static Range Resolve(PeriodType type, DateTime? anchorOrFrom = null, DateTime? to = null, DayOfWeek? weekStartDay = null)
    {
        switch (type)
        {
            case PeriodType.Day:
            {
                var day = (anchorOrFrom ?? DateTime.Now).Date;
                return new Range(day, day.AddDays(1));
            }

            case PeriodType.Month:
            {
                var anchor = (anchorOrFrom ?? DateTime.Now).Date;
                var start = new DateTime(anchor.Year, anchor.Month, 1);
                return new Range(start, start.AddMonths(1));
            }

            case PeriodType.Week:
            {
                if (weekStartDay is null)
                    throw new InvalidOperationException(
                        "شروع هفته (WeekStartDay) هنوز توسط کسب‌وکار تایید نشده - طبق «PEMS Operations Phase 2A» " +
                        "بخش ۱۵/۱۹، این متد هیچ پیش‌فرضی حدس نمی‌زند. مقدار را صریحاً به این متد بدهید.");

                var anchor = (anchorOrFrom ?? DateTime.Now).Date;
                var diff = ((int)anchor.DayOfWeek - (int)weekStartDay.Value + 7) % 7;
                var start = anchor.AddDays(-diff);
                return new Range(start, start.AddDays(7));
            }

            case PeriodType.CustomRange:
            {
                if (anchorOrFrom is null || to is null)
                    throw new ArgumentException("بازه‌ی سفارشی نیاز به هر دوی تاریخ شروع و پایان دارد.");
                if (to.Value.Date < anchorOrFrom.Value.Date)
                    throw new ArgumentException("تاریخ پایان نمی‌تواند قبل از تاریخ شروع باشد.");

                // طبق قرارداد End انحصاری بالا - تاریخ پایانِ کاربر شامل خودش می‌شود، پس یک روز
                // جلوتر می‌رویم تا کل آن روز را در بر بگیرد.
                return new Range(anchorOrFrom.Value.Date, to.Value.Date.AddDays(1));
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(type));
        }
    }
}
