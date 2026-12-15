using PEMS.Application.DTOs;
using PEMS.Web.Functions.Indicators;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-944: the executive KPI overview counts the KPIs met, near, missed and without data, in the baseline order and colours.</summary>
public sealed class KpiOverviewTests
{
    [Fact]
    public void The_overview_counts_each_status_in_the_baseline_order()
    {
        var rows = KpiFunctions.Overview(
            [KpiStatuses.Met, KpiStatuses.Met, KpiStatuses.Missed, KpiStatuses.NoTarget, KpiStatuses.NoData, KpiStatuses.NoData, KpiStatuses.NoData], s => "label-" + s);

        Assert.Equal([KpiStatuses.Met, KpiStatuses.Near, KpiStatuses.Missed, KpiStatuses.NoData], rows.Select(r => r.StatusKey));
        Assert.Equal([2, 0, 1, 3], rows.Select(r => r.Count));
        Assert.Equal(["success", "warning", "danger", ""], rows.Select(r => r.Tone));
        Assert.Equal("label-" + KpiStatuses.Met, rows[0].Status);
    }
}
