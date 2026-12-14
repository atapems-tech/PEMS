using System.Collections;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Supply;

// SCRUM-1321 (W1-S): the vendor, procurement package and tender operations as named queries and named functions of the supply module. Each one calls the moved code unchanged (the same
// permission, the same arguments, the same answers and texts); the separation of duties of the tender approvals stays in TenderApprovals and the package approval and closeout keep their
// strict guard in the definition (function.call asks it as operation.invoke did).

public sealed class VendorQualificationHistoryQuery : NamedListQuery
{
    public override string Name => "supply.vendor-qualification-history";
    protected override string? Right => "Vendors.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<VendorReads>(call).QualificationHistoryAsync(Arg<int>(call, "id"));
}

public sealed class ProcurementPackagesQuery : NamedListQuery
{
    public override string Name => "supply.procurement-packages";
    protected override string? Right => "ProcurementPackage.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<ProcurementPackageReads>(call).ListAsync();
}

public sealed class ProcurementPackageQuery : NamedListQuery
{
    public override string Name => "supply.procurement-package";
    protected override string? Right => "ProcurementPackage.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<ProcurementPackageReads>(call).DetailAsync(Arg<int>(call, "id"));
}

public sealed class ProcurementPackageStagesQuery : NamedListQuery
{
    public override string Name => "supply.procurement-package-stages";
    protected override string? Right => "ProcurementPackage.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<ProcurementPackageReads>(call).StagesAsync(Arg<int>(call, "id"));
}

public sealed class ProcurementPackageMrsQuery : NamedListQuery
{
    public override string Name => "supply.procurement-package-mrs";
    protected override string? Right => "ProcurementPackage.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<ProcurementPackageReads>(call).MrsAsync(Arg<int>(call, "id"));
}

public sealed class ProcurementPackageQuotationsQuery : NamedListQuery
{
    public override string Name => "supply.procurement-package-quotations";
    protected override string? Right => "ProcurementPackage.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<ProcurementPackageReads>(call).QuotationsAsync(Arg<int>(call, "id"));
}

public sealed class ProcurementPackageCommunicationsQuery : NamedListQuery
{
    public override string Name => "supply.procurement-package-communications";
    protected override string? Right => "ProcurementPackage.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<ProcurementPackageReads>(call).CommunicationsAsync(Arg<int>(call, "id"));
}

public sealed class ProcurementPackageTendersQuery : NamedListQuery
{
    public override string Name => "supply.procurement-package-tenders";
    protected override string? Right => "ProcurementPackage.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<ProcurementPackageReads>(call).TendersAsync(Arg<int>(call, "id"));
}

public sealed class ProcurementPackageUnlinkedMrsQuery : NamedListQuery
{
    public override string Name => "supply.procurement-package-unlinked-mrs";
    protected override string? Right => "ProcurementPackage.Edit";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<ProcurementPackageReads>(call).UnlinkedMrsAsync();
}

public sealed class TendersQuery : NamedListQuery
{
    public override string Name => "supply.tenders";
    protected override string? Right => "Tender.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<TenderApprovals>(call).TendersAsync(Arg<int?>(call, "procurementPackageId", null));
}

public sealed class TenderHeadQuery : NamedListQuery
{
    public override string Name => "supply.tender";
    protected override string? Right => "Tender.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<TenderReads>(call).HeadAsync(Arg<int>(call, "id"));
}

public sealed class TenderInvitationLogQuery : NamedListQuery
{
    public override string Name => "supply.tender-invitation-log";
    protected override string? Right => "Tender.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<TenderReads>(call).InvitationLogAsync(Arg<int>(call, "id"));
}

public sealed class TenderBidsQuery : NamedListQuery
{
    public override string Name => "supply.tender-bids";
    protected override string? Right => "Tender.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<TenderReads>(call).BidsAsync(Arg<int>(call, "id"));
}

