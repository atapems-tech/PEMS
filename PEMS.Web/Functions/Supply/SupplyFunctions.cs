using System.Collections;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Supply;

// SCRUM-1321 (W1-S): the tender operations as named functions of the supply module. SCRUM-1250 (ERP round 1): the vendor, the procurement package and the tender (list, head, bids,
// evaluations, negotiations, award, contract from the winning bid, clarifications) run on models; one function stays: the email invitations (a mail queue step is missing).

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
