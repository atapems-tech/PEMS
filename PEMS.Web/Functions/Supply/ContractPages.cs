using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Supply;

public sealed record ContractRow(int ContractId, string ContractNo, string Project, string Vendor, decimal? ContractValue, string Currency, DateTime? StartDate, DateTime? EndDate, string Status, int PurchaseOrdersCount, bool RequiresInspection);
public sealed record ContractHeadRow(int ContractId, string ContractNo, string Project, string Vendor, string ScopeOfWork, decimal? ContractValue, string Currency, DateTime? StartDate, DateTime? EndDate, string Status, int PurchaseOrdersCount, bool RequiresInspection,
    int? TenderId, string TenderNumber, int? PackageId, string PackageNumber)
{
    // SCRUM-940 (Typed Baseline): the baseline details page showed each workflow command only in its status; the record view gates its actions on these flags.
    public bool CanSubmit => Status is "Draft" or "Rejected";
    public bool CanDecide => Status == "UnderReview";
    public bool CanSign => Status == "Approved";
    public bool CanMarkEffective => Status == "Signed";
    public bool CanComplete => Status == "Effective";
    public bool CanTerminate => Status is not ("Completed" or "Terminated");
    /// <summary>A variation, an NTP and a kick-off meeting belong to a signed or effective contract.</summary>
    public bool CanExecute => Status is "Signed" or "Effective";
    public bool HasOrigin => TenderId.HasValue;
}
public sealed record ContractReviewRow(int Id, string DisciplineRole, bool IsRequired, string Reviewer, string Decision, string Comment, DateTime? ReviewDate);
public sealed record ContractRevisionRow(int Id, int RevisionNo, string ChangeType, decimal? PreviousValue, decimal? NewValue, string Reason, string RequestedBy, DateTime RequestedDate, string ApprovedBy, DateTime? ApprovedDate, string Status);
public sealed record ContractDocumentRow(int Id, string DocumentNo, string Title, string DocumentType, string ClauseReference, string Status, DateTime CreatedDate);
public sealed record ContractNtpRow(int Id, string NtpNumber, DateTime IssuedDate, DateTime? EffectiveStartDate, string Status);
public sealed record ContractMeetingRow(int Id, string Title, DateTime MeetingDate, string Status);
public sealed record ContractItpRow(int Id, string ItpNumber, string Status);

public sealed record ContractCreateStep(bool Success, string? Error, int? NewId = null);


// The contracts (SCRUM-676) as operations: the list, the details (head with the originating tender, discipline reviews, revisions, documents, NTPs, kick-off meetings, linked ITPs), adding a contract document (with the
// editor event for the separation of duties), issuing an NTP and scheduling the kick-off. The workflow steps were already actions. The create form (the creator event, the uncertain commit recovery) stays on ContractController.
/// <summary>SCRUM-676: the list, details and the document, NTP and kick-off commands of ContractController (it used the context inline), as operations.</summary>
public sealed class ContractPages(IContractService contracts, IContractWorkflowService workflow, PEMSDbContext context, ICurrentUserService currentUser, IAccessControlService accessControl)
{
    [PEMS.Application.Common.PemsOperation("ContractPage", "List", "Contracts.View")]
    public async Task<List<ContractRow>> ContractsAsync() => (await contracts.GetPagedAsync(1, 500)).Items.Select(c => new ContractRow(c.ContractId, c.ContractNo, c.ProjectName, c.VendorName, c.ContractValue, c.Currency ?? "", c.StartDate, c.EndDate, c.Status, c.PurchaseOrdersCount, c.RequiresInspection)).ToList();

