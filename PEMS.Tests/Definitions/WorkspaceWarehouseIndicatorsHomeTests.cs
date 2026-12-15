using System.Text.RegularExpressions;
using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1341 (W5-S): the operations of the warehouse intake, the replenishment, the global search, the home, the dashboard settings and chat, the executive dashboard, the quick setup,
/// My Work, the KPI pages and the reports run from the named-function home (PEMS.Web.Functions.Warehouse, .Workspace, .Indicators) with the model, action and permission each had on its
/// deleted *Operations interface (IReportReads: after the W5 close step moves ReportReads). The moved services are served by the home as their contracts, and the moved search providers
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
        { "GlobalSearch", "Search", null, "Workspace" },
        { "Home", "Kpis", null, "Workspace" },
        { "Home", "DocumentsByStatus", null, "Workspace" },
        { "Home", "Disciplines", null, "Workspace" },
        { "Home", "Attention", null, "Workspace" },
        { "Home", "Widgets", null, "Workspace" },
        { "DashboardSettings", "Layout", null, "Workspace" },
        { "DashboardSettings", "WidgetChoices", null, "Workspace" },
        { "DashboardSettings", "SaveWidget", null, "Workspace" },
        { "DashboardSettings", "Reset", null, "Workspace" },
        { "ChatAssistant", "History", null, "Workspace" },
        { "ChatAssistant", "Ask", null, "Workspace" },
        { "ChatAssistant", "Clear", null, "Workspace" },
        { "ExecutiveDashboard", "Data", null, "Workspace" },
        { "QuickSetup", "Steps", "Setup.View", "Workspace" },
        { "MyWork", "Approvals", null, "Workspace" },
        { "MyWork", "Summary", null, "Workspace" },
        { "Kpi", "Dashboard", "Reliability.View", "Indicators" },
        { "Kpi", "Tiles", "Reliability.View", "Indicators" },
        { "Kpi", "Overview", "Reliability.View", "Indicators" },
        { "Kpi", "Breakdown", "Reliability.View", "Indicators" },
        { "Kpi", "Targets", "Reliability.View", "Indicators" },
        { "Kpi", "TargetChoices", "Reliability.View", "Indicators" },
        { "Kpi", "SaveTarget", "Reliability.Edit", "Indicators" },
        { "Report", "Correspondence", null, "Workspace" },
        { "Report", "Engineering", null, "Workspace" },
        { "Report", "Vdr", null, "Workspace" },
        { "Report", "Cmms", null, "Workspace" },
        { "Report", "Procurement", "ProcurementPackage.View", "Workspace" },
        { "Report", "ProcurementPipeline", "ProcurementPackage.View", "Workspace" },
        { "Report", "Operations", null, "Workspace" },
        { "Report", "Disciplines", null, "Workspace" },
        { "Report", "WorkCenters", null, "Workspace" },
        { "Report", "MaterialItems", null, "Workspace" },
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
                     typeof(IGlobalSearchService), typeof(IUserDashboardService), typeof(IExecutiveDashboardService), typeof(ISetupService), typeof(IMyWorkService),
                     typeof(ICorrespondenceReportService), typeof(IEngineeringReportService), typeof(IVDRReportService), typeof(ICmmsReportService),
                     typeof(IProcurementReportService), typeof(IOperationsReportService),
                     typeof(IExecutiveKpiService), typeof(IKpiService), typeof(IKpiTargetService), typeof(ITaskService), typeof(IVDRService),
                 })
            Assert.Single(home, t => EngineRegistrations.ModuleContracts(t).Contains(contract));
    }

    [Fact]
    public void SCRUM_1341_the_search_providers_moved_into_the_home_but_the_scan_does_not_register_them()
    {
        var providers = typeof(EngineRegistrations).Assembly.GetTypes()
            .Where(t => t.Namespace == EngineRegistrations.FunctionNamespace + ".Workspace.SearchProviders" && typeof(ISearchableEntityProvider).IsAssignableFrom(t) && !t.IsAbstract)
            .ToList();
        var home = EngineRegistrations.ModuleClassTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace);

        Assert.Contains(providers, t => t.Name == "LetterSearchProvider");
        Assert.Contains(providers, t => t.Name == "EngineeringDocumentSearchProvider");
        Assert.Contains(providers, t => t.Name == "PartCatalogueRequestSearchProvider");
        Assert.All(providers, t => Assert.DoesNotContain(t, home));
        Assert.All(providers, t => Assert.DoesNotContain(typeof(ISearchableEntityProvider), EngineRegistrations.ModuleContracts(t)));
    }

    /// <summary>The order the providers had before the move: the search shows the groups in it, and the palette keeps it for equal scores (the engines' RecordSearchProvider comes after them).</summary>
    private static readonly string[] ProviderOrder =
    [
        "EquipmentSearchProvider", "EngineeringDocumentSearchProvider", "VdrItemSearchProvider", "LetterSearchProvider", "VendorSearchProvider",
        "ProjectSearchProvider", "EmployeeSearchProvider", "DepartmentSearchProvider", "DisciplineSearchProvider", "MaterialRequisitionSearchProvider",
        "WorkOrderSearchProvider", "ContractSearchProvider", "DocumentRevisionSearchProvider", "TechnicalQuerySearchProvider", "PartCatalogueRequestSearchProvider",
        "MOCSearchProvider", "SparePartSearchProvider", "EquipmentTagSearchProvider", "AttachmentSearchProvider", "NotificationSearchProvider",
        "HelpArticleSearchProvider",
    ];

    [Fact]
    public void SCRUM_1341_Program_registers_the_moved_search_providers_once_each_in_the_order_they_had()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "PEMS.slnx"))) root = root.Parent;
        var program = File.ReadAllText(Path.Combine(root!.FullName, "PEMS.Web", "Program.cs"));

        var registered = Regex.Matches(program, @"(?m)^builder\.Services\.AddScoped<ISearchableEntityProvider, PEMS\.Web\.Functions\.Workspace\.SearchProviders\.(\w+)>\(\);").Select(m => m.Groups[1].Value);

        Assert.Equal(ProviderOrder, registered);
    }
}
