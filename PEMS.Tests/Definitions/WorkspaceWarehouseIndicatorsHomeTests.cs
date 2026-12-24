using System.Text.RegularExpressions;
using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1341 (W5-S): the operations of the warehouse intake, the replenishment, the global search, the chat,
/// the KPI pages and the reports run from the named-function home (PEMS.Web.Functions.Warehouse, .Workspace, .Indicators) with the model, action and permission each had on its
/// deleted *Operations interface. The moved services are served by the home as their contracts, and the moved search providers
/// stay out of the home's scan: Program.cs registers them, in its own order.
/// </summary>
public class WorkspaceWarehouseIndicatorsHomeTests
{
    public static TheoryData<string, string, string?, string> Operations => new()
    {
        { "WarehouseIntake", "Header", "StoreRequisition.View", "Warehouse" },
        { "WarehouseIntake", "Lines", "StoreRequisition.View", "Warehouse" },
        { "WarehouseIntake", "SourceAll", "StoreRequisition.Create", "Warehouse" },
        { "WarehouseIntake", "SourceLine", "StoreRequisition.Create", "Warehouse" },
        { "Replenishment", "List", "ReplenishmentRecommendation.View", "Warehouse" },
        { "Replenishment", "LastRun", "ReplenishmentRecommendation.View", "Warehouse" },
        { "Replenishment", "Notes", "ReplenishmentRecommendation.View", "Warehouse" },
        { "Replenishment", "Detail", "ReplenishmentRecommendation.View", "Warehouse" },
        { "Replenishment", "Sources", "ReplenishmentRecommendation.View", "Warehouse" },
        { "Replenishment", "History", "ReplenishmentRecommendation.View", "Warehouse" },
        { "Replenishment", "Run", "ReplenishmentRecommendation.Create", "Warehouse" },
        { "Replenishment", "Dismiss", "ReplenishmentRecommendation.Edit", "Warehouse" },
        { "Replenishment", "Reopen", "ReplenishmentRecommendation.Edit", "Warehouse" },
        { "ChatAssistant", "History", null, "Workspace" },
        { "ChatAssistant", "Ask", null, "Workspace" },
        { "ChatAssistant", "Clear", null, "Workspace" },
        { "Kpi", "Dashboard", "Reliability.View", "Indicators" },
        { "Kpi", "Tiles", "Reliability.View", "Indicators" },
        { "Kpi", "Overview", "Reliability.View", "Indicators" },
        { "Kpi", "Breakdown", "Reliability.View", "Indicators" },
        { "Kpi", "Targets", "Reliability.View", "Indicators" },
        { "Kpi", "TargetChoices", "Reliability.View", "Indicators" },
        { "Kpi", "SaveTarget", "Reliability.Edit", "Indicators" },
        { "Report", "Correspondence", null, "Workspace" },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1341_each_operation_of_the_lane_runs_on_the_home_with_the_permission_it_had(string model, string action, string? permission, string folder)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get(model, action);

        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
        Assert.Empty(operation.Roles);   // none of the deleted interfaces named roles
        Assert.Equal(EngineRegistrations.FunctionNamespace + "." + folder, operation.ServiceType.Namespace);
        Assert.False(operation.ServiceType.IsInterface);
    }

    [Fact]
    public void SCRUM_1341_the_moved_services_are_served_by_the_home_as_their_contracts()
    {
        var home = EngineRegistrations.ModuleClassTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace);

        foreach (var contract in new[]
                 {
                     typeof(IWarehouseIntakeService), typeof(IReplenishmentRecommendationService), typeof(INetDemandService), typeof(IUsableStockService),
                     typeof(ICorrespondenceReportService),
                     typeof(IExecutiveKpiService), typeof(IKpiService), typeof(IKpiTargetService),
                 })
            Assert.Single(home, t => EngineRegistrations.ModuleContracts(t).Contains(contract));
    }
}
