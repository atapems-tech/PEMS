using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Correspondence;

/// <summary>SCRUM-828: the letter page as read operations over the services of LetterController.Details (see <c>ILetterDetailsOperations</c> (removed, SCRUM-1324)).</summary>
public sealed class LetterDetailsFunctions(ILetterService letters, INotificationService notifications, IPermissionService permissions, ICurrentUserService currentUser, PEMSDbContext context, ILetterCartableService? cartable = null)
{
    private async Task<bool> ReviewerAsync() => await permissions.HasPermissionAsync(currentUser.Roles, "Correspondence", "Approve");

    private async Task<LetterViewer> ViewerAsync()
    {
        var userId = currentUser.UserId;
        int? employeeId = userId.HasValue ? await context.Users.Where(u => u.Id == userId.Value).Select(u => u.EmployeeId).FirstOrDefaultAsync() : null;
        return new LetterViewer(userId, employeeId, currentUser.Roles.Contains("SystemAdmin") || await ReviewerAsync(), currentUser.UserName);
    }

    private async Task<LetterDetailDto?> DetailAsync(int id, bool recordView = false)
    {
        var viewer = await ViewerAsync();
        var access = recordView
            ? await letters.GetDetailForViewerAsync(id, viewer)
            : await letters.GetDetailForViewerReadOnlyAsync(id, viewer);
        return access.Outcome == LetterAccessOutcome.Ok ? access.Detail : null;
    }

    [PEMS.Application.Common.PemsOperation("LetterDetail", "Head", "Correspondence.View")]
    public async Task<List<LetterHeadRow>> HeadAsync(int id) => await HeadAsync(id, recordView: true);

    [PEMS.Application.Common.PemsOperation("LetterDetail", "Actions", "Correspondence.View")]
    public async Task<List<LetterHeadRow>> ActionsAsync(int id) => await HeadAsync(id, recordView: false);

    private async Task<List<LetterHeadRow>> HeadAsync(int id, bool recordView)
    {
        var d = await DetailAsync(id, recordView);
        if (d == null) return [];
        var l = d.Letter;
        if (recordView && currentUser.UserId.HasValue)
            await notifications.MarkRelatedReadAsync(currentUser.UserId.Value, "Letter", id);
        var review = await ReviewerAsync();
        var isAdmin = currentUser.Roles.Contains("SystemAdmin");
        var isAuthor = currentUser.UserId.HasValue && currentUser.UserId.Value == l.RegisteredById;
        var currentApprover = l.Status == "PendingApproval" && d.ApprovalSteps.OrderBy(s => s.StepOrder).FirstOrDefault(s => s.Status == "Pending")?.ApproverUserId == currentUser.UserId;
        var archiveStatus = l.Status is "Sent" or "Closed" or "Issued" or "Acknowledged" or "Registered";
        return [new LetterHeadRow(l.LetterId, l.LetterNumber, l.Subject, l.LetterType, l.Status, l.Priority, l.ConfidentialityLevel, l.ProjectName, l.DisciplineName, l.Sender, l.Receiver, l.LetterDate, l.ReferenceNumber, l.Category,
            l.ResponseRequired, l.ResponseDueDate, l.ResponseAnswered, l.ResponseOverdue, l.SignedByName, l.SignedDate, d.Body ?? "", l.Tags.Count == 0 ? null : string.Join(", ", l.Tags.Select(t => t.Name)),
            isAuthor && (l.Status is "Draft" or "ReturnedForRevision"), l.Status == "Approved" && l.LetterType == "Internal" && isAuthor, (isAuthor || isAdmin || review) && archiveStatus, l.Status == "Draft" && isAuthor, l.Status == "PendingApproval" && (review || currentApprover),
            l.Status == "Approved" && review && l.LetterType != "Internal", l.Status == "Issued" && review, l.Status != "Draft" && l.Status != "PendingApproval" && l.Status != "Rejected", string.IsNullOrEmpty(l.SignedByName),
            (isAuthor || isAdmin || review) && !LetterResponseRules.FinishedStatuses.Contains(l.Status), isAuthor || isAdmin || review,
            l.RelatedDocumentId, l.RelatedDocumentNo, l.RelatedMRId, l.RelatedMRNumber,
            // SCRUM-845: the baseline header said who returned or rejected the letter, when and why
            l.Status == "ReturnedForRevision" && !string.IsNullOrEmpty(l.ReturnReason) ? $"{l.ReturnedByName} · {l.ReturnedDate:yyyy-MM-dd HH:mm} · {l.ReturnReason}" : null,
            l.Status == "Rejected" && !string.IsNullOrEmpty(l.RejectReason) ? $"{l.RejectedByName} · {l.RejectedDate:yyyy-MM-dd HH:mm} · {l.RejectReason}" : null)];
    }

    /// <summary>The workflow history; SCRUM-845: as the baseline, oldest or newest first (order asc|desc) and who acted (role all|me|manager|subordinates, from the organization chart).</summary>
    [PEMS.Application.Common.PemsOperation("LetterDetail", "Timeline", "Correspondence.View")]
    public async Task<List<LetterTimelineRow>> TimelineAsync(int id, string? role = null, string? order = null)
    {
        if (await DetailAsync(id) == null) return [];
        var events = await letters.GetTimelineAsync(id, await ViewerAsync());
        var newestFirst = string.Equals(order, "desc", StringComparison.OrdinalIgnoreCase);
        events = cartable != null && currentUser.UserId.HasValue
            ? await cartable.FilterHistoryAsync(events, LetterHistoryFilter.NormalizeRole(role), newestFirst, currentUser.UserId.Value)
            : (newestFirst ? events.OrderByDescending(e => e.EventDate) : events.OrderBy(e => e.EventDate)).ToList();
        var n = 0;
        return events.Select(e => new LetterTimelineRow(++n, e.EventDate, e.EventType, e.Description, e.ActorName)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("LetterDetail", "Conversation", "Correspondence.View")]
    public async Task<List<LetterConversationRow>> ConversationAsync(int id)
    {
        if (cartable == null || await DetailAsync(id) == null) return [];
        var viewer = await ViewerAsync();
        var messages = await cartable.GetConversationAsync(id, currentUser.UserId, viewer.CanSeeAll);
        if (messages.Count <= 1) return [];   // as the baseline: the conversation is shown only when there is more than this letter
        var fa = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
        string Kind(string k) => k switch { "Reply" => fa ? "پاسخ" : "Reply", "Referral" => fa ? "ارجاع" : "Referral", _ => fa ? "نامه‌ی اصلی" : "Original" };
        return messages.Select(m => new LetterConversationRow(m.LetterId, m.SenderName ?? "",
            $"{Kind(m.Kind)} · {m.LetterNumber}" + (m.IsCurrent ? (fa ? " · همین نامه" : " · this letter") : ""),
            m.IsCurrent ? "info" : m.Kind == "Referral" ? "warning" : "neutral", m.LetterDate,
            string.Join("\n", new[] { string.IsNullOrWhiteSpace(m.RecipientsSummary) ? null : "→ " + m.RecipientsSummary, string.IsNullOrWhiteSpace(m.CcSummary) ? null : "Cc: " + m.CcSummary, LetterComposeRules.PlainText(m.Body) }.Where(x => !string.IsNullOrWhiteSpace(x))))).ToList();
    }
}