    [PEMS.Application.Common.PemsOperation("ContractPage", "Head", "Contracts.View")]
    public async Task<List<ContractHeadRow>> HeadAsync(int id)
    {
        var c = await contracts.GetByIdAsync(id);
        if (c is null) return [];
        // Tender.ContractId is the only source of truth of the relation; it is only read in the other direction here
        var tender = await context.Tenders.AsNoTracking().Include(x => x.ProcurementPackage).FirstOrDefaultAsync(x => x.ContractId == id);
        return [new ContractHeadRow(c.ContractId, c.ContractNo, c.ProjectName, c.VendorName, c.ScopeOfWork ?? "", c.ContractValue, c.Currency ?? "", c.StartDate, c.EndDate, c.Status, c.PurchaseOrdersCount, c.RequiresInspection,
            tender?.TenderId, tender?.TenderNumber ?? "", tender?.ProcurementPackageId, tender?.ProcurementPackage?.PackageNumber ?? "")];
    }

    [PEMS.Application.Common.PemsOperation("ContractPage", "Reviews", "Contracts.View")]
    public async Task<List<ContractReviewRow>> ReviewsAsync(int id) => (await context.ContractDisciplineReviews.AsNoTracking().Include(x => x.Reviewer).Where(x => x.ContractId == id).ToListAsync())
        .Select(r => new ContractReviewRow(r.ContractDisciplineReviewId, r.DisciplineRole, r.IsRequired, (r.Reviewer?.FirstName + " " + r.Reviewer?.LastName).Trim(), r.Decision, r.Comment ?? "", r.ReviewDate)).ToList();

    [PEMS.Application.Common.PemsOperation("ContractPage", "Revisions", "Contracts.View")]
    public async Task<List<ContractRevisionRow>> RevisionsAsync(int id) => (await context.ContractRevisions.AsNoTracking().Include(x => x.RequestedBy).Include(x => x.ApprovedBy).Where(x => x.ContractId == id).OrderByDescending(x => x.RevisionNo).ToListAsync())
        .Select(r => new ContractRevisionRow(r.ContractRevisionId, r.RevisionNo, r.ChangeType, r.PreviousValue, r.NewValue, r.Reason ?? "", (r.RequestedBy?.FirstName + " " + r.RequestedBy?.LastName).Trim(), r.RequestedDate,
            (r.ApprovedBy?.FirstName + " " + r.ApprovedBy?.LastName).Trim(), r.ApprovedDate, r.Status)).ToList();

    [PEMS.Application.Common.PemsOperation("ContractPage", "Documents", "Contracts.View")]
    public async Task<List<ContractDocumentRow>> DocumentsAsync(int id) => (await context.ContractDocuments.AsNoTracking().Where(x => x.ContractId == id).OrderByDescending(x => x.CreatedDate).ToListAsync())
        .Select(d => new ContractDocumentRow(d.DocumentId, d.DocumentNo, d.Title, d.DocumentType, d.ClauseReference ?? "", d.Status, d.CreatedDate)).ToList();

    [PEMS.Application.Common.PemsOperation("ContractPage", "Ntps", "Contracts.View")]
    public async Task<List<ContractNtpRow>> NtpsAsync(int id) => (await context.ContractNTPs.AsNoTracking().Where(x => x.ContractId == id).OrderByDescending(x => x.IssuedDate).ToListAsync())
        .Select(n => new ContractNtpRow(n.ContractNTPId, n.NTPNumber, n.IssuedDate, n.EffectiveStartDate, n.Status)).ToList();

    [PEMS.Application.Common.PemsOperation("ContractPage", "Kickoffs", "Contracts.View")]
    public async Task<List<ContractMeetingRow>> KickoffsAsync(int id) => (await context.Meetings.AsNoTracking().Where(x => x.ContractId == id && x.MeetingType == "KickOff").OrderByDescending(x => x.MeetingDate).ToListAsync())
        .Select(m => new ContractMeetingRow(m.MeetingId, m.Title, m.MeetingDate, m.Status)).ToList();

    [PEMS.Application.Common.PemsOperation("ContractPage", "Itps", "Contracts.View")]
    public async Task<List<ContractItpRow>> ItpsAsync(int id) => (await context.InspectionTestPlans.AsNoTracking().Where(x => x.ContractId == id).ToListAsync()).Select(i => new ContractItpRow(i.InspectionTestPlanId, i.ITPNumber, i.Status)).ToList();

