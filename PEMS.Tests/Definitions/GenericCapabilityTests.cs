using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>Values the engines convert, show and refuse: time of day and enum values.</summary>
public sealed class GenericCapabilityTests
{
    private enum Level { Low, High }

    private sealed class Shift
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public TimeSpan Start { get; set; }
        public Level Level { get; set; }
    }

    [Fact]
    public void Time_of_day_and_enum_values_are_converted_shown_and_refused_when_they_do_not_fit()
    {
        var convert = typeof(EntityCatalog).Assembly.GetType("PEMS.Web.Definitions.EntityJson")!.GetMethod("Convert", [typeof(Type), typeof(string)])!;
        object? C(Type t, string? v) => convert.Invoke(null, [t, v]);
        Assert.Equal(new TimeSpan(6, 30, 0), C(typeof(TimeSpan), "06:30"));
        Assert.Equal(new TimeSpan(6, 30, 0), C(typeof(TimeSpan), "۰۶:۳۰"));
        Assert.Equal("NotConvertible", C(typeof(TimeSpan), "25:99")!.GetType().Name);
        Assert.Equal(Level.High, C(typeof(Level), "high"));
        Assert.Equal("NotConvertible", C(typeof(Level), "Nope")!.GetType().Name);
        Assert.Equal("NotConvertible", C(typeof(Level), "7")!.GetType().Name);                   // a number that is not a defined value
        var supported = typeof(EntityCatalog).Assembly.GetType("PEMS.Web.Definitions.EntityJson")!.GetMethod("Supported")!;
        Assert.True((bool)supported.Invoke(null, [typeof(TimeSpan)])!);
        Assert.True((bool)supported.Invoke(null, [typeof(Level?)])!);
        Assert.False((bool)supported.Invoke(null, [typeof(byte[])])!);
    }
}