public sealed class TenderClarificationsQuery : NamedListQuery
{
    public override string Name => "supply.tender-clarifications";
    protected override string? Right => "Tender.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<TenderReads>(call).ClarificationsAsync(Arg<int>(call, "id"));
}

public sealed class TenderPendingNegotiationQuery : NamedListQuery
{
    public override string Name => "supply.tender-pending-negotiation";
    protected override string? Right => "Tender.View";
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<TenderReads>(call).PendingNegotiationAsync(Arg<int>(call, "bidId"));
}

public sealed class VendorSetQualificationFunction : NamedCommand
{
    public override string Name => "supply.vendor-set-qualification";
    protected override string? Right => "Vendors.Edit";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var (ok, error) = await Make<VendorQualification>(call).SetQualificationAsync(Arg<int>(call, "vendorId"), Arg<string>(call, "newStatus"), Arg<string?>(call, "category", null),
            Arg<DateTime?>(call, "effectiveDate", null), Arg<DateTime?>(call, "expiryDate", null), Arg<string?>(call, "evidenceReference", null), Arg<string?>(call, "reason", null),
            Arg<int?>(call, "actorEmployeeId", null));
        return Answer(ok, error);
    }
}

public sealed class VendorRecalculateRiskFunction : NamedCommand
{
    public override string Name => "supply.vendor-recalculate-risk";
    protected override string? Right => "Vendors.Edit";
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct) => Run(Make<VendorRisk>(call).RecalculateAsync(Arg<int>(call, "vendorId")));
}

public sealed class ProcurementPackageCreateFunction : NamedCommand
{
    public override string Name => "supply.procurement-package-create";
    protected override string? Right => "ProcurementPackage.Create";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var (ok, error) = await Make<ProcurementPackageReads>(call).CreateAsync(Arg<string>(call, "packageNumber"), Arg<int>(call, "projectId"), Arg<int?>(call, "disciplineId", null),
            Arg<string>(call, "title"), Arg<string?>(call, "description", null), Arg<int?>(call, "userId", null), Arg<string?>(call, "ip", null));
        return Answer(ok, error);
    }
}

public sealed class ProcurementPackageAdvanceStageFunction : NamedCommand
{
    public override string Name => "supply.procurement-package-advance-stage";
    protected override string? Right => "ProcurementPackage.Edit";
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => Run(Make<ProcurementPackageLifecycle>(call).AdvanceStageAsync(Arg<int>(call, "packageId"), Arg<string>(call, "newStage")));
}

public sealed class ProcurementPackageCloseoutFunction : NamedCommand
{
    public override string Name => "supply.procurement-package-closeout";
    protected override string? Right => "ProcurementPackage.Approve";
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct) => Run(Make<ProcurementPackageLifecycle>(call).CloseoutAsync(Arg<int>(call, "packageId")));
}

public sealed class ProcurementPackageLinkMrFunction : NamedCommand
{
    public override string Name => "supply.procurement-package-link-mr";
    protected override string? Right => "ProcurementPackage.Edit";
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => Run(Make<ProcurementPackageLifecycle>(call).LinkExistingMRAsync(Arg<int>(call, "packageId"), Arg<int>(call, "mrId")));
}

public sealed class ProcurementPackageAddCommunicationFunction : NamedCommand
{
    public override string Name => "supply.procurement-package-add-communication";
    protected override string? Right => "ProcurementPackage.Edit";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => NamedFunctionResult.Created(await Make<ProcurementPackageLifecycle>(call).AddCommunicationAsync(Arg<int>(call, "packageId"), Arg<string>(call, "type"), Arg<string>(call, "subject"),
            Arg<string>(call, "body"), Arg<int?>(call, "vendorId", null), Arg<string?>(call, "raisedByName", null), Arg<int?>(call, "attachmentId", null), Arg<int?>(call, "tenderId", null)));
}

