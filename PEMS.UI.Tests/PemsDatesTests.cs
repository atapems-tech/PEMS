using System.Globalization;

namespace PEMS.UI.Tests;

/// <summary>PemsDates writes a date in the calendar and the digits of the reader.</summary>
public sealed class PemsDatesTests
{
    private static readonly DateTime Sample = new(2026, 11, 5, 9, 7, 3);

    [Theory]
    [InlineData("en", "2026-11-05", "09:07")]
    [InlineData("", "2026-11-05", "09:07")]
    [InlineData("fa", "۱۴۰۵/۰۸/۱۴", "۰۹:۰۷")]
    public void A_date_is_written_in_the_calendar_and_the_digits_of_the_reader(string culture, string day, string time)
    {
        var old = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(culture);
            Assert.Equal(day, PemsDates.Date(Sample));
            Assert.Equal(day + " " + time, PemsDates.DateTime(Sample));
            Assert.Equal(time, PemsDates.Time(Sample));
        }
        finally { CultureInfo.CurrentUICulture = old; }
    }

    [Fact]
    public void Dates_times_offsets_and_nulls_are_accepted_and_a_null_stays_null()
    {
        Assert.Equal("2026-11-05", PemsDates.Date(new DateOnly(2026, 11, 5)));
        Assert.Equal("09:07", PemsDates.Time(new TimeOnly(9, 7)));
        Assert.Equal("2026-11-05 09:07", PemsDates.DateTime(new DateTimeOffset(Sample, TimeSpan.FromHours(3.5))));
        Assert.Null(PemsDates.Date(null));
        DateTime? none = null;
        Assert.Equal("-", PemsDates.Date(none) ?? "-");
        dynamic late = Sample;   // a dynamic view model value binds at run time
        Assert.Equal("2026-11-05", (string?)PemsDates.Date(late));
    }
}
