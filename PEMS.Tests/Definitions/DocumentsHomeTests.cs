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
        { "EngineeringDocument", "Freeze", "EngineeringDocuments.Freeze" },
        { "EngineeringDocument", "Unfreeze", "EngineeringDocuments.Unfreeze" },
        { "EngineeringDocument", "Hold", "EngineeringDocuments.Hold" },
        { "EngineeringDocument", "ReleaseHold", "EngineeringDocuments.ReleaseHold" },
        { "EngineeringDocument", "Submit", null },
        { "EngineeringDocument", "Check", null },
        { "EngineeringDocument", "IdcRespond", null },
        { "EngineeringDocument", "Approve", "EngineeringDocuments.Approve" },
        { "EngineeringDocument", "Reject", null },
        { "EngineeringDocument", "Issue", null },
        { "EngineeringDocument", "ReviseAndResubmit", null },
        { "EngineeringDocument", "RecordClientResponse", null },
        { "EngineeringDocument", "SetCommentAction", null },
        { "EngineeringDocument", "Delete", "EngineeringDocuments.Delete" },
        { "EngineeringDocument", "DeleteAttachment", "EngineeringDocuments.Edit" },
        { "EngineeringDocument", "CreateRevision", "EngineeringDocuments.Create" },
        { "EngineeringDocument", "AnalyzeRelationships", null },
        { "EngDocForm", "Create", "EngineeringDocuments.Create" },
        { "EngDocForm", "One", "EngineeringDocuments.Edit" },
        { "EngDocForm", "Edit", "EngineeringDocuments.Edit" },
        { "EngDocForm", "UploadAttachment", "EngineeringDocuments.Edit" },
        { "EngDocForm", "Contracts", "EngineeringDocuments.View" },
        { "EngDocForm", "MaterialRequisitions", "EngineeringDocuments.View" },
        { "EngDocForm", "Revisions", "EngineeringDocuments.Edit" },
        { "EngDocDetail", "Head", "EngineeringDocuments.View" },
        { "EngDocDetail", "Stages", "EngineeringDocuments.View" },
        { "EngDocDetail", "Files", "EngineeringDocuments.View" },
        { "EngDocDetail", "Idc", "EngineeringDocuments.View" },
        { "EngDocDetail", "Revisions", "EngineeringDocuments.View" },
        { "EngDocDetail", "History", "EngineeringDocuments.View" },
        { "EngDocDetail", "Holds", "EngineeringDocuments.View" },
        { "EngDocDetail", "Transmittals", "EngineeringDocuments.View" },
        { "EngDocDetail", "Letters", "EngineeringDocuments.View" },
        { "EngDocDetail", "Comments", "EngineeringDocuments.View" },
        { "EngDocDetail", "Preview", "EngineeringDocuments.View" },
        { "EngDocDetail", "Pins", "EngineeringDocuments.View" },
        { "EngDocDetail", "SubmitDisciplines", "EngineeringDocuments.View" },
        { "EngDocDetail", "IncomingLetters", "EngineeringDocuments.View" },
        { "EngDocDetail", "OpenComments", "EngineeringDocuments.View" },
        { "EngDocDetail", "AddPin", "EngineeringDocuments.Edit" },
        { "EngineeringDashboard", "Summary", null },
        { "EngineeringDashboard", "MostRejected", null },
        { "EngineeringDashboard", "RevisionPressure", null },
        { "EngineeringDashboard", "AttentionQueue", null },
        { "EngineeringDashboard", "DisciplineRisk", null },
        { "EngineeringDashboard", "Disciplines", null },
        { "DocumentPage", "RegisterList", "DocumentRegister.View" },
        { "DocumentPage", "RegisterProjects", "DocumentRegister.View" },
        { "DocumentPage", "RegisterDisciplines", "DocumentRegister.View" },
        { "DocumentPage", "RegisterStatuses", "DocumentRegister.View" },
        { "DocumentPage", "RegisterExport", "DocumentRegister.View" },
        { "DocumentPage", "RegisterExportSelected", "DocumentRegister.View" },
        { "DocumentPage", "VdrList", "VDR.View" },
        { "DocumentPage", "VdrDashboard", "VDR.View" },
        { "DocumentPage", "VdrVendorsAtRisk", "VDR.View" },
        { "DocumentPage", "VdrStatuses", "VDR.View" },
        { "DocumentPage", "VdrExport", "VDR.View" },
        { "DocumentPage", "MdbList", "MDB.View" },
        { "DocumentPage", "MdbHead", "MDB.View" },
        { "DocumentPage", "MdbDocuments", "MDB.View" },
        { "DocumentPage", "MdbDocumentOptions", "MDB.View" },
        { "DocumentPage", "TransmittalList", "Transmittal.View" },
        { "DocumentPage", "TransmittalHead", "Transmittal.View" },
        { "DocumentPage", "TransmittalRecipients", "Transmittal.View" },
        { "DocumentPage", "TransmittalItems", "Transmittal.View" },
        { "DocumentPage", "TransmittalDocuments", "Transmittal.Create" },
        { "DocumentPage", "TransmittalCreate", "Transmittal.Create" },
        { "DocumentPage", "EngDocsList", "EngineeringDocuments.View" },
        { "DocumentPage", "EngDocsCounts", "EngineeringDocuments.View" },
        { "DocumentPage", "EngDocsStatuses", "EngineeringDocuments.View" },
        { "DocumentPage", "EngDocsExport", "EngineeringDocuments.View" },
        { "DocumentPage", "ReviewHead", "EngineeringDocuments.View" },
        { "DocumentPage", "ReviewStages", "EngineeringDocuments.View" },
        { "DocumentPage", "ReviewClassifications", "EngineeringDocuments.View" },
        { "DocumentPage", "ReviewTags", "EngineeringDocuments.View" },
        { "DocumentPage", "ReviewComments", "EngineeringDocuments.View" },
        { "DocumentPage", "DccCounts", "DCC.View" },
        { "DocumentPage", "DccUnlinked", "DCC.View" },
        { "DocumentPage", "DccRecent", "DCC.View" },
        { "DocumentPage", "IntelligenceCounts", "EngineeringDocuments.View" },
        { "DocumentPage", "IntelligenceStages", "EngineeringDocuments.View" },
        { "DocumentPage", "IntelligencePending", "EngineeringDocuments.View" },
        { "EngineeringDocumentFiles", "AddComment", null },
        { "EngineeringDocumentFiles", "RecordCommentResponse", null },
        { "VdrFiles", "AddComment", null },
        { "VdrFiles", "RecordCommentResponse", null },
        { "VdrFiles", "UploadSubmissionFile", "VDR.Edit" },
        { "VdrFiles", "UploadToFtp", "VDR.Edit" },
        { "VdrFiles", "UploadCommentSheet", null },
        { "VdrFiles", "UploadReplySheet", null },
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