public sealed class ProcurementPackageRespondFunction : NamedCommand
{
    public override string Name => "supply.procurement-package-respond";
    protected override string? Right => "ProcurementPackage.Edit";
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => Run(Make<ProcurementPackageLifecycle>(call).RespondToCommunicationAsync(Arg<int>(call, "packageId"), Arg<int>(call, "communicationId"), Arg<string>(call, "responseText"),
            Arg<string?>(call, "respondedByName", null)));
}

public sealed class ProcurementPackageCommunicationStatusFunction : NamedCommand
{
    public override string Name => "supply.procurement-package-communication-status";
    protected override string? Right => "ProcurementPackage.Edit";
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => Run(Make<ProcurementPackageLifecycle>(call).SetCommunicationStatusAsync(Arg<int>(call, "packageId"), Arg<int>(call, "communicationId"), Arg<string>(call, "actionStatus")));
}

public sealed class ProcurementPackageAddApprovalFunction : NamedCommand
{
    public override string Name => "supply.procurement-package-add-approval";
    protected override string? Right => "ProcurementPackage.Approve";
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => Run(Make<ProcurementPackageLifecycle>(call).AddApprovalAsync(Arg<int>(call, "packageId"), Arg<string>(call, "approverName"), Arg<string>(call, "decision"), Arg<string?>(call, "comment", null)));
}

public sealed class TenderCreateFunction : NamedCommand
{
    public override string Name => "supply.tender-create";
    protected override string? Right => "Tender.Create";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => NamedFunctionResult.Created(await Make<TenderLifecycle>(call).CreateAsync(Arg<int>(call, "procurementPackageId"), Arg<string>(call, "title"), Arg<DateTime?>(call, "issueDate", null),
            Arg<DateTime?>(call, "responseDeadline", null), Arg<bool>(call, "requiresVendorQualification"), Arg<string?>(call, "technicalRequirements", null),
            Arg<string?>(call, "commercialRequirements", null), Arg<string?>(call, "inspectionRequirements", null), Arg<string?>(call, "contractualRequirements", null)));
}

public sealed class TenderInviteVendorFunction : NamedCommand
{
    public override string Name => "supply.tender-invite-vendor";
    protected override string? Right => "Tender.Edit";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var (ok, error) = await Make<TenderLifecycle>(call).InviteVendorAsync(Arg<int>(call, "tenderId"), Arg<int>(call, "vendorId"));
        return Answer(ok, error);
    }
}

public sealed class TenderOpenForBiddingFunction : NamedCommand
{
    public override string Name => "supply.tender-open-for-bidding";
    protected override string? Right => "Tender.Edit";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var (ok, error) = await Make<TenderLifecycle>(call).OpenForBiddingAsync(Arg<int>(call, "tenderId"));
        return Answer(ok, error);
    }
}

public sealed class TenderCloseBiddingFunction : NamedCommand
{
    public override string Name => "supply.tender-close-bidding";
    protected override string? Right => "Tender.Edit";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var (ok, error) = await Make<TenderLifecycle>(call).CloseBiddingAsync(Arg<int>(call, "tenderId"));
        return Answer(ok, error);
    }
}

public sealed class TenderSubmitBidFunction : NamedCommand
{
    public override string Name => "supply.tender-submit-bid";
    protected override string? Right => "Tender.Edit";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var (ok, error, _) = await Make<TenderLifecycle>(call).SubmitBidAsync(Arg<int>(call, "tenderId"), Arg<int>(call, "vendorId"), Arg<decimal>(call, "originalValue"), Arg<string>(call, "currency"),
            Arg<string?>(call, "technicalSubmissionReference", null), Arg<string?>(call, "commercialSubmissionReference", null));
        return Answer(ok, error);
    }
}

public sealed class TenderRecordEvaluationFunction : NamedCommand
{
    public override string Name => "supply.tender-record-evaluation";
    protected override string? Right => "Tender.Edit";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var (ok, error) = await Make<TenderLifecycle>(call).RecordBidEvaluationAsync(Arg<int>(call, "bidId"), Arg<string>(call, "evaluationType"), Arg<int?>(call, "evaluatorEmployeeId", null),
            Arg<string?>(call, "disciplineRole", null), Arg<string>(call, "decision"), Arg<string?>(call, "comment", null));
        return Answer(ok, error);
    }
}

