using PEMS.Application.Common;
using PEMS.Domain.Common;

namespace PEMS.Tests.Rcm;

/// <summary>What stays code of the RCM rules, without a database: the priority of a work order, the maps of the old labels and the schedule. The rules of a strategy are the rule set of the
/// model maintenance.strategy (SCRUM-1350): RcmStrategyLifecycleTests.</summary>
public class RcmRulesTests
{
    [Theory]
    [InlineData("Safety", "A", "Critical")]
    [InlineData("Safety", "B", "High")]
    [InlineData("Safety", "Unrated", "High")]
    [InlineData("Environmental", "C", "High")]
    [InlineData("Hidden", "B", "High")]
    [InlineData("Operational", "A", "High")]
    [InlineData("Operational", "B", "Medium")]
    [InlineData("NonOperational", "C", "Low")]
    [InlineData("NonOperational", "A", "Medium")]
    public void WorkOrderPriority_IsDerivedFromConsequenceAndCriticality(string consequence, string criticality, string expected)
        => Assert.Equal(expected, StrategyRules.DerivePriority(consequence, criticality));

    [Fact]
    public void HiddenFailureFlag_RaisesPriorityToAtLeastHigh()
        => Assert.Equal("High", StrategyRules.DerivePriority("Operational", "B", isHiddenFailure: true));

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

    private static readonly DateTime Now = new(2026, 10, 13, 10, 0, 0);

    // ---------- D19: schedule policy ----------

    [Fact]
    public void FixedSchedule_AnchorsOnPreviousDue_WhenNotOverdue()
        => Assert.Equal(Now.AddDays(10).AddDays(30), ScheduleCalculator.NextFixedDue(Now.AddDays(10), 30, Now));

    [Fact]
    public void FixedSchedule_JumpsToNextFutureOccurrence_WithoutCatchUpStorm()
    {
        // سررسید ۲۰۲۰ با تناوب ۳۰ روز: فقط یک گام به اولین سررسید آینده روی شبکه‌ی تناوب (نه ۷۰ سررسید جبرانی)
        var next = ScheduleCalculator.NextFixedDue(new DateTime(2020, 1, 1), 30, Now);
        Assert.True(next > Now);
        Assert.True(next <= Now.AddDays(30));
        Assert.Equal(0, (int)(next - new DateTime(2020, 1, 1)).TotalDays % 30);
    }

    [Fact]
    public void FloatingSchedule_IsMeasuredFromActualCompletion()
        => Assert.Equal(new DateTime(2026, 11, 20), ScheduleCalculator.NextFloatingDue(new DateTime(2026, 10, 21), 30));
}
