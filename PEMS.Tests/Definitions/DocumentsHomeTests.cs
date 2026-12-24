using PEMS.Application.Common;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1330 (W3-D): the operations of the engineering document, form, details, dashboard, document pages and document file areas run from the named-function home
/// with the model, action and permission each had (an operation that had no permission keeps none: it checks in its own code, like before).
/// </summary>
public class DocumentsHomeTests
{
    public static TheoryData<string, string, string?> Operations => new()
    {
        { "EngineeringDocument", "Submit", null },
        { "EngineeringDocument", "Check", null },
        { "EngineeringDocument", "IdcRespond", null },
        { "EngineeringDocument", "Approve", "EngineeringDocuments.Approve" },
        { "EngineeringDocument", "Reject", null },
        { "EngineeringDocument", "Issue", null },
        { "EngineeringDocument", "ReviseAndResubmit", null },
        { "EngineeringDocument", "RecordClientResponse", null },
        { "EngDocDetail", "Head", "EngineeringDocuments.View" },
        { "EngDocDetail", "Stages", "EngineeringDocuments.View" },
        { "EngDocDetail", "Idc", "EngineeringDocuments.View" },
        { "EngDocDetail", "History", "EngineeringDocuments.View" },
        { "EngDocDetail", "SubmitDisciplines", "EngineeringDocuments.View" },
        { "EngineeringDashboard", "Summary", null },
        { "EngineeringDashboard", "MostRejected", null },
        { "EngineeringDashboard", "RevisionPressure", null },
        { "EngineeringDashboard", "AttentionQueue", null },
        { "EngineeringDashboard", "DisciplineRisk", null },
        { "EngineeringDashboard", "Disciplines", null },
        { "DocumentPage", "TransmittalCreate", "Transmittal.Create" },
        { "DocumentPage", "ReviewHead", "EngineeringDocuments.View" },
        { "DocumentPage", "ReviewStages", "EngineeringDocuments.View" },
        { "DocumentPage", "ReviewClassifications", "EngineeringDocuments.View" },
        { "DocumentPage", "ReviewTags", "EngineeringDocuments.View" },
        { "DocumentPage", "ReviewComments", "EngineeringDocuments.View" },
        { "DocumentPage", "IntelligenceCounts", "EngineeringDocuments.View" },
        { "DocumentPage", "IntelligenceStages", "EngineeringDocuments.View" },
        { "DocumentPage", "IntelligencePending", "EngineeringDocuments.View" },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1330_each_operation_of_the_six_document_areas_runs_on_the_home_with_the_permission_it_had(string model, string action, string? permission)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get(model, action);

        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
        Assert.Equal(EngineRegistrations.FunctionNamespace + ".Documents", operation.ServiceType.Namespace);
        Assert.False(operation.ServiceType.IsInterface);
    }
}
