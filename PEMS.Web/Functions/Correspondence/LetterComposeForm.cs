using PEMS.Web.Security;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Resources;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Correspondence;

/// <summary>SCRUM-840: what LetterComposeController did (see <c>ILetterComposeFormOperations</c> (removed, SCRUM-1324)): the same services, the same rules and the same refusals; the page is the form definition <c>letter-compose</c>.</summary>
public sealed class LetterComposeFormFunctions(ILetterComposeService compose, ILetterService letters, ILetterComplianceService compliance, IPermissionService permissions, ICurrentUserService currentUser,
    PEMSDbContext context, IStringLocalizer<SharedResource> localizer, ILetterNumberingService numbering, PEMS.Application.Uploads.IProtectedImageStore images, ILetterTemplateService? templates = null, IFileStorageService? storage = null, ILetterCartableOperations? cartableOperations = null)
{
    private bool IsAdmin => currentUser.Roles.Contains("SystemAdmin");
    private async Task<bool> CanSeeAllAsync() => IsAdmin || await permissions.HasPermissionAsync(currentUser.Roles, "Correspondence", "Approve");

    private async Task<LetterComposeActor?> ActorAsync()
    {
        if (!currentUser.UserId.HasValue) return null;
        var userId = currentUser.UserId.Value;
        var employeeId = await context.Users.Where(u => u.Id == userId).Select(u => u.EmployeeId).FirstOrDefaultAsync();
        var manual = await permissions.HasPermissionAsync(currentUser.Roles, "Correspondence", "ManualNumber");
        return new LetterComposeActor(userId, currentUser.UserName, employeeId, manual, IsAdmin);
    }

    private async Task<LetterViewer> ViewerAsync()
    {
        var userId = currentUser.UserId;
        int? employeeId = userId.HasValue ? await context.Users.Where(u => u.Id == userId.Value).Select(u => u.EmployeeId).FirstOrDefaultAsync() : null;
        return new LetterViewer(userId, employeeId, await CanSeeAllAsync(), currentUser.UserName);
    }

    // the versions and the compliance report are more sensitive than reading the letter: its author or whoever sees all letters
    private async Task<bool> CanAuditAsync(int letterId)
    {
        if (!currentUser.UserId.HasValue) return false;
        if (await CanSeeAllAsync()) return true;
        var registeredBy = await context.Letters.Where(l => l.LetterId == letterId).Select(l => (int?)l.RegisteredById).FirstOrDefaultAsync();
        return registeredBy == currentUser.UserId.Value;
    }

    private string Translate(LetterComposeIssue issue, bool warning)
    {
        var text = localizer[(warning ? "Lc_Warn_" : "Lc_Err_") + issue.Code];
        var message = text.ResourceNotFound ? issue.Code : text.Value;
        var detail = issue.Detail ?? "";
        if (issue.Code == "ConfidentialityBelowParent" && localizer["Lt_C_" + detail] is { ResourceNotFound: false } level) detail = level.Value;
        return message.Replace("{0}", detail).Trim();
    }

    private static List<int> Ids(string? text) => (text ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0).Where(n => n > 0).Distinct().ToList();
    private static string Join(IEnumerable<int> ids) => string.Join(",", ids);
    private static bool Flag(string? s) => s is not null && (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1" || s.Equals("on", StringComparison.OrdinalIgnoreCase));

    private static Dictionary<string, string> TemplateValues(string letterType, LetterSenderBlockDto sender) => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Date"] = DateTime.Today.ToString("yyyy-MM-dd"), ["UserName"] = sender.FullName, ["LetterType"] = letterType, ["SenderName"] = sender.FullName,
        ["SenderTitle"] = sender.Title ?? "", ["SenderDepartment"] = sender.DepartmentName ?? ""
    };

    [PEMS.Application.Common.PemsOperation("LetterCompose", "Record", "Correspondence.Create")]
    public async Task<List<LetterComposeFormRow>> RecordAsync(int? id = null, string? letterType = null, int? templateId = null, int? replyTo = null, int? referTo = null)
    {
        var actor = await ActorAsync();
        if (actor is null) return [];
        var type = !string.IsNullOrWhiteSpace(letterType) && LetterComposeRules.ComposableTypes.Contains(letterType) ? letterType : "Internal";

        LetterComposeInput input;
        if (id.HasValue)
        {
            if (await compose.LoadForEditAsync(id.Value, actor) is not { } loaded) return [];
            input = loaded;
        }
        else if (referTo.HasValue)
        {
            if (!await letters.CanViewAsync(referTo.Value, await ViewerAsync())) throw new UnauthorizedAccessException();
            if (await compose.BuildReferralInputAsync(referTo.Value, actor) is not { } referral) return [];
            input = referral;
        }
        else if (replyTo.HasValue)
        {
            if (!await letters.CanViewAsync(replyTo.Value, await ViewerAsync())) throw new UnauthorizedAccessException();
            if (await compose.BuildReplyInputAsync(replyTo.Value, actor) is not { } reply) return [];
            input = reply;
        }
        else input = new LetterComposeInput { LetterType = type, ApprovalRequired = type == "Outgoing" };

        var sender = await compose.GetSenderBlockAsync(actor.UserId);
        if (!id.HasValue) input.SenderDepartmentId ??= sender.DepartmentId;
        var head = id.HasValue ? await context.Letters.AsNoTracking().Where(l => l.LetterId == id.Value).Select(l => new { l.LetterNumber, l.Status }).FirstOrDefaultAsync() : null;

        if (templateId.HasValue && !id.HasValue && templates is not null && await templates.GetAsync(templateId.Value) is { IsActive: true } template && (template.LetterType == null || template.LetterType == input.LetterType))
        {
            var values = TemplateValues(input.LetterType, sender);
            if (input.ParentLetterId.HasValue)
            {
                var parent = await context.Letters.AsNoTracking().Where(l => l.LetterId == input.ParentLetterId.Value).Select(l => new { l.LetterNumber, l.Subject, l.LetterDate, l.ProjectId, l.Sender }).FirstOrDefaultAsync();
                if (parent is not null)
                {
                    values["ParentNumber"] = parent.LetterNumber;
                    values["ParentSubject"] = parent.Subject;
                    values["ParentDate"] = parent.LetterDate.ToString("yyyy-MM-dd");
                    values["Counterparty"] = parent.Sender ?? "";
                    values["ParentProject"] = await context.Projects.Where(x => x.ProjectId == parent.ProjectId).Select(x => x.ProjectName).FirstOrDefaultAsync() ?? "";
                }
            }
            input.Subject = LetterTemplatePlaceholders.Apply(template.Subject, values, htmlEncode: false);
            input.Body = LetterTemplatePlaceholders.Apply(template.Body, values, htmlEncode: true);
            input.Priority = template.Priority;
            input.ConfidentialityLevel = template.ConfidentialityLevel;
        }

        return [new LetterComposeFormRow(input.LetterId, input.RowVersion is null ? "" : Convert.ToBase64String(input.RowVersion), input.ParentLetterId, input.IsReferral ? "true" : "false", input.LetterType, input.Category ?? "", input.Subject, input.Body ?? "",
            input.Priority, input.ConfidentialityLevel, input.LetterDate, input.ReferenceNumber ?? "", input.ProjectId, input.DisciplineId, input.RelatedDepartmentId, input.SenderDepartmentId, Join(input.ToEmployeeIds), Join(input.CcEmployeeIds),
            Join(input.BccEmployeeIds), input.ExternalReceiver ?? "", input.CorrespondentPartyId, input.ResponseRequired ? "true" : "false", input.ResponseDueDate, input.ApprovalRequired ? "true" : "false", Join(input.ApproverUserIds), input.ManualNumber ?? "",
            sender.FullName, sender.Title ?? "", sender.DepartmentName ?? "", sender.Email ?? "", sender.Phone ?? "", await ParentReferenceAsync(input.ParentLetterId), actor.CanManualNumber ? "true" : "false",
            head?.LetterNumber ?? "", head?.Status ?? "", await ParentThreadAsync(input.ParentLetterId), input.RelatedDocumentId, input.RelatedMRId, input.ContractId)];
    }

    // SCRUM-845: "replying to / referring: number - subject" of the baseline composer
    private async Task<string> ParentReferenceAsync(int? parentId)
    {
        if (!parentId.HasValue) return "";
        var parent = await context.Letters.AsNoTracking().Where(l => l.LetterId == parentId.Value).Select(l => new { l.LetterNumber, l.Subject }).FirstOrDefaultAsync();
        return parent is null ? "" : $"{parent.LetterNumber} - {parent.Subject}";
    }

    // SCRUM-1249: previous message chain (up to 10 ancestors) for collapsible thread history in compose
    private async Task<string> ParentThreadAsync(int? parentId)
    {
        if (!parentId.HasValue) return "";
        var sb = new StringBuilder();
        var seen = new HashSet<int>();
        var cur = parentId;
        while (cur.HasValue && seen.Add(cur.Value) && seen.Count <= 10)
        {
            var row = await context.Letters.AsNoTracking()
                .Where(l => l.LetterId == cur.Value)
                .Select(l => new { l.LetterId, l.ParentLetterId, l.LetterNumber, l.Subject, l.Sender, l.LetterDate, l.Body })
                .FirstOrDefaultAsync();
            if (row is null) break;
            if (sb.Length > 0) sb.Append("<hr />");
            var num = System.Net.WebUtility.HtmlEncode(row.LetterNumber ?? "");
            var subj = System.Net.WebUtility.HtmlEncode(row.Subject ?? "");
            var from = System.Net.WebUtility.HtmlEncode(row.Sender ?? "");
            var dt = row.LetterDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            sb.Append($"<p><strong>{subj}</strong> — <span>{num}</span> · <span>{from}</span> · <span>{dt}</span></p>");
            if (!string.IsNullOrWhiteSpace(row.Body)) sb.Append(row.Body);
            cur = row.ParentLetterId;
        }
        return sb.ToString();
    }

    // SCRUM-845: the files of the composer go to the saved draft with the baseline rules (type and size); a refused file stops the command before anything is saved
    private string? AttachmentProblem(IReadOnlyList<OperationFile>? files)
    {
        foreach (var file in files ?? [])
            if (LetterComposeRules.ValidateAttachment(file.FileName, file.Bytes.LongLength) is { } code)
            {
                var text = localizer["Lc_Err_" + code];
                return (text.ResourceNotFound ? code : text.Value) + " (" + Path.GetFileName(file.FileName) + ")";
            }
        return null;
    }

    // SCRUM-845 slice 2: the baseline composer added the members of a contact group and the people of an imported list (CSV or text: names, e-mails, codes) to To
    private async Task<(string? To, string? Error)> WithExtraRecipientsAsync(string? to, int? contactGroupId, OperationFile? recipientList)
    {
        var ids = Ids(to);
        if (contactGroupId.HasValue)
        {
            if (cartableOperations is null) throw new InvalidOperationException("The contact groups are not available.");
            var group = (await cartableOperations.GroupsAsync()).FirstOrDefault(g => g.LetterContactGroupId == contactGroupId.Value);
            if (group is null) return (null, "The contact group was not found.");
            ids.AddRange(group.Members.Where(m => m.EmployeeId.HasValue).Select(m => m.EmployeeId!.Value));
        }
        if (recipientList is { Bytes.Length: > 0 })
        {
            var resolved = await compose.ResolveRecipientsAsync(Encoding.UTF8.GetString(recipientList.Bytes).TrimStart('﻿'));
            if (resolved.Unmatched.Count > 0)
            {
                var text = localizer["Lc_UnmatchedLines"];
                var head = (text.ResourceNotFound ? "{0} line(s) could not be matched" : text.Value).Replace("{0}", resolved.Unmatched.Count.ToString(CultureInfo.InvariantCulture));
                return (null, head + ": " + string.Join(", ", resolved.Unmatched.Take(20)));
            }
            ids.AddRange(resolved.Matched.Select(m => m.EmployeeId));
        }
        return (Join(ids.Distinct()), null);
    }

    private async Task StoreAttachmentsAsync(int letterId, IReadOnlyList<OperationFile>? files)
    {
        if (files is not { Count: > 0 }) return;
        if (storage is null) throw new InvalidOperationException("The file storage is not available.");
        foreach (var file in files)
        {
            var name = Path.GetFileName(file.FileName);
            string key;
            await using (var stream = new MemoryStream(file.Bytes)) key = await storage.SaveAsync("letters", name, stream);
            await context.DocumentAttachments.AddAsync(new PEMS.Domain.Entities.DocumentAttachment
            {
                LetterId = letterId, FileName = name, FileExtension = Path.GetExtension(name), FilePath = key, FileSize = file.Bytes.LongLength, MimeType = file.ContentType,
                UploadDate = DateTime.Now, IsActive = true, AIStatus = "NotApplicable"
            });
        }
        await context.SaveChangesAsync();
    }

    private static LetterComposeInput InputOf(int? letterId, string? rowVersion, int? parentLetterId, string? isReferral, string? letterType, string? category, string? subject, string? body, string? priority,
        string? confidentialityLevel, DateTime? letterDate, string? referenceNumber, int? projectId, int? disciplineId, int? relatedDepartmentId, int? senderDepartmentId, string? toEmployeeIds, string? ccEmployeeIds,
        string? bccEmployeeIds, string? externalReceiver, int? correspondentPartyId, string? responseRequired, DateTime? responseDueDate, string? approvalRequired, string? approverUserIds, string? manualNumber,
        int? relatedDocumentId = null, int? relatedMRId = null, int? contractId = null)
    {
        var input = new LetterComposeInput
        {
            LetterId = letterId, ParentLetterId = parentLetterId, IsReferral = Flag(isReferral), LetterType = string.IsNullOrWhiteSpace(letterType) ? "Internal" : letterType, Category = string.IsNullOrWhiteSpace(category) ? null : category,
            Subject = subject ?? "", Body = body, Priority = string.IsNullOrWhiteSpace(priority) ? "Normal" : priority, ConfidentialityLevel = string.IsNullOrWhiteSpace(confidentialityLevel) ? "Internal" : confidentialityLevel,
            LetterDate = letterDate ?? DateTime.Today, ReferenceNumber = string.IsNullOrWhiteSpace(referenceNumber) ? null : referenceNumber, ProjectId = projectId, DisciplineId = disciplineId, RelatedDepartmentId = relatedDepartmentId,
            SenderDepartmentId = senderDepartmentId, RelatedDocumentId = relatedDocumentId, RelatedMRId = relatedMRId, ContractId = contractId,
            ToEmployeeIds = Ids(toEmployeeIds), CcEmployeeIds = Ids(ccEmployeeIds), BccEmployeeIds = Ids(bccEmployeeIds), ExternalReceiver = string.IsNullOrWhiteSpace(externalReceiver) ? null : externalReceiver,
            CorrespondentPartyId = correspondentPartyId, ResponseRequired = Flag(responseRequired), ResponseDueDate = responseDueDate, ApprovalRequired = Flag(approvalRequired), ApproverUserIds = Ids(approverUserIds),
            ManualNumber = string.IsNullOrWhiteSpace(manualNumber) ? null : manualNumber
        };
        if (!string.IsNullOrWhiteSpace(rowVersion))
        {
            try { input.RowVersion = Convert.FromBase64String(rowVersion); }
            catch (FormatException) { input.RowVersion = null; }
        }
        return input;
    }

    private LetterComposeCommandResult Refused(LetterComposeResult r) => new(false, string.Join("\n", r.Errors.Select(e => Translate(e, false))), r.LetterId);

    [PEMS.Application.Common.PemsOperation("LetterCompose", "Save", "Correspondence.Create")]
    public async Task<LetterComposeCommandResult> SaveAsync(int? letterId, string? rowVersion, int? parentLetterId, string? isReferral, string? letterType, string? category, string? subject, string? body, string? priority,
        string? confidentialityLevel, DateTime? letterDate, string? referenceNumber, int? projectId, int? disciplineId, int? relatedDepartmentId, int? senderDepartmentId, string? toEmployeeIds, string? ccEmployeeIds,
        string? bccEmployeeIds, string? externalReceiver, int? correspondentPartyId, string? responseRequired, DateTime? responseDueDate, string? approvalRequired, string? approverUserIds, string? manualNumber,
        IReadOnlyList<OperationFile>? attachments = null, int? contactGroupId = null, OperationFile? recipientList = null, string? autoSave = null,
        int? relatedDocumentId = null, int? relatedMRId = null, int? contractId = null)
    {
        if (await ActorAsync() is not { } actor) return new(false, "Sign in first.", 0);
        if (AttachmentProblem(attachments) is { } problem) return new(false, problem, letterId ?? 0);
        var (to, toError) = await WithExtraRecipientsAsync(toEmployeeIds, contactGroupId, recipientList);
        if (toError is not null) return new(false, toError, letterId ?? 0);
        toEmployeeIds = to;
        var automatic = Flag(autoSave);   // SCRUM-845: the background save of the composer keeps its version reason (AutoSave) as the baseline did
        var result = await compose.SaveDraftAsync(InputOf(letterId, rowVersion, parentLetterId, isReferral, letterType, category, subject, body, priority, confidentialityLevel, letterDate, referenceNumber, projectId, disciplineId,
            relatedDepartmentId, senderDepartmentId, toEmployeeIds, ccEmployeeIds, bccEmployeeIds, externalReceiver, correspondentPartyId, responseRequired, responseDueDate, approvalRequired, approverUserIds, manualNumber,
            relatedDocumentId, relatedMRId, contractId), actor, autoSave: automatic);
        if (!result.Success) return Refused(result);
        await StoreAttachmentsAsync(result.LetterId, attachments);
        return new(true, null, result.LetterId);
    }

    [PEMS.Application.Common.PemsOperation("LetterCompose", "Submit", "Correspondence.Create")]
    public async Task<LetterComposeCommandResult> SubmitAsync(int? letterId, string? rowVersion, int? parentLetterId, string? isReferral, string? letterType, string? category, string? subject, string? body, string? priority,
        string? confidentialityLevel, DateTime? letterDate, string? referenceNumber, int? projectId, int? disciplineId, int? relatedDepartmentId, int? senderDepartmentId, string? toEmployeeIds, string? ccEmployeeIds,
        string? bccEmployeeIds, string? externalReceiver, int? correspondentPartyId, string? responseRequired, DateTime? responseDueDate, string? approvalRequired, string? approverUserIds, string? manualNumber,
        IReadOnlyList<OperationFile>? attachments = null, int? contactGroupId = null, OperationFile? recipientList = null,
        int? relatedDocumentId = null, int? relatedMRId = null, int? contractId = null)
    {
        if (await ActorAsync() is not { } actor) return new(false, "Sign in first.", 0);
        if (AttachmentProblem(attachments) is { } problem) return new(false, problem, letterId ?? 0);
        var (to, toError) = await WithExtraRecipientsAsync(toEmployeeIds, contactGroupId, recipientList);
        if (toError is not null) return new(false, toError, letterId ?? 0);
        toEmployeeIds = to;
        var input = InputOf(letterId, rowVersion, parentLetterId, isReferral, letterType, category, subject, body, priority, confidentialityLevel, letterDate, referenceNumber, projectId, disciplineId,
            relatedDepartmentId, senderDepartmentId, toEmployeeIds, ccEmployeeIds, bccEmployeeIds, externalReceiver, correspondentPartyId, responseRequired, responseDueDate, approvalRequired, approverUserIds, manualNumber,
            relatedDocumentId, relatedMRId, contractId);
        var saved = await compose.SaveDraftAsync(input, actor, autoSave: false);
        if (!saved.Success) return Refused(saved);
        await StoreAttachmentsAsync(saved.LetterId, attachments);   // before the check: the sent letter carries its files

        var check = await compose.ValidateForSubmitAsync(saved.LetterId, actor);   // the full check on the saved version
        if (!check.Success) return new(false, string.Join("\n", check.Errors.Select(e => Translate(e, false))), saved.LetterId);

        var (ok, error) = input.ApprovalRequired ? await letters.SubmitForReviewAsync(saved.LetterId, actor.UserId) : await letters.SendAsync(saved.LetterId, actor.UserId);
        return ok ? new(true, null, saved.LetterId) : new(false, error ?? "The letter could not be submitted.", saved.LetterId);
    }

    [PEMS.Application.Common.PemsOperation("LetterCompose", "Approvers", "Correspondence.Create")]
    public async Task<List<LetterOption>> ApproversAsync()
        => (await compose.GetApproverOptionsAsync(currentUser.UserId)).Select(a => new LetterOption(a.UserId.ToString(CultureInfo.InvariantCulture), a.FullName + (string.IsNullOrWhiteSpace(a.Position) ? "" : " - " + a.Position))).ToList();

    // ------------------------------------------------------------------ history

    private async Task<bool> MayAuditAsync(int id) => await letters.CanViewAsync(id, await ViewerAsync()) && await CanAuditAsync(id);

    [PEMS.Application.Common.PemsOperation("LetterCompose", "HistoryHead", "Correspondence.View")]
    public async Task<List<LetterHistoryHeadRow>> HistoryHeadAsync(int id)
    {
        if (!await MayAuditAsync(id)) return [];
        var report = await compliance.BuildComplianceReportAsync(id);
        return report is null ? [] : [new LetterHistoryHeadRow(report.LetterId, report.LetterNumber, report.Subject, report.Status, report.ConfidentialityLevel)];
    }

    [PEMS.Application.Common.PemsOperation("LetterCompose", "Viewed", "Correspondence.View")]
    public async Task<List<LetterViewedRow>> ViewedAsync(int id)
        => !await MayAuditAsync(id) ? [] : (await compliance.GetViewLogAsync(id)).Select((v, i) => new LetterViewedRow(i + 1, v.UserName, v.FirstViewedDate, v.LastViewedDate, v.ViewCount)).ToList();

    [PEMS.Application.Common.PemsOperation("LetterCompose", "Versions", "Correspondence.View")]
    public async Task<List<LetterVersionRow>> VersionsAsync(int id)
        => !await MayAuditAsync(id) ? [] : (await compose.GetVersionsAsync(id)).OrderByDescending(v => v.VersionNo).Select(v => new LetterVersionRow(v.VersionNo, v.VersionNo, v.Reason, v.SavedByName ?? "", v.SavedDate, v.Subject)).ToList();

    [PEMS.Application.Common.PemsOperation("LetterCompose", "Audit", "Correspondence.View")]
    public async Task<List<LetterAuditRow>> AuditAsync(int id)
    {
        if (!await MayAuditAsync(id)) return [];
        var report = await compliance.BuildComplianceReportAsync(id);
        return report is null ? [] : report.Rows.Select((r, i) => new LetterAuditRow(i + 1, r.Timestamp, r.Actor, r.Category, r.Event, r.Detail)).ToList();
    }

    // a cell that starts with = + - @ would run as a formula in Excel
    private static string Csv(string? value)
    {
        var text = value ?? "";
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    [PEMS.Application.Common.PemsOperation("LetterCompose", "ComplianceCsv", "Correspondence.View")]
    public async Task<BarcodeFileResult> ComplianceCsvAsync(int id)
    {
        if (!await MayAuditAsync(id) || await compliance.BuildComplianceReportAsync(id) is not { } report) return new(false, "Not found.", [], "", "text/plain");
        var sb = new StringBuilder();
        sb.AppendLine("Timestamp,Actor,Category,Event,Detail");
        foreach (var row in report.Rows)
            sb.AppendLine(string.Join(",", Csv(row.Timestamp.ToString("yyyy-MM-dd HH:mm:ss")), Csv(row.Actor), Csv(row.Category), Csv(row.Event), Csv(row.Detail)));
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();   // a BOM so Excel reads Persian text
        return new(true, null, bytes, $"{report.LetterNumber}-compliance.csv", "text/csv");
    }

    // ------------------------------------------------------------------ register an incoming letter, the editor image

    [PEMS.Application.Common.PemsOperation("LetterCompose", "IncomingRecord", "Correspondence.Create")]
    public async Task<List<LetterIncomingFormRow>> IncomingRecordAsync(int? templateId = null)
    {
        var row = new LetterIncomingFormRow(DateTime.Today, "", "", "Normal", "Internal");
        if (templateId.HasValue && templates is not null && await templates.GetAsync(templateId.Value) is { IsActive: true } t && (t.LetterType == null || t.LetterType == "Incoming"))
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Date"] = DateTime.Today.ToString("yyyy-MM-dd"), ["UserName"] = currentUser.FullName ?? currentUser.UserName ?? "", ["LetterType"] = "Incoming" };
            row = row with { Subject = LetterTemplatePlaceholders.Apply(t.Subject, values, htmlEncode: false), Body = LetterTemplatePlaceholders.Apply(t.Body, values, htmlEncode: true), Priority = t.Priority, ConfidentialityLevel = t.ConfidentialityLevel };
        }
        return [row];
    }

    private async Task<int?> DepartmentIdAsync()
    {
        if (!currentUser.UserId.HasValue) return null;
        var userId = currentUser.UserId.Value;
        var employeeId = await context.Users.Where(u => u.Id == userId).Select(u => u.EmployeeId).FirstOrDefaultAsync();
        return employeeId.HasValue ? await context.Employees.Where(e => e.EmployeeId == employeeId.Value).Select(e => (int?)e.DepartmentId).FirstOrDefaultAsync() : null;
    }

    [PEMS.Application.Common.PemsOperation("LetterCompose", "RegisterIncoming", "Correspondence.Create")]
    public async Task<LetterComposeCommandResult> RegisterIncomingAsync(string? letterNumber, DateTime? letterDate, string? sender, string? subject, string? body, string? priority, string? confidentialityLevel, int? projectId, int? disciplineId,
        int? relatedDocumentId, int? relatedMRId, string? useManualNumber, string? responseRequired, DateTime? responseDueDate)
    {
        var date = letterDate ?? DateTime.Today;
        var respond = Flag(responseRequired);
        if (string.IsNullOrWhiteSpace(subject)) return new(false, "The subject is required.", 0);
        if (string.IsNullOrWhiteSpace(sender)) return new(false, "The sender is required.", 0);
        if (LetterResponseRules.Validate(respond, responseDueDate, date) is { } responseError) return new(false, responseError, 0);   // before a number is taken

        var canManual = await permissions.HasPermissionAsync(currentUser.Roles, "Correspondence", "ManualNumber");
        var number = Flag(useManualNumber) && canManual && !string.IsNullOrWhiteSpace(letterNumber) ? letterNumber : await numbering.GenerateNextNumberAsync("Incoming", projectId, await DepartmentIdAsync());
        var id = await letters.CreateAsync("Incoming", number, date, sender, null, subject, body, string.IsNullOrWhiteSpace(priority) ? "Normal" : priority, string.IsNullOrWhiteSpace(confidentialityLevel) ? "Internal" : confidentialityLevel,
            projectId, disciplineId, relatedDocumentId, relatedMRId, currentUser.UserId, respond, responseDueDate);
        return new(true, null, id);
    }

    [PEMS.Application.Common.PemsOperation("LetterCompose", "Documents", "Correspondence.Create")]
    public async Task<List<LetterOption>> DocumentsAsync()
        => (await context.Documents.AsNoTracking().Where(x => x.IsActive).OrderByDescending(x => x.CreatedDate).Take(200).Select(x => new { x.DocumentId, x.DocumentNo, x.Title }).ToListAsync())
            .Select(x => new LetterOption(x.DocumentId.ToString(CultureInfo.InvariantCulture), x.DocumentNo + " - " + x.Title)).ToList();

    [PEMS.Application.Common.PemsOperation("LetterCompose", "EditorImage", "Correspondence.Create")]
    public async Task<LetterEditorImageResult> EditorImageAsync(OperationFile? file)
    {
        if (file is null || file.Bytes.Length == 0) return new(false, "Choose a picture.", "");
        await using var stream = new MemoryStream(file.Bytes);
        return new(true, null, await images.SaveAsync(PEMS.Application.Uploads.ProtectedImageStore.LetterImages, file.FileName, stream));
    }
}
