using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1340 (W5-D): the operations of the import preview, import center, AI insights, AI search, table extraction (commands and pages), help and help pages areas run
/// from the named-function home (modules imports, ai and help) with the model, action and permission each had (an operation that had no permission keeps none: it checks in
/// its own code, like before). The services this lane was the last user of are module classes of the home, registered as the same contracts; the help administration and the
/// knowledge base search keep their operations, roles and permission on their service contracts.
/// </summary>
public class ImportsAiHelpHomeTests
{
    public static TheoryData<string, string, string?, string> Operations => new()
    {
        { "ImportPreview", "Validate", null, "Imports" },
        { "ImportPreview", "Summary", null, "Imports" },
        { "ImportPreview", "Rows", null, "Imports" },
        { "ImportPreview", "Commit", null, "Imports" },
        { "ImportPreview", "Errors", null, "Imports" },
        { "ImportCenter", "Entries", null, "Imports" },
        { "ImportCenter", "ImportEmployees", null, "Imports" },
        { "ImportCenter", "ImportInstruments", null, "Imports" },
        { "AiInsights", "NcrPatterns", null, "Ai" },
        { "AiInsights", "DelaySummary", null, "Ai" },
        { "AiInsights", "DelayByDiscipline", null, "Ai" },
        { "AiInsights", "DelayByStage", null, "Ai" },
        { "AiInsights", "DelayByVendor", null, "Ai" },
        { "AiSearch", "Search", null, "Ai" },
        { "AiSearch", "Disciplines", null, "Ai" },
        { "AiSearch", "DocumentTypes", null, "Ai" },
        { "AiSearch", "Statuses", null, "Ai" },
        { "TableExtraction", "StageForReview", "TableExtraction.Create", "Ai" },
        { "TableExtraction", "ConfirmRow", "TableExtraction.Approve", "Ai" },
        { "TableExtraction", "BulkConfirm", "TableExtraction.Approve", "Ai" },
        { "TableExtraction", "ConfirmRowManual", "TableExtraction.Approve", "Ai" },
        { "TableExtraction", "RejectRow", "TableExtraction.Create", "Ai" },
        { "TablePage", "Analysis", "TableExtraction.View", "Ai" },
        { "TablePage", "AnalysisWarnings", "TableExtraction.View", "Ai" },
        { "TablePage", "AnalysisRows", "TableExtraction.View", "Ai" },
        { "Help", "Articles", null, "Help" },
        { "Help", "Categories", null, "Help" },
        { "Help", "Context", null, "Help" },
        { "Help", "Article", null, "Help" },
        { "Help", "Related", null, "Help" },
        { "Help", "Ask", null, "Help" },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1340_each_operation_of_the_eight_areas_runs_on_the_home_with_the_permission_it_had(string model, string action, string? permission, string module)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get(model, action);

        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
        Assert.Empty(operation.Roles);
        Assert.Equal(EngineRegistrations.FunctionNamespace + "." + module, operation.ServiceType.Namespace);
        Assert.False(operation.ServiceType.IsInterface);
    }

    public static TheoryData<Type, string> Services => new()
    {
        { typeof(IHelpService), "Help" },
        { typeof(IHelpVisualService), "Help" },
        { typeof(IHelpWorkflowDiagramService), "Help" },
        { typeof(IHelpAiExplainerService), "Help" },
        { typeof(IHelpStandardReferenceService), "Help" },
        { typeof(IHelpPageService), "Help" },
        { typeof(IEngineeringCopilotService), "Ai" },
        { typeof(ITableExtractionImportService), "Ai" },
        { typeof(IKnowledgeBaseService), "Ai" },
        { typeof(IChatAssistantService), "Ai" },
    };

    [Theory]
    [MemberData(nameof(Services))]
    public void SCRUM_1340_each_moved_service_is_a_module_class_of_the_home_registered_as_its_contract(Type contract, string module)
    {
        var home = EngineRegistrations.ModuleClassTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace)
            .Where(t => EngineRegistrations.ModuleContracts(t).Contains(contract)).ToList();

        var service = Assert.Single(home);
        Assert.Equal(EngineRegistrations.FunctionNamespace + "." + module, service.Namespace);
    }

    [Theory]
    [InlineData("AdminArticles")]
    [InlineData("ArticleOf")]
    [InlineData("Visuals")]
    [InlineData("VisualOf")]
    [InlineData("StandardMatrix")]
    [InlineData("StandardOf")]
    [InlineData("History")]
    [InlineData("CategoryOptions")]
    [InlineData("WorkflowSourceOptions")]
    [InlineData("SaveArticle")]
    [InlineData("ArticleSetPublished")]
    [InlineData("DeleteArticle")]
    [InlineData("SaveVisual")]
    [InlineData("VisualSetPublished")]
    [InlineData("DeleteVisual")]
    [InlineData("SaveStandard")]
    [InlineData("StandardSetPublished")]
    [InlineData("DeleteStandard")]
    public void SCRUM_1340_the_help_administration_operations_keep_their_contract_and_roles(string action)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get("Help", action);

        Assert.NotNull(operation);
        Assert.Equal(typeof(IHelpPageService), operation!.ServiceType);
        Assert.Null(operation.Permission);
        Assert.Equal(new[] { "SystemAdmin", "EngineeringManager" }, operation.Roles);
    }

    [Fact]
    public void SCRUM_1340_the_knowledge_base_search_keeps_its_contract()
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get("KnowledgeBase", "Search");

        Assert.NotNull(operation);
        Assert.Equal(typeof(IKnowledgeBaseService), operation!.ServiceType);
        Assert.Null(operation.Permission);
        Assert.Empty(operation.Roles);
    }
}
