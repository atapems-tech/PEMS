namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1304 (E1-B11): what the votes of a status decide. A comment counts as an approval (its text stays in the history) and any reject blocks.</summary>
public static class FlowVotes
{
    /// <summary>
    /// The outcome (Approve, Reject, or the act of the only voter), or null while the votes wait. <paramref name="strategy"/>: any (the first answer), minimum (<paramref name="minimum"/> approvals),
    /// last (the last answer, once all answered) or all.
    /// </summary>
    public static string? Decide(string? strategy, int? minimum, IReadOnlyList<VoteSlot> votes)
    {
        var waiting = votes.Any(v => v.Decision == "Pending");
        if (votes.Count <= 1 || strategy == SlugWorkflowShape.LastVote) return waiting ? null : votes.OrderByDescending(v => v.When).First().Decision;
        var rejected = votes.Any(v => v.Decision == "Reject");
        var approved = votes.Count(v => v.Decision is "Approve" or ModelFlow.CommentAct);
        return strategy switch
        {
            "any" => rejected ? "Reject" : approved > 0 ? "Approve" : null,
            "minimum" => rejected ? "Reject" : approved >= (minimum ?? votes.Count) ? "Approve" : waiting ? null : "Reject",
            _ => waiting ? null : rejected ? "Reject" : "Approve",
        };
    }
}
