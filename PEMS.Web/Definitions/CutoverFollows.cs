using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// `legacy.follows` of a flow beside a record: the record and its review rows say where the approval stands, not the old run, for a record whose approval went
// on without the run.
//   "follows": { "where": { "state": "under-review" },
//                "votes": { "recordType": "shop.review", "match": "order", "voter": "unit", "voters": { "Money": "Finance", "Law": "Legal" }, "decision":
//                "decision", "approve": "Approved", "reject": "Rejected", "at": "date" } }
// A record that fits `where` runs after the move, with or without an old run: `voters` are the roles that vote in the first status, each with the decision its
// review row holds (any other text, or no
// row: still open), and when the votes decide, the record stands where they lead. A run that is past the vote stays where it is. For a record that does not
// fit, a run that is still open ends (the status `cancelled` of the block), so nobody keeps a task that leads nowhere.

/// <summary>The parsed <c>legacy.follows</c> (see the file comment).</summary>
public sealed record CutoverFollows(IReadOnlyDictionary<string, string> Where, string RecordType, string Match, string Voter,
    IReadOnlyDictionary<string, string> Voters, string Decision, string Approve,
    string Reject, string? At)
{
    public static CutoverFollows? Parse(JsonNode? node)
    {
        if (node is not JsonObject follows || follows["votes"] is not JsonObject votes) return null;
        static IReadOnlyDictionary<string, string> Texts(JsonNode? map)
            => (map as JsonObject ?? []).Where(p => Str(p.Value) is not null).ToDictionary(p => p.Key, p => Str(p.Value)!, StringComparer.Ordinal);
        string Name(string input) => Str(votes[input]) ?? "";
        return new(Texts(follows["where"]), Name("recordType"), Name("match"), Name("voter"), Texts(votes["voters"]), Name("decision"), Name("approve"),
            Name("reject"), Str(votes["at"]));
    }

    /// <summary>What is wrong with the block for <paramref name="flow"/>.</summary>
    public IEnumerable<DefinitionFieldError> Problems(ModelFlow flow, string? cancelled)
    {
        DefinitionFieldError Missing(string at, string text) => new("/legacy/follows" + at, "required", "Def_Err_Required", text);
        if (Where.Count == 0) yield return Missing("/where", "where says by the fields of the record which records run.");
        if (Voters.Count == 0 || new[] { RecordType, Match, Voter, Decision, Approve, Reject }.Any(n => n.Length == 0))
            yield return Missing("/votes", "votes is { recordType, match, voter, voters, decision, approve, reject, at }.");
        if (flow.Of is null || flow.Initial?.Vote is null) yield return Missing("", "follows is of a flow beside a record whose first status has a vote.");
        if (cancelled is null) yield return Missing("", "legacy.cancelled is the status of a run the record has left behind.");
    }

    /// <summary>Whether the approval of <paramref name="record"/> runs.</summary>
    public bool Runs(IReadOnlyDictionary<string, object?> record) => Where.All(w => record.GetValueOrDefault(w.Key) as string == w.Value);

    /// <summary>The votes of the first status, by the review rows of the record.</summary>
    public IReadOnlyList<CarriedVote> Votes(IReadOnlyList<Dictionary<string, object?>> reviews)
        => Voters.Select(voter =>
        {
            var review = reviews.FirstOrDefault(r => r.GetValueOrDefault(Voter) as string == voter.Key);
            var given = review?.GetValueOrDefault(Decision) as string;
            var decision = given == Approve ? "Approve" : given == Reject ? "Reject" : "Pending";
            return new CarriedVote("role:" + voter.Value, decision, decision == "Pending" || At is null ? null : review!.GetValueOrDefault(At) as DateTime?);
        }).ToList();

    /// <summary>The step the votes decide; null while they wait.</summary>
    public static FlowTransition? Decided(ModelFlow flow, IReadOnlyList<CarriedVote> votes)
        => flow.Initial is { Vote: { } vote } first
            ? flow.Leaving(first.Slug, ModelFlowActors.Next(vote, votes.Select((v, i) => new VoteSlot(i, v.Participant, v.Decision, null, v.When)).ToList()))
            : null;
}
