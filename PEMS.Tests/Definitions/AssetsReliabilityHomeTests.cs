using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1339 (W5-M): what is left of the equipment and reliability home: the functional location service, registered as itself and as the contract it had in Program.cs. The equipment, relationship,
/// reliability and CMMS readiness pages are definitions (SCRUM-1086, SCRUM-1089, SCRUM-1090, SCRUM-1349); their operations and services are deleted.
/// </summary>
public class AssetsReliabilityHomeTests
{
    public static TheoryData<Type, Type> Services => new()
    {
        { typeof(PEMS.Web.Functions.Assets.FunctionalLocationService), typeof(IFunctionalLocationService) },
    };

    [Theory]
    [MemberData(nameof(Services))]
    public void SCRUM_1339_each_moved_service_is_a_class_of_the_home_and_serves_the_contract_it_had(Type service, Type contract)
    {
        var home = EngineRegistrations.ModuleClassTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace);

        Assert.Contains(service, home);
        Assert.Contains(contract, EngineRegistrations.ModuleContracts(service));
    }
}
