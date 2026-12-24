using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1339 (W5-M): the operations of the equipment pages, functional location import, equipment to functional location assignment, relationship pages, reliability pages and CMMS readiness
/// areas run from the named-function home with the model, action, permission and roles each had on its deleted *Operations (or ICmmsReadinessReads) interface. The equipment pages keep no
/// permission (signed-in users only, like before). The services of the lane moved into the home too; the home registers each as itself and as the contract it had in Program.cs.
/// </summary>
public class AssetsReliabilityHomeTests
{
    public static TheoryData<string, string, string?, string?> Operations => new()
    {
        { "EquipmentPage", "Passport", null, null },
        { "RelationshipPage", "Explore", "Relationship.View", null },
        { "CmmsReadiness", "Totals", "MaintenanceMasterData.View", null },
        { "CmmsReadiness", "ClassBacklog", "MaintenanceMasterData.View", null },
        { "CmmsReadiness", "Equipment", "MaintenanceMasterData.View", null },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1339_each_operation_of_the_six_areas_runs_on_the_home_with_the_permission_and_roles_it_had(string model, string action, string? permission, string? roles)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get(model, action);

        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
        Assert.Equal((roles ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Order(), operation.Roles.Order());
        Assert.StartsWith(EngineRegistrations.FunctionNamespace + ".", operation.ServiceType.Namespace);
        Assert.False(operation.ServiceType.IsInterface);
    }

    public static TheoryData<Type, Type> Services => new()
    {
        { typeof(PEMS.Web.Functions.Assets.EquipmentService), typeof(IEquipmentService) },
        { typeof(PEMS.Web.Functions.Assets.FunctionalLocationService), typeof(IFunctionalLocationService) },
        { typeof(PEMS.Web.Functions.Reliability.EquipmentClassCoverageService), typeof(IEquipmentClassCoverageService) },
        { typeof(PEMS.Web.Functions.Reliability.RelationshipService), typeof(IRelationshipService) },
        { typeof(PEMS.Web.Functions.Maintenance.EquipmentReadinessService), typeof(IEquipmentReadinessService) },
    };

    [Theory]
    [MemberData(nameof(Services))]
    public void SCRUM_1339_each_moved_service_is_a_class_of_the_home_and_serves_the_contract_it_had(Type service, Type contract)
    {
        var home = EngineRegistrations.ModuleClassTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace);

        Assert.Contains(service, home);
        Assert.Contains(contract, EngineRegistrations.ModuleContracts(service));
    }

    [Fact]
    public async Task The_explorer_without_a_start_point_returns_nothing()
        => Assert.Null(await new PEMS.Web.Functions.Reliability.RelationshipPagesFunctions(null!).ExploreAsync("search", null, " "));
}
