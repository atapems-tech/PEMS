using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Exceptions;
using PEMS.Application.Interfaces;
using PEMS.Web.Resources;

namespace PEMS.Web.Functions.Documents;

/// <summary>The creation of a transmittal, and the reads of the document intelligence review. The lists, the register and their files are definitions (SCRUM-1133).</summary>
public sealed class DocumentPagesFunctions(ITransmittalService transmittals, IEngineeringDocumentIntelligenceService intelligence, IStringLocalizer<SharedResource> localizer)
{
    // ---------------------------------------------------------------- transmittal creation (the one write left in C#: the snapshot of the official file of each document and the recipient lines)
    /// <summary>One recipient per line of <paramref name="recipients"/>: name | type (External, Internal, Vendor, Client) | organization | yes when a response is required.</summary>
    [PEMS.Application.Common.PemsOperation("DocumentPage", "TransmittalCreate", "Transmittal.Create")]
    public async Task<TransmittalCreateAnswer> TransmittalCreateAsync(string transmittalNo, int projectId, string from, string? to, string purpose, string? description, bool responseRequired, string? recipients, List<int> documentIds)
    {
        var list = new List<TransmittalRecipientInput>();
        foreach (var line in (recipients ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = line.Split('|', StringSplitOptions.TrimEntries);
            if (string.IsNullOrWhiteSpace(p[0])) continue;
            var type = p.Length > 1 && p[1] is "External" or "Internal" or "Vendor" or "Client" ? p[1] : "External";
            list.Add(new TransmittalRecipientInput { Name = p[0], RecipientType = type, Organization = p.Length > 2 && p[2].Length > 0 ? p[2] : null, ResponseRequired = p.Length > 3 && p[3] is "yes" or "Yes" or "true" or "1" });
        }
        if (documentIds == null || documentIds.Count == 0) return new(false, localizer["Please select at least one document."].Value, 0);
        if (list.Count == 0 && string.IsNullOrWhiteSpace(to)) return new(false, localizer["Please add at least one recipient."].Value, 0);
        try
        {
            var id = await transmittals.CreateAsync(transmittalNo, projectId, from, to ?? "", purpose, description, documentIds, responseRequired, list);
            return new(true, null, id);
        }
        catch (PemsException ex) when (ex.Code is "transmittal-code-required" or "transmittal-code-duplicate" or "transmittal-documents-held")
        {
            var key = ex.Code switch { "transmittal-code-required" => "Transmittal_CreateCodeRequired", "transmittal-code-duplicate" => "Transmittal_CreateCodeDuplicate", _ => "Transmittal_CreateDocumentsHeld" };
            return new(false, localizer[key].Value, 0);
        }
    }

    // ---------------------------------------------------------------- document intelligence review
    private async Task<DocumentIntelligenceDetailDto?> DetailAsync(int id) => await intelligence.GetDetailAsync(id);

    [PEMS.Application.Common.PemsOperation("DocumentPage", "ReviewHead", "EngineeringDocuments.View")]
    public async Task<List<ReviewHeadRow>> ReviewHeadAsync(int id)
        => await DetailAsync(id) is { } d ? [new ReviewHeadRow(d.DocumentId, d.DocumentNo, d.Title, d.AIWorkflowStage, d.Status, d.AIProcessingStatus)] : [];

    [PEMS.Application.Common.PemsOperation("DocumentPage", "ReviewStages", "EngineeringDocuments.View")]
    public async Task<List<ReviewStageRow>> ReviewStagesAsync(int id)
        => await DetailAsync(id) is { } d ? new[] { "UnderReview", "CommentOpen", "Revision", "Approved", "KnowledgeBase" }.Select(s => new ReviewStageRow(s, s == d.AIWorkflowStage)).ToList() : [];

    [PEMS.Application.Common.PemsOperation("DocumentPage", "ReviewClassifications", "EngineeringDocuments.View")]
    public async Task<List<ReviewClassificationRow>> ReviewClassificationsAsync(int id)
        => await DetailAsync(id) is { } d ? d.Classifications.Select(c => new ReviewClassificationRow(c.AIDocumentClassificationId, c.ConfidenceScore.ToString("P0"), c.ReviewStatus, c.PredictedDisciplineCode, c.PredictedVendorName, c.PredictedMRNumber, c.PredictedRevisionNo, c.PredictedIssuePurpose, c.PredictedDocumentType,
            c.ReviewStatus == "Draft", string.IsNullOrEmpty(c.PredictedVendorName) ? "" : "true", string.IsNullOrEmpty(c.PredictedMRNumber) ? "" : "true", string.IsNullOrEmpty(c.PredictedRevisionNo) ? "" : "true", string.IsNullOrEmpty(c.PredictedIssuePurpose) ? "" : "true")).ToList() : [];

    [PEMS.Application.Common.PemsOperation("DocumentPage", "ReviewTags", "EngineeringDocuments.View")]
    public async Task<List<ReviewTagRow>> ReviewTagsAsync(int id)
        => await DetailAsync(id) is { } d ? d.TagLinks.Select(t => new ReviewTagRow(t.EngineeringDocumentTagLinkId, t.TagNumber, t.IsAIProposed ? "AI Proposed" : "Manual", t.ReviewStatus, t.Confidence?.ToString("P0") ?? "", t.IsAIProposed && t.ReviewStatus == "Draft")).ToList() : [];

    [PEMS.Application.Common.PemsOperation("DocumentPage", "ReviewComments", "EngineeringDocuments.View")]
    public async Task<List<ReviewCommentRow>> ReviewCommentsAsync(int id)
        => await DetailAsync(id) is { } d ? d.Comments.Select(c => new ReviewCommentRow(c.EngineeringDocumentCommentId, c.CommentText, c.RaisedByName, c.RaisedDate, c.ActionStatus, c.ResponseText, string.IsNullOrEmpty(c.ResponseText))).ToList() : [];

    // ---------------------------------------------------------------- upload and intelligence

    [PEMS.Application.Common.PemsOperation("DocumentPage", "IntelligenceCounts", "EngineeringDocuments.View")]
    public async Task<List<IntelligenceCountsRow>> IntelligenceCountsAsync()
    {
        var d = await intelligence.GetDashboardAsync();
        return [new IntelligenceCountsRow(1, d.TotalDocuments, d.PendingClassificationReview, d.PendingTagLinkReview, d.OpenComments)];
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "IntelligenceStages", "EngineeringDocuments.View")]
    public async Task<List<IntelligenceStageRow>> IntelligenceStagesAsync()
    {
        var d = await intelligence.GetDashboardAsync();
        var i = 0;
        return new[] { "Uploaded", "AIProcessing", "Classified", "DisciplineAssigned", "UnderReview", "CommentOpen", "Revision", "Approved", "KnowledgeBase" }.Select(s => new IntelligenceStageRow(++i, s, d.ByStage.TryGetValue(s, out var c) ? c : 0)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "IntelligencePending", "EngineeringDocuments.View")]
    public async Task<List<IntelligencePendingRow>> IntelligencePendingAsync()
        => (await intelligence.GetPendingReviewAsync()).Select(d => new IntelligencePendingRow(d.DocumentId, d.DocumentNo, d.Title, d.AIWorkflowStage, d.Classifications.Count(c => c.ReviewStatus == "Draft"), d.TagLinks.Count(t => t.IsAIProposed && t.ReviewStatus == "Draft"))).ToList();
}