    // the contract document was a skeleton nobody created rows for; adding one edits the contract content, so the editor event is saved with it
    [PEMS.Application.Common.PemsOperation("ContractPage", "AddDocument", "Contracts.Edit")]
    public async Task<(bool Success, string? Error)> AddDocumentAsync(int? userId, string? ip, int contractId, string documentNo, string title, string documentType, string? clauseReference = null)
    {
        var contract = await context.Contracts.FirstOrDefaultAsync(x => x.ContractId == contractId);
        if (contract is null) return (false, "NotFound");
        context.ContractDocuments.Add(new ContractDocument { DocumentKind = "Contract", DocumentNo = documentNo, Title = title, DocumentType = documentType, ProjectId = contract.ProjectId, ContractId = contractId, ClauseReference = clauseReference, Status = "Draft" });
        ContractEditorEvents.Add(context, contractId, userId, ip, "Added a contract document");
        await context.SaveChangesAsync();
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("ContractPage", "IssueNtp", "Contracts.Approve")]
    public async Task<(bool Success, string? Error)> IssueNtpAsync(int? employeeId, int contractId, string? reference = null, DateTime? effectiveStartDate = null)
    {
        var r = await workflow.IssueNtpAsync(contractId, reference, effectiveStartDate, employeeId);
        return (r.Success, r.Error);
    }

    [PEMS.Application.Common.PemsOperation("ContractPage", "ScheduleKickoff", "Contracts.Edit")]
    public async Task<(bool Success, string? Error)> ScheduleKickoffAsync(int contractId, DateTime meetingDate, string? location = null, string? agenda = null)
    {
        var r = await workflow.ScheduleKickoffMeetingAsync(contractId, meetingDate, location, currentUser.FullName, agenda);
        return (r.Success, r.Error);
    }

    /// <summary>SCRUM-817: the create form of a contract; the creator event, the user-aware permission check and the recovery after an uncertain commit stay in IContractService. NewId is the contract the page opens next.</summary>
    [PEMS.Application.Common.PemsOperation("ContractPage", "Create", "Contracts.Create")]
    public async Task<ContractCreateStep> CreateAsync(string contractNo, int projectId, int vendorId, string? scope, decimal? value, DateTime? startDate, DateTime? endDate, bool requiresInspection, int? userId, string? ip)
    {
        // without an authenticated identity there is no creator to attribute and no separation of duties to evaluate: nothing is created (P0.4 / H-1), and the refusal is audited
        if (!userId.HasValue)
        {
            try { await accessControl.RecordDenialAsync(null, "Contracts", "Create", null, ip, PEMS.Application.DTOs.AccessDecisionReason.DeniedByPolicy, "The identity of the signed-in user is not available; the contract was not created."); }
            catch (Exception) { /* a failure to audit never becomes an allow */ }
            return new(false, "You may not do this.");
        }
        var result = await contracts.CreateWithCreatorEventAsync(contractNo, projectId, vendorId, scope, value, startDate, endDate, requiresInspection, userId.Value, ip);
        if (result.AuthorizationDenied) return new(false, "You may not do this.");
        if (result.AuthorizationIndeterminate) return new(false, result.Error);
        // the commit was uncertain and the re-read did not settle it: never say "not created"
        if (result.OutcomeUnknown) return new(false, result.Error);
        if (!result.Success) return new(false, result.Error);
        // the contract exists in every remaining case; the message tells whether the creator event is missing
        var warning = result.CreatorEvent == PEMS.Application.DTOs.ContractCreatorEventStatus.NotRecorded
            ? "The contract was created, but its creator event was not recorded (only possible with a provider without transactions); repair it from the contract page."
            : result.RecoveredAfterUncertainCommit
                ? "Contract created successfully (the commit result was uncertain and was confirmed by re-reading the database; no duplicate was created)"
                : null;
        return new(true, warning, result.ContractId);
    }
}
