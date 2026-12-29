using PEMS.UI.Components;

namespace PEMS.UI.Tests;

public sealed class CalendarTests
{
    [Fact]
    public void Renders_Month_Grid_And_Toned_Event_Links()
    {
        var html = UiTestRenderer.Html<PemsCalendar>(new CalendarOptions
        {
            Id = "maint-cal",
            Variant = "minimal",
            Title = "Maintenance calendar",
            Year = 2026,
            Month = 12,
            Events =
            [
                new CalendarEvent { Date = "2026-12-15", Title = "PM-101 Pump A", Href = "/p/work-order-details?id=1", Tone = "warning" }
            ]
        });

        Assert.Contains("Maintenance calendar", html);
        Assert.Contains("2026-12", html);
        Assert.Contains("data-date=\"2026-12-15\"", html);
        Assert.Contains("PM-101 Pump A", html);
        Assert.Contains("pems-calendar__event--warning", html);
        Assert.Contains("/p/work-order-details?id=1", html);
    }
}
