using PEMS.Application.DTOs;
using PEMS.Web.Functions.Indicators;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-944: the executive KPI tile cards are coloured by status as at the baseline (met green, near amber, missed red, otherwise plain).</summary>
public sealed class KpiTileToneTests
{
    [Theory]
    [InlineData(KpiStatuses.Met, "success")]
    [InlineData(KpiStatuses.Near, "warning")]
    [InlineData(KpiStatuses.Missed, "danger")]
    [InlineData(KpiStatuses.NoTarget, "")]
    [InlineData(KpiStatuses.NoData, "")]
    public void A_status_has_the_baseline_tone(string status, string tone) => Assert.Equal(tone, KpiFunctions.StatusTone(status));
}
