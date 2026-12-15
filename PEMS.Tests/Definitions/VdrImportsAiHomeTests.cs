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
        { "VdrItem", "UpdateDetails", "VDR.Edit", "Vdr" },
        { "VdrItem", "Hold", "VDR.Hold", "Vdr" },
        { "VdrItem", "ReleaseHold", "VDR.ReleaseHold", "Vdr" },
        { "VdrItem", "Deactivate", "VDR.Delete", "Vdr" },
        { "VdrItem", "Create", "VDR.Create", "Vdr" },
        { "VdrItem", "SetCommentAction", null, "Vdr" },
        { "VdrDetail", "Head", "VDR.View", "Vdr" },
        { "VdrDetail", "Stages", "VDR.View", "Vdr" },
        { "VdrDetail", "Review", "VDR.View", "Vdr" },
        { "VdrDetail", "Submissions", "VDR.View", "Vdr" },
        { "VdrDetail", "Files", "VDR.View", "Vdr" },
        { "VdrDetail", "Comments", "VDR.View", "Vdr" },
        { "VdrDetail", "History", "VDR.View", "Vdr" },
        { "VdrDetail", "Letters", "VDR.View", "Vdr" },
        { "VdrDetail", "Preview", "VDR.View", "Vdr" },
        { "VdrDetail", "Pins", "VDR.View", "Vdr" },
        { "VdrDetail", "SubmissionOptions", "VDR.View", "Vdr" },
        { "VdrDetail", "AddPin", "VDR.Edit", "Vdr" },
        { "MdrImport", "ToggleRow", "MDRImport.Create", "Imports" },
        { "MdrImport", "Commit", "MDRImport.Approve", "Imports" },
        { "MdrImport", "Discard", "MDRImport.Delete", "Imports" },
        { "MdrImport", "RematchDisciplines", "MDRImport.Approve", "Imports" },
        { "MdrImport", "FixLegacyStatuses", "MDRImport.Approve", "Imports" },
        { "MdrImport", "Upload", "MDRImport.Create", "Imports" },
        { "VdrImport", "Upload", "VDR.Create", "Imports" },
        { "VdrImport", "ToggleRow", "VDR.Create", "Imports" },
        { "VdrImport", "Commit", "VDR.Approve", "Imports" },
        { "VdrImport", "Discard", "VDR.Delete", "Imports" },
        { "DocImportPage", "VdrBatches", "VDR.View", "Imports" },
        { "DocImportPage", "VdrBatch", "VDR.View", "Imports" },
        { "DocImportPage", "VdrRows", "VDR.View", "Imports" },
        { "DocImportPage", "MdrBatches", "MDRImport.View", "Imports" },
        { "DocImportPage", "MdrBatch", "MDRImport.View", "Imports" },
        { "DocImportPage", "MdrRows", "MDRImport.View", "Imports" },
        { "Intake", "Queue", null, "Ai" },
        { "Intake", "Detail", null, "Ai" },
        { "Intake", "Disciplines", null, "Ai" },
        { "Intake", "Route", null, "Ai" },
        { "Intake", "Reject", null, "Ai" },
        { "DocumentUpload", "Upload", null, "Ai" },
        { "AiExtraction", "Files", "AIExtraction.View", "Ai" },
        { "AiExtraction", "Review", "AIExtraction.View", "Ai" },
        { "AiExtraction", "Tags", "AIExtraction.View", "Ai" },
        { "AiExtraction", "Specs", "AIExtraction.View", "Ai" },
        { "AiExtraction", "ApproveTag", "AIExtraction.Approve", "Ai" },
        { "AiExtraction", "RejectTag", "AIExtraction.Create", "Ai" },
        { "AiExtraction", "ApproveSpec", "AIExtraction.Approve", "Ai" },
        { "AiExtraction", "RejectSpec", "AIExtraction.Create", "Ai" },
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
        { typeof(IVdrWorkflowService), "Vdr" },
        { typeof(IDocumentCommentService), "Documents" },
        { typeof(IDocumentHoldService), "Documents" },
        { typeof(IIntakeService), "Ai" },
        { typeof(IDocumentAIIngestionService), "Ai" },
        { typeof(IRoutingRuleService), "Ai" },
        { typeof(IMDRImportService), "Imports" },
        { typeof(IVDRImportService), "Imports" },
        { typeof(ILetterService), "Correspondence" },
        { typeof(ILetterReferralService), "Correspondence" },
        { typeof(ILetterRoutingRuleService), "Correspondence" },
        { typeof(IVendorService), "Supply" },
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

    [Theory]
    [InlineData("Set")]
    [InlineData("SetConfidence")]
    public void SCRUM_1335_the_routing_rule_operations_keep_their_contract_and_role(string action)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get("RoutingRule", action);

        Assert.NotNull(operation);
        Assert.Equal(typeof(IRoutingRuleService), operation!.ServiceType);
        Assert.Null(operation.Permission);
        Assert.Equal(new[] { "SystemAdmin" }, operation.Roles);
    }
}