public sealed class TenderRequestNegotiationFunction : NamedCommand
{
    public override string Name => "supply.tender-request-negotiation";
    protected override string? Right => "Tender.Edit";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var (ok, error, _) = await Make<TenderLifecycle>(call).RequestNegotiationAsync(Arg<int>(call, "bidId"), Arg<decimal>(call, "negotiatedValue"), Arg<string?>(call, "participants", null),
            Arg<string?>(call, "commercialChanges", null), Arg<string?>(call, "technicalChanges", null), Arg<string?>(call, "contractualChanges", null), Arg<string?>(call, "justification", null),
            Arg<string?>(call, "supportingDocumentReference", null), Arg<int?>(call, "actorEmployeeId", null));
        return Answer(ok, error);
    }
}

public sealed class TenderSendInvitationsFunction : NamedCommand
{
    public override string Name => "supply.tender-send-invitations";
    protected override string? Right => "Tender.Edit";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var (ok, error) = await Make<TenderApprovals>(call).SendInvitationsAsync(Arg<string?>(call, "userName", null), Arg<int>(call, "tenderId"), Arg<int?>(call, "vendorId", null));
        return Answer(ok, error);
    }
}

public sealed class TenderRaiseClarificationFunction : NamedCommand
{
    public override string Name => "supply.tender-raise-clarification";
    protected override string? Right => "Tender.Edit";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var (ok, error) = await Make<TenderApprovals>(call).RaiseClarificationAsync(Arg<int>(call, "tenderId"), Arg<int>(call, "procurementPackageId"), Arg<string>(call, "type"),
            Arg<string>(call, "subject"), Arg<string>(call, "body"), Arg<int?>(call, "vendorId", null));
        return Answer(ok, error);
    }
}

public sealed class TenderRespondClarificationFunction : NamedCommand
{
    public override string Name => "supply.tender-respond-clarification";
    protected override string? Right => "Tender.Edit";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var (ok, error) = await Make<TenderApprovals>(call).RespondClarificationAsync(Arg<int>(call, "procurementPackageId"), Arg<int>(call, "communicationId"), Arg<string>(call, "responseText"));
        return Answer(ok, error);
    }
}

public sealed class TenderApproveNegotiationFunction : NamedCommand
{
    public override string Name => "supply.tender-approve-negotiation";
    protected override string? Right => "Tender.Approve";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var step = await Make<TenderApprovals>(call).ApproveNegotiationAsync(Arg<int>(call, "tenderId"), Arg<int>(call, "bidNegotiationId"), Arg<string?>(call, "ip", null));
        return Answer(call, step.Success, step.Error, step.Args, step.NewId);
    }
}

public sealed class TenderSelectWinnerFunction : NamedCommand
{
    public override string Name => "supply.tender-select-winner";
    protected override string? Right => "Tender.Approve";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var step = await Make<TenderApprovals>(call).SelectWinnerAsync(Arg<int>(call, "tenderId"), Arg<int>(call, "bidId"), Arg<string?>(call, "ip", null));
        return Answer(call, step.Success, step.Error, step.Args, step.NewId);
    }
}

public sealed class TenderCreateContractFunction : NamedCommand
{
    public override string Name => "supply.tender-create-contract";
    protected override string? Right => "Tender.Approve";
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var step = await Make<TenderApprovals>(call).CreateContractAsync(Arg<int>(call, "tenderId"), Arg<string>(call, "contractNo"), Arg<DateTime?>(call, "startDate", null),
            Arg<DateTime?>(call, "endDate", null), Arg<string?>(call, "ip", null));
        return Answer(call, step.Success, step.Error, step.Args, step.NewId);
    }
}
