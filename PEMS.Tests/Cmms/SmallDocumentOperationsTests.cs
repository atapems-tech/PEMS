using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Cmms;

/// <summary>SCRUM-718, 760, 719, 762, 689: the commands of the MDR/VDR import review and document intelligence pages keep the permission of the controller action they replaced.</summary>
public class SmallDocumentOperationsTests
{
    private static readonly OperationCatalog Catalog = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);

    [Theory]
    [InlineData("EngineeringIntelligence", "ApproveClassification", "EngineeringDocuments.Approve")]
    [InlineData("EngineeringIntelligence", "RejectClassification", "EngineeringDocuments.Create")]
    [InlineData("EngineeringIntelligence", "ApproveTagLink", "EngineeringDocuments.Approve")]
    [InlineData("EngineeringIntelligence", "AdvanceStage", "EngineeringDocuments.Approve")]
    [InlineData("TableExtraction", "StageForReview", "TableExtraction.Create")]
    [InlineData("TableExtraction", "ConfirmRow", "TableExtraction.Approve")]
    [InlineData("TableExtraction", "BulkConfirm", "TableExtraction.Approve")]
    [InlineData("TableExtraction", "ConfirmRowManual", "TableExtraction.Approve")]
    [InlineData("TableExtraction", "RejectRow", "TableExtraction.Create")]
    public void TheOperationsKeepTheFloorOfTheOldController(string model, string action, string permission)
        => Assert.Equal(permission, Catalog.Get(model, action)!.Permission);

    [Theory]
    [InlineData("Mdb", "AddDocument")]
    [InlineData("Mdb", "MarkFinalIssued")]
    [InlineData("Mdb", "Create")]
    public void TheMdbCommandsAreNoOperationsAnyMore(string model, string action) => Assert.Null(Catalog.Get(model, action));   // SCRUM-1250: the model documents.mdb owns them

    [Fact]
    public async Task TheUploadIntoTheIntakeQueueKeepsTheRoleGateOfTheImportCard()
    {
        var operations = new PEMS.Web.Functions.Ai.DocumentUploadFunctions(null!);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => operations.UploadAsync(1, [], null, ["Viewer"]));
        var empty = await operations.UploadAsync(1, [], null, ["SystemAdmin"]);
        Assert.False(empty.Success);
    }
}
