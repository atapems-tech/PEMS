using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B11 of SCRUM-1250): a status's parallel vote: one pending vote per participant at entry, a participant votes once by taking the vote's approve or reject step, and the votes
/// take the step the old rule decides (FlowVotes.Decide). Pure parts; synthetic slugs only.
/// </summary>
public sealed class ModelFlowVoteTests
{
    private const string Workflow = """
        { "slug": "document", "model": "document",
          "statuses": [
            { "slug": "review", "title": { "en": "Discipline review", "fa": "بازبینی رشته‌ها" }, "initial": true,
              "vote": { "participants": { "roles": [ "Docs.Civil", "Docs.Mechanical", "Docs.Electrical" ] }, "strategy": "all", "approve": "accept", "reject": "return" } },
            { "slug": "accepted", "title": { "en": "Accepted", "fa": "پذیرفته" }, "final": true },
            { "slug": "returned", "title": { "en": "Returned", "fa": "برگشتی" }, "final": true } ],
          "transitions": [
            { "slug": "accept", "title": { "en": "Accept", "fa": "پذیرش" }, "from": [ "review" ], "to": "accepted" },
            { "slug": "return", "title": { "en": "Return", "fa": "برگشت" }, "from": [ "review" ], "to": "returned" } ] }
        """;

    private static IReadOnlyList<PEMS.Application.Definitions.DefinitionFieldError> Validate(string json) => SlugWorkflowShape.Validate(JsonNode.Parse(json)!.AsObject());
    private static FlowVote Vote(string json = Workflow) => ModelFlow.Parse("docs.document", json)!.Status("review")!.Vote!;

    private static List<VoteSlot> Slots(params (string Participant, string Decision, string? Who)[] slots)
        => slots.Select((s, i) => new VoteSlot(i + 1, s.Participant, s.Decision, s.Who, s.Decision == "Pending" ? null : DateTime.UtcNow.AddMinutes(i))).ToList();

    [Fact]
    public void A_valid_vote_marks_its_steps()
    {
        Assert.Empty(Validate(Workflow));
        var flow = ModelFlow.Parse("docs.document", Workflow)!;
        Assert.All(flow.Transitions, t => Assert.True(t.ByVote));
        Assert.Equal(("all", 3), (Vote().Strategy, Vote().Roles.Count));
    }

    [Fact]
    public void Approve_not_leaving_the_status_is_refused()
    {
        var json = Workflow.Replace("\"approve\": \"accept\"", "\"approve\": \"publish\"", StringComparison.Ordinal);
        Assert.Equal("/statuses/0/vote/approve", Assert.Single(Validate(json)).Pointer);
    }

