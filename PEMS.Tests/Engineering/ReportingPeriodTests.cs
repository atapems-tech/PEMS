using PEMS.Application.Common;

namespace PEMS.Tests.Engineering;

/// <summary>
/// The borders of a day, a month and a chosen range are certain, and a week without a set first day throws instead of guessing one.
/// </summary>
public class ReportingPeriodTests
{
    [Fact]
    public void Resolve_Day_ReturnsCalendarDayBoundaries_MidnightToMidnight()
    {
        // a day is the calendar day from midnight to midnight, not a guessed start hour
        var anchor = new DateTime(2026, 3, 15, 14, 30, 0);

        var range = ReportingPeriod.Resolve(PeriodType.Day, anchor);

        Assert.Equal(new DateTime(2026, 3, 15, 0, 0, 0), range.Start);
        Assert.Equal(new DateTime(2026, 3, 16, 0, 0, 0), range.End);
    }

    [Fact]
    public void Resolve_Month_ReturnsFullGregorianMonth()
    {
        var anchor = new DateTime(2026, 2, 10);

        var range = ReportingPeriod.Resolve(PeriodType.Month, anchor);

        Assert.Equal(new DateTime(2026, 2, 1), range.Start);
        Assert.Equal(new DateTime(2026, 3, 1), range.End); // February 2026 has 28 days
    }

    [Fact]
    public void Resolve_Month_LeapYear_HandlesFebruaryCorrectly()
    {
        var anchor = new DateTime(2028, 2, 10); // 2028 is a leap year

        var range = ReportingPeriod.Resolve(PeriodType.Month, anchor);

        Assert.Equal(new DateTime(2028, 3, 1), range.End);
        Assert.Equal(29, (range.End - range.Start).Days);
    }

    [Fact]
    public void Resolve_Week_WithoutExplicitWeekStartDay_Throws()
    {
        // no first day of the week is guessed
        var ex = Assert.Throws<InvalidOperationException>(() => ReportingPeriod.Resolve(PeriodType.Week, DateTime.Today));

        Assert.Contains("WeekStartDay", ex.Message);
    }

    [Fact]
    public void Resolve_Week_WithExplicitStartDay_ReturnsSevenDayRange()
    {
        // Saturday as the first day, only to check the calculation
        var wednesday = new DateTime(2026, 3, 18); // Wednesday

        var range = ReportingPeriod.Resolve(PeriodType.Week, wednesday, weekStartDay: DayOfWeek.Saturday);

        Assert.Equal(DayOfWeek.Saturday, range.Start.DayOfWeek);
        Assert.Equal(7, (range.End - range.Start).Days);
        Assert.True(wednesday >= range.Start && wednesday < range.End);
    }

    [Fact]
    public void Resolve_CustomRange_IsInclusiveOfToDate()
    {
        var from = new DateTime(2026, 1, 1);
        var to = new DateTime(2026, 1, 5);

        var range = ReportingPeriod.Resolve(PeriodType.CustomRange, from, to);

        Assert.Equal(from, range.Start);
        Assert.Equal(new DateTime(2026, 1, 6), range.End); // the end is exclusive: all of the 5th is in
    }

    [Fact]
    public void Resolve_CustomRange_ToDateBeforeFromDate_Throws()
    {
        var from = new DateTime(2026, 1, 10);
        var to = new DateTime(2026, 1, 5);

        Assert.Throws<ArgumentException>(() => ReportingPeriod.Resolve(PeriodType.CustomRange, from, to));
    }

    [Fact]
    public void Resolve_CustomRange_MissingDates_Throws()
    {
        Assert.Throws<ArgumentException>(() => ReportingPeriod.Resolve(PeriodType.CustomRange, null, null));
    }
}
