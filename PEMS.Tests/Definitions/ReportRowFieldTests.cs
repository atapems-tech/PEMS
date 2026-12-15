using PEMS.Web.Functions.Workspace;   // SCRUM-1341: ReportReads after the W5 close step
using PEMS.Web.Services;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-944: a Summary line of a flattened report carries the stable name of its DTO property, so a KPI tile can read one line by it whatever the language of the labels.</summary>
public sealed class ReportRowFieldTests
{
    private sealed record Dto(int TotalWorkOrders, int OpenCount, List<(string Priority, int Count)> ByPriority);

    [Fact]
    public void Summary_lines_carry_the_property_name_and_list_lines_do_not()
    {
        var rows = ReportReads.Flatten(new Dto(12, 3, [("High", 2)]), name => "label-" + name);

        var total = Assert.Single(rows, r => r.Field == "TotalWorkOrders");
        Assert.Equal("Summary", total.Key);
        Assert.Equal("12", total.Value);
        Assert.Equal(12d, total.Number);
        Assert.Equal("label-TotalWorkOrders", total.Name);
        Assert.Single(rows, r => r.Field == "OpenCount");

        var high = Assert.Single(rows, r => r.Key == "ByPriority");
        Assert.Equal("", high.Field);
        Assert.Equal("High", high.Name);
    }
}
