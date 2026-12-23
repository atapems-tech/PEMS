using System.Collections;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Supply;

// SCRUM-1321 (W1-S): the tender operations as named functions of the supply module. SCRUM-1250 (ERP round 1): the vendor, the procurement package and the tender (list, head, bids,
// evaluations, negotiations, award, clarifications) run on models; two functions stay: the email invitations (a mail queue step is missing) and the contract from the winning bid.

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
