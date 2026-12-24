using PEMS.Application.Common;
using PEMS.Domain.Common;

namespace PEMS.Tests.Rcm;

/// <summary>What stays code of the RCM rules, without a database: the maps of the old labels and the schedule. The rules of a strategy are the rule set of the
/// model maintenance.strategy (SCRUM-1350): RcmStrategyLifecycleTests.</summary>
public class RcmRulesTests
{
    // ---------- B6: language-neutral codes / legacy conversion ----------

    [Theory]
    [InlineData("پیشگیرانه", "Preventive")]
    [InlineData("Preventive", "Preventive")]
    [InlineData("RunToFailure", "RunToFailure")]
    [InlineData("run-to-failure", "RunToFailure")]
    [InlineData("مبتنی بر وضعیت", "CBM")]
    [InlineData("اصلاحی", "Corrective")]
    [InlineData("PM", "Preventive")]
    public void LegacyStrategyTypeLabels_MapToStableCodes(string raw, string code)
        => Assert.Equal(code, LegacyMaps.StrategyType(raw));

    [Theory]
    [InlineData("روزانه", "Daily")]
    [InlineData("Daily", "Daily")]
    [InlineData("ماهانه", "Monthly")]
    [InlineData("Quarterly", "Quarterly")]
    [InlineData("سالانه", "Yearly")]
    public void LegacyFrequencyLabels_MapToStableCodes(string raw, string code)
        => Assert.Equal(code, LegacyMaps.Frequency(raw));

    [Theory]
    [InlineData("Economic", "NonOperational")]
    [InlineData("ایمنی", "Safety")]
    [InlineData("Safety", "Safety")]
    [InlineData("Operational", "Operational")]
    public void LegacyConsequenceLabels_MapToStableCodes(string raw, string code)
        => Assert.Equal(code, LegacyMaps.Consequence(raw));

    [Fact]
    public void UnknownLegacyValue_IsNotGuessed()
        => Assert.Null(LegacyMaps.StrategyType("fvvsd"));
}
