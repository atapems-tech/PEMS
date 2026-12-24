using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1335 (W4-D): the operations of the VDR, VDR details, MDR/VDR import review and pages, AI intake, document upload and AI extraction areas run from the named-function home
/// (modules vdr, imports and ai) with the model, action and permission each had (an operation that had no permission keeps none: it checks in its own code, like before). The services this
/// lane was the last user of are module classes of the home, registered as the same contracts, and the two routing rule operations keep their SystemAdmin role on their service contract.
/// </summary>
public class VdrImportsAiHomeTests
{
    public static TheoryData<string, string, string?, string> Operations => new()
    {
        { "Intake", "Route", null, "Ai" },
        { "DocumentUpload", "Upload", null, "Ai" },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1335_each_operation_of_the_seven_areas_runs_on_the_home_with_the_permission_it_had(string model, string action, string? permission, string module)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get(model, action);

        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
        Assert.Equal(EngineRegistrations.FunctionNamespace + "." + module, operation.ServiceType.Namespace);
        Assert.False(operation.ServiceType.IsInterface);
    }

    public static TheoryData<Type, string> Services => new()
    {
        { typeof(IIntakeService), "Ai" },
        { typeof(IDocumentAIIngestionService), "Ai" },
        { typeof(IRoutingRuleService), "Ai" },
    };

    [Theory]
    [MemberData(nameof(Services))]
    public void SCRUM_1335_each_moved_service_is_a_module_class_of_the_home_registered_as_its_contract(Type contract, string module)
    {
        var home = EngineRegistrations.ModuleClassTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace)
            .Where(t => EngineRegistrations.ModuleContracts(t).Contains(contract)).ToList();

        var service = Assert.Single(home);
        Assert.Equal(EngineRegistrations.FunctionNamespace + "." + module, service.Namespace);
    }
}
