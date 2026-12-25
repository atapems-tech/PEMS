using PEMS.WorkflowPlatform.Services;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B11 of SCRUM-1250): ApprovalOutcome.Decide, the old WorkflowRuntimeService.DetermineStageOutcome extracted unchanged: every case of the old method, as a table.
/// </summary>
public sealed class ApprovalOutcomeTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private static List<ApprovalVote> Votes(string statuses)
        => statuses.Split(',', StringSplitOptions.RemoveEmptyEntries).Select((s, i) => new ApprovalVote(s, s == "Pending" ? null : T0.AddMinutes(i))).ToList();

    [Theory]
    // a stage that is not parallel (or has one participant): pending waits, else the last action
    [InlineData(false, "AllApprovalsRequired", null, "Pending", null)]
    [InlineData(false, "AllApprovalsRequired", null, "Approve", "Approve")]
    [InlineData(false, "AllApprovalsRequired", null, "Return", "Return")]
    [InlineData(false, "FirstResponse", null, "Approve,Reject", "Reject")]
    [InlineData(false, "FirstResponse", null, "Approve,Pending", null)]
    [InlineData(true, "FirstResponse", null, "Skip", "Skip")]
    // FirstResponse: a reject wins, then any approval or comment
    [InlineData(true, "FirstResponse", null, "Pending,Pending", null)]
    [InlineData(true, "FirstResponse", null, "Comment,Pending", "Approve")]
    [InlineData(true, "FirstResponse", null, "Approve,Reject", "Reject")]
    // MinimumCount: a reject blocks; enough approvals approve; all voted and too few rejects
    [InlineData(true, "MinimumCount", 2, "Approve,Pending,Pending", null)]
    [InlineData(true, "MinimumCount", 2, "Approve,Comment,Pending", "Approve")]
    [InlineData(true, "MinimumCount", 2, "Approve,Reject,Pending", "Reject")]
    [InlineData(true, "MinimumCount", 3, "Approve,Approve,Skip", "Reject")]
    [InlineData(true, "MinimumCount", null, "Approve,Approve,Pending", null)]
    [InlineData(true, "MinimumCount", null, "Approve,Approve,Approve", "Approve")]
    // AllApprovalsRequired, MandatoryRolesOnly (the same) and an unknown strategy: wait for all, then a reject blocks
    [InlineData(true, "AllApprovalsRequired", null, "Approve,Pending", null)]
    [InlineData(true, "AllApprovalsRequired", null, "Approve,Comment", "Approve")]
    [InlineData(true, "AllApprovalsRequired", null, "Approve,Reject", "Reject")]
    [InlineData(true, "MandatoryRolesOnly", null, "Approve,Reject", "Reject")]
    [InlineData(true, "MandatoryRolesOnly", null, "Approve,Approve", "Approve")]
    [InlineData(true, null, null, "Comment,Comment", "Approve")]
    public void Decide_ports_every_case_of_the_old_method(bool parallel, string? strategy, int? minimum, string statuses, string? expected)
        => Assert.Equal(expected, ApprovalOutcome.Decide(parallel, strategy, minimum, Votes(statuses)));
}
