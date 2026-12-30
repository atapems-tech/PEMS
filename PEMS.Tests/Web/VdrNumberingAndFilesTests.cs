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
    // ---- SCRUM-531: upload in the Files tab (SCRUM-1250: the upload actions are steps of the model vdr.submission; the C# operations are gone)
    [Fact]
    public void UploadAction_KeepsTheUploadRules_AndOnlyTouchesASubmissionOfTheItem()
    {
        var definition = PEMS.Tests.TestSupport.ShippedDefinitions.Text("action", "vdr-submission-file");
        Assert.Contains("\"profile\": \"attachment\"", definition);
        foreach (var folder in new[] { "vdr/documents", "vdr/comment-sheets", "vdr/reply-sheets" }) Assert.Contains("\"folder\": \"" + folder + "\"", definition);
        Assert.Contains("\"gate\": \"edit\"", definition);   // the VDR.Edit floor, the gate of the model
        Assert.Contains("number(values.vdrItemId) != row['vdr-item']", definition);   // a submission of another item is "not found"
    }

    [Theory]
    [InlineData("vdr-comment-sheet", "vdr/comment-sheets", "comment-sheet-file")]
    [InlineData("vdr-reply-sheet", "vdr/reply-sheets", "reply-sheet-file")]
    public void ASheet_IsUploadedAsInTheFilesTab(string form, string folder, string field)
    {
        var steps = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("action", form)["parameters"]!["steps"]!.AsArray();
        Assert.Equal(["file.upload", "record.create", "record.update"], steps.Select(s => (string?)s!["handler"]));
        var sheet = steps[0]!.ToJsonString();
        Assert.Contains($"\"folder\":\"{folder}\"", sheet);
        Assert.Contains("\"maxFileMb\":50", sheet);
        var kept = steps[2]!.ToJsonString();
        Assert.Contains($"\"{field}\"", kept);
        var deny = steps[2]!["parameters"]!["deny"];
        PEMS.UI.Abstractions.TranslatableText? Denied(string item) => PEMS.Web.Definitions.EntityJson.Denied(deny, new Dictionary<string, object?> { ["vdr-item"] = 7 },
            new Dictionary<string, string?> { ["vdrItemId"] = item }, "sara", []);
        Assert.Null(Denied("7"));
        Assert.NotNull(Denied("8"));   // a submission of another document
    }

    [Theory]
    [InlineData("vdr-comment-reply")]
    [InlineData("eng-doc-comment-reply")]
    public void AReply_HasATextOrAFile(string form)
    {
        var deny = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("action", form)["parameters"]!["steps"]!.AsArray().Single(s => (string?)s!["as"] == "c")!["parameters"]!["deny"];
        bool Refused(string? text, string? file) => PEMS.Web.Definitions.EntityJson.Denied(deny, null,
            new Dictionary<string, string?> { ["responseText"] = text, ["attached"] = file }, "sara", []) is not null;
        Assert.True(Refused(null, null));
        Assert.True(Refused("  ", ""));
        Assert.False(Refused("Done", ""));
        Assert.False(Refused("", "vdr/replies/a.pdf"));
    }

    [Fact]
    public void FtpUpload_IsBackAsADefinition_WithTheEditFloor()
    {
        // SCRUM-889: the baseline VDRController.UploadToFtp is the definition vdr-upload-ftp (steps over the generic file.ftp), shown on a submission that has not been sent yet
        var definition = PEMS.Tests.TestSupport.ShippedDefinitions.Text("action", "vdr-upload-ftp");
        Assert.Contains("\"handler\": \"file.ftp\"", definition);
        Assert.Contains("\"gate\": \"edit\"", definition);
        var page = PEMS.Tests.TestSupport.ShippedDefinitions.Text("page", "vdr-details");
        Assert.Contains("/f/vdr-upload-ftp?vdrItemId={{params.id}}&submissionId={id}", page);
    }

    [Fact]
    public void VendorsAtRisk_IsAListUnderTheRiskTile_WithTheViewFloor()
    {
        // SCRUM-889: the baseline VDR index "Vendor delay risk" chip opened the delayed vendors; the kpi-tile items come from the vdr.item source vdr-vendors-at-risk
        var page = PEMS.Tests.TestSupport.ShippedDefinitions.Text("page", "vdr");
        Assert.Contains("/d/vdr-vendors-at-risk", page);
        var details = PEMS.Tests.TestSupport.ShippedDefinitions.Text("page", "vdr-details");
        Assert.Contains("\"items.2.label\": \"documentNumber\"", details);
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
