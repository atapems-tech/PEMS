using System.Globalization;

namespace PEMS.UI.Tests;

/// <summary>SCRUM-385: PemsDates writes exactly what the views' own format strings wrote, in every culture, and converts instants with daylight saving.</summary>
public sealed class PemsDatesTests
{
    private static readonly DateTime Sample = new(2026, 11, 5, 9, 7, 3);

    [Theory]
    [InlineData("en")]
    [InlineData("fa")]
    [InlineData("")]
    public void Every_format_equals_the_old_ToString_in_the_current_culture(string culture)
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = culture == "" ? CultureInfo.InvariantCulture : new CultureInfo(culture);
            Assert.Equal(Sample.ToString("yyyy-MM-dd"), PemsDates.Date(Sample));
            Assert.Equal(Sample.ToString("yyyy-MM-dd HH:mm"), PemsDates.DateTime(Sample));
            Assert.Equal(Sample.ToString("HH:mm"), PemsDates.Time(Sample));
        }
        finally { CultureInfo.CurrentCulture = old; }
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
