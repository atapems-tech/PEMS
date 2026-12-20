using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.DTOs;
using PEMS.Web.Controllers;
using PEMS.Web.Helpers;

namespace PEMS.Tests.Web;

/// <summary>
/// SCRUM-529: the CONTRACTOR and SUB-CONTRACTOR number forms moved from VDR details to Admin > Document numbering, keeping their actions.
/// SCRUM-530: VDR details has a Files tab with every submission file and an inline preview.
/// </summary>
public class VdrNumberingAndFilesTests
{
    // ---- SCRUM-531: upload in the Files tab
    [Theory]
    [InlineData("Main", "documents")]
    [InlineData("CommentSheet", "comment-sheets")]
    [InlineData("ReplySheet", "reply-sheets")]
    [InlineData("Other", null)]
    [InlineData(null, null)]
    public void UploadKinds_HaveTheirFolder(string? kind, string? folder) => Assert.Equal(folder, VdrFiles.FolderOf(kind));

    [Fact]
    public void UploadAction_KeepsTheUploadRules_AndOnlyTouchesASubmissionOfTheItem()
    {
        // SCRUM-761: the controller action is the definition vdr-submission-file over VdrFiles.UploadSubmissionFile (VDR.Edit floor, the upload profile of the action)
        var definition = PEMS.Tests.TestSupport.ShippedDefinitions.Text("action", "vdr-submission-file");
        Assert.Contains("\"profile\": \"attachment\"", definition);
        var source = Read("PEMS.Web", "Functions", "Documents", "DocumentFile.cs");
        Assert.Contains("x.VDRSubmissionId == submissionId && x.VDRItemId == vdrItemId", source);
        Assert.Contains("VdrFiles.FolderOf(kind)", source);
        Assert.Equal("VDR.Edit", PEMS.Web.Definitions.OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly).Get("VdrFiles", "UploadSubmissionFile")!.Permission);
    }

    [Fact]
    public void FtpUpload_IsBackAsADefinition_WithTheEditFloor()
    {
        // SCRUM-889: the baseline VDRController.UploadToFtp is the definition vdr-upload-ftp over VdrFiles.UploadToFtp, shown on a submission that has not been sent yet
        var definition = PEMS.Tests.TestSupport.ShippedDefinitions.Text("action", "vdr-upload-ftp");
        Assert.Contains("\"action\": \"UploadToFtp\"", definition);
        var page = PEMS.Tests.TestSupport.ShippedDefinitions.Text("page", "vdr");   // SCRUM-1241: the details page is the details block of the vdr list page
        Assert.Contains("/f/vdr-upload-ftp?vdrItemId={{params.id}}&submissionId={id}", page);
        var source = Read("PEMS.Web", "Functions", "Documents", "DocumentFile.cs");
        Assert.Contains("ftp.UploadAsync(stream, file.FileName, remoteFolder)", source);
        Assert.Equal("VDR.Edit", PEMS.Web.Definitions.OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly).Get("VdrFiles", "UploadToFtp")!.Permission);
    }

    [Fact]
    public void VendorsAtRisk_IsAListUnderTheRiskTile_WithTheViewFloor()
    {
        // SCRUM-889: the baseline VDR index "Vendor delay risk" chip opened the delayed vendors; the kpi-tile items come from VdrVendorsAtRisk
        var page = PEMS.Tests.TestSupport.ShippedDefinitions.Text("page", "vdr");
        Assert.Contains("/d/vdr-vendors-at-risk", page);
        var details = PEMS.Tests.TestSupport.ShippedDefinitions.Text("page", "vdr");   // SCRUM-1241: the details page is the details block of the vdr list page
        Assert.Contains("\"items.2.label\": \"documentNumber\"", details);
        Assert.Equal("VDR.View", PEMS.Web.Definitions.OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly).Get("DocumentPage", "VdrVendorsAtRisk")!.Permission);
    }

    private static int CountOf(string text, string part)
    {
        int n = 0, i = 0;
        while ((i = text.IndexOf(part, i, StringComparison.Ordinal)) >= 0) { n++; i += part.Length; }
        return n;
    }

    private static string Read(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PEMS.Web", "PEMS.Web.csproj"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine([dir!.FullName, .. parts]));
    }
}
