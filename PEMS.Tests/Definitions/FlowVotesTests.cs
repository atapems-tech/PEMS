using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304, SCRUM-1399: <see cref="FlowVotes.Decide"/>: what the votes of a status decide, every case of the old rule as a table.
/// </summary>
public sealed class FlowVotesTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private static List<VoteSlot> Votes(string decisions)
        => decisions.Split(',', StringSplitOptions.RemoveEmptyEntries).Select((d, i) => new VoteSlot(i + 1, "role:" + i, d, d == "Pending" ? null : "u" + i, d == "Pending" ? null : T0.AddMinutes(i))).ToList();

    [Theory]
    // last (the old sequential stage): a pending vote waits, else the last act decides
    [InlineData("last", null, "Pending", null)]
    [InlineData("last", null, "Approve", "Approve")]
    [InlineData("last", null, "Return", "Return")]
    [InlineData("last", null, "Approve,Reject", "Reject")]
    [InlineData("last", null, "Approve,Pending", null)]
    [InlineData("any", null, "Return", "Return")]
    // any: a reject wins, then any approval or comment
    [InlineData("any", null, "Pending,Pending", null)]
    [InlineData("any", null, "Comment,Pending", "Approve")]
    [InlineData("any", null, "Approve,Reject", "Reject")]
    // minimum: a reject blocks; enough approvals approve; all voted and too few rejects
    [InlineData("minimum", 2, "Approve,Pending,Pending", null)]
    [InlineData("minimum", 2, "Approve,Comment,Pending", "Approve")]
    [InlineData("minimum", 2, "Approve,Reject,Pending", "Reject")]
    [InlineData("minimum", 3, "Approve,Approve,Skip", "Reject")]
    [InlineData("minimum", null, "Approve,Approve,Pending", null)]
    [InlineData("minimum", null, "Approve,Approve,Approve", "Approve")]
    // all, and none named: wait for all, then a reject blocks
    [InlineData("all", null, "Approve,Pending", null)]
    [InlineData("all", null, "Approve,Comment", "Approve")]
    [InlineData("all", null, "Approve,Reject", "Reject")]
    [InlineData(null, null, "Comment,Comment", "Approve")]
    public void Decide_follows_the_strategy_and_the_minimum(string? strategy, int? minimum, string statuses, string? expected)
        => Assert.Equal(expected, FlowVotes.Decide(strategy, minimum, Votes(statuses)));
}