    [Fact]
    public void A_minimum_above_the_participants_is_refused()
    {
        var json = Workflow.Replace("\"strategy\": \"all\"", "\"strategy\": \"minimum\", \"minimum\": 4", StringComparison.Ordinal);
        Assert.Equal("/statuses/0/vote/minimum", Assert.Single(Validate(json)).Pointer);
        Assert.Empty(Validate(Workflow.Replace("\"strategy\": \"all\"", "\"strategy\": \"minimum\", \"minimum\": 2", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_last_needed_vote_takes_the_approve_step()
    {
        Assert.Null(ModelFlowActors.Next(Vote(), Slots(("role:Docs.Civil", "Approve", "civil"), ("role:Docs.Mechanical", "Approve", "mech"), ("role:Docs.Electrical", "Pending", null))));
        Assert.Equal("accept", ModelFlowActors.Next(Vote(), Slots(("role:Docs.Civil", "Approve", "civil"), ("role:Docs.Mechanical", "Approve", "mech"), ("role:Docs.Electrical", "Approve", "elec"))));
    }

    [Fact]
    public void A_reject_takes_the_reject_step_at_once()
    {
        var any = Vote(Workflow.Replace("\"strategy\": \"all\"", "\"strategy\": \"any\"", StringComparison.Ordinal));
        Assert.Equal("return", ModelFlowActors.Next(any, Slots(("role:Docs.Civil", "Reject", "civil"), ("role:Docs.Mechanical", "Pending", null), ("role:Docs.Electrical", "Pending", null))));
        var minimum = Vote(Workflow.Replace("\"strategy\": \"all\"", "\"strategy\": \"minimum\", \"minimum\": 2", StringComparison.Ordinal));
        Assert.Equal("return", ModelFlowActors.Next(minimum, Slots(("role:Docs.Civil", "Reject", "civil"), ("role:Docs.Mechanical", "Pending", null), ("role:Docs.Electrical", "Pending", null))));
    }

    [Fact]
    public void A_participant_votes_once()
    {
        var slots = Slots(("role:Docs.Civil", "Approve", "civil"), ("role:Docs.Mechanical", "Pending", null), ("user:mech.lead", "Pending", null), ("employee:7", "Pending", null));
        Assert.Null(ModelFlowActors.Slot(slots, "civil", ["Docs.Civil", "Docs.Mechanical"], null));   // voted already: no second slot through another role
        Assert.Equal(2, ModelFlowActors.Slot(slots, "mech", ["Docs.Mechanical"], null)!.Id);
        Assert.Equal(3, ModelFlowActors.Slot(slots, "mech.lead", [], null)!.Id);
        Assert.Equal(4, ModelFlowActors.Slot(slots, "someone", [], 7)!.Id);
        Assert.Null(ModelFlowActors.Slot(slots, "outsider", ["Docs.Civil"], 8));   // the civil vote is cast
    }

    [Fact]
    public void SCRUM_1250_perRole_lets_a_user_with_two_participant_roles_vote_once_for_each_and_eachVote_is_read()
    {
        var json = Workflow.Replace("\"strategy\": \"all\"", "\"strategy\": \"all\", \"perRole\": true, \"eachVote\": true", StringComparison.Ordinal);
        Assert.Empty(Validate(json));
        Assert.Equal((true, true), (Vote(json).PerRole, Vote(json).EachVote));
        Assert.All(ModelFlow.Parse("docs.document", json)!.Transitions, t => Assert.True(t.PerRoleVote));
        Assert.Equal((false, false), (Vote().PerRole, Vote().EachVote));
        Assert.Equal("/statuses/0/vote/perRole", Assert.Single(Validate(Workflow.Replace("\"strategy\": \"all\"", "\"strategy\": \"all\", \"perRole\": \"yes\"", StringComparison.Ordinal))).Pointer);

        var slots = Slots(("role:Docs.Civil", "Approve", "lead"), ("role:Docs.Mechanical", "Pending", null), ("role:Docs.Electrical", "Pending", null));
        Assert.Equal(2, ModelFlowActors.Slot(slots, "lead", ["Docs.Civil", "Docs.Mechanical"], null, perRole: true)!.Id);   // the second role's line
        Assert.Null(ModelFlowActors.Slot(slots, "lead", ["Docs.Civil", "Docs.Mechanical"], null));                          // one vote in all without it
        Assert.Null(ModelFlowActors.Slot(slots, "lead", ["Docs.Civil"], null, perRole: true));                              // its only role has voted
    }

    /// <summary>SCRUM-1399: <c>voteAs</c> names the role whose vote is cast; it narrows to a role the user holds and never gives one.</summary>
    [Fact]
    public void VoteAs_casts_the_vote_of_the_named_role_and_gives_none_the_user_does_not_hold()
    {
        string[] held = ["Docs.Civil", "Docs.Mechanical"];
        var slots = Slots(("role:Docs.Civil", "Pending", null), ("role:Docs.Mechanical", "Pending", null), ("role:Docs.Electrical", "Pending", null));
        VoteSlot? Cast(string? voteAs) => ModelFlowActors.Slot(slots, "lead", ModelFlowActors.VoteRoles(held, voteAs), null, perRole: true);

        Assert.Equal(1, Cast(null)!.Id);                 // the first one the user holds
        Assert.Equal(2, Cast(" docs.mechanical ")!.Id);
        Assert.Null(Cast("Docs.Electrical"));            // a participant, but not a role of the user
    }
}
