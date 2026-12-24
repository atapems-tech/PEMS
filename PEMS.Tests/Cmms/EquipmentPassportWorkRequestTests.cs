using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Functions.Assets;
using PEMS.Web.Functions.Reliability;

namespace PEMS.Tests.Cmms;

/// <summary>
/// The strategies and maintenance plans of the equipment page; its head and other lists are sources of their models (AssetsEquipmentShippedTests).
/// </summary>
public class EquipmentPassportWorkRequestTests
{
    [Fact]
    public async Task Passport_ExposesStrategiesAndPlans_FromExistingEquipmentRelations()
    {
        var ctx = PemsDbContextFactory.CreateInMemory(nameof(Passport_ExposesStrategiesAndPlans_FromExistingEquipmentRelations));
        ctx.Projects.Add(new Project { ProjectId = 1, ProjectCode = "TP", ProjectName = "P" });
        ctx.Disciplines.Add(new Discipline { DisciplineId = 1, Code = "MECH", Name = "Mechanical" });
        ctx.Equipments.AddRange(
            new Equipment { EquipmentId = 1, TagNumber = "P-101", Name = "Pump", EquipmentType = "Pump", ProjectId = 1, DisciplineId = 1 },
            new Equipment { EquipmentId = 2, TagNumber = "P-102", Name = "Other", EquipmentType = "Pump", ProjectId = 1, DisciplineId = 1 });
        ctx.MaintenanceStrategies.AddRange(
            new MaintenanceStrategy { MaintenanceStrategyId = 1, EquipmentId = 1, StrategyType = "Preventive", RecommendedTriggerType = "Calendar" },
            new MaintenanceStrategy { MaintenanceStrategyId = 2, EquipmentId = 2, StrategyType = "Predictive", RecommendedTriggerType = "Meter" });
        ctx.MaintenancePlans.Add(new MaintenancePlan { MaintenancePlanId = 1, EquipmentId = 1, MaintenanceStrategyId = 1, PlanNumber = "PM-1", Title = "T", NextDueDate = DateTime.Today });
        await ctx.SaveChangesAsync();

        var svc = new EquipmentService(ctx, new RelationshipService(ctx));
        var passport = await svc.GetPassportAsync(1);

        Assert.Equal(new[] { "Preventive" }, passport!.Strategies.Select(x => x.StrategyType));
        Assert.Equal(new[] { "PM-1" }, passport.Plans.Select(x => x.PlanNumber));
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;
}
