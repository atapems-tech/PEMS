using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1399: the approvals that ran on the old workflow engine keep their stages, their people and their steps. Each line below was written from the old definition (main 42c6997c), not read from
/// the flow: a stage [its roles, or the rule of the votes when the people are given at the start]: act&gt;the next stage or the end (its permission) (not the initiator).
/// SCRUM-1417: the approvals of the strategy and knowledge modules ask their right besides the role; the old definition named the role only.
/// </summary>
public sealed class ShippedApprovalFlowsTests
{
    public static TheoryData<string, string> Before => new()
    {
        { "corp-strategy.corrective-action", "in-progress [CorpStrategy.UnitRep]: Approve>effectiveness-check, Reject>rejected; effectiveness-check [CorpStrategy.Committee]: Approve>completed (CorpStrategy.Approve), Reject>rejected (CorpStrategy.Approve)" },
        { "corp-strategy.macro-strategy", "committee-review [CorpStrategy.Committee]: Approve>council-approval (CorpStrategy.Approve), Reject>rejected (CorpStrategy.Approve); council-approval [CorpStrategy.Council]: Approve>completed (CorpStrategy.Approve), Reject>rejected (CorpStrategy.Approve)" },
        { "corp-strategy.objective", "committee-review [CorpStrategy.Committee]: Approve>council-approval (CorpStrategy.Approve), Reject>rejected (CorpStrategy.Approve); council-approval [CorpStrategy.Council]: Approve>completed (CorpStrategy.Approve), Reject>rejected (CorpStrategy.Approve)" },
        { "corp-strategy.unit-strategy", "unit-manager-approval [CorpStrategy.UnitManager]: Approve>alignment-check (CorpStrategy.Approve), Reject>rejected (CorpStrategy.Approve); alignment-check [CorpStrategy.Office]: Approve>council-approval (CorpStrategy.Approve), Reject>rejected (CorpStrategy.Approve); council-approval [CorpStrategy.Council]: Approve>completed (CorpStrategy.Approve), Reject>rejected (CorpStrategy.Approve)" },
        { "documents.technical-query-response", "pending-response [votes last]: Respond>pending-confirmation; pending-confirmation [votes last]: Confirm>completed, Reopen>pending-response" },
        { "erm.appetite", "draft [Erm.RiskManager]: Approve>review (Erm.Manage); review [Erm.Committee]: Approve>completed (Erm.Approve) (not the initiator), Reject>draft (Erm.Approve)" },
        { "erm.audit", "planned [Erm.Auditor]: Approve>in-progress (Erm.Audit), Reject>rejected (Erm.Audit); in-progress [Erm.Auditor]: Approve>reported (Erm.Audit); reported [Erm.RiskManager]: Approve>completed (Erm.Manage)" },
        { "erm.criteria", "draft [Erm.RiskManager]: Approve>review (Erm.Manage); review [Erm.Committee]: Approve>completed (Erm.Approve) (not the initiator), Reject>draft (Erm.Approve)" },
        { "erm.entry", "submitted [Erm.RiskExpert]: Approve>active (Erm.Manage), Reject>rejected (Erm.Manage); active [Erm.RiskOwner]: Approve>completed (Erm.Manage)" },
        { "erm.event", "reported [Erm.RiskExpert]: Approve>completed (Erm.Manage), Reject>rejected (Erm.Manage)" },
        { "erm.quarterly", "draft [Erm.RiskManager]: Approve>review (Erm.Manage); review [Erm.Committee]: Approve>completed (Erm.Approve) (not the initiator), Reject>draft (Erm.Approve)" },
        { "km.interview", "held [Knowledge.Specialist]: Approve>draft-approval; draft-approval [Knowledge.UnitManager]: Approve>completed (Knowledge.Approve), Return>held (Knowledge.Approve)" },
        { "km.lesson", "completeness-check [Knowledge.Specialist]: Approve>expert-review, Reject>rejected; expert-review [Knowledge.ExpertReviewer]: Approve>publication, Reject>rejected, Return>completeness-check; publication [Knowledge.Specialist]: Approve>in-action; in-action [Knowledge.Specialist]: Approve>completed" },
        { "km.round", "unit-review [Knowledge.UnitManager]: Approve>owner-approval (Knowledge.Approve); owner-approval [Knowledge.ProcessOwner]: Approve>completed (Knowledge.Approve), Return>unit-review (Knowledge.Approve)" },
        { "km.suggestion", "acknowledgement [Knowledge.SuggestionSecretary]: Approve>screening; screening [Knowledge.SuggestionSecretary]: Approve>expert-review (Knowledge.SuggestionDecide), Reject>rejected (Knowledge.SuggestionDecide); expert-review [Knowledge.ExpertReviewer]: Approve>committee, Return>screening; committee [Knowledge.SuggestionCommittee]: Approve>implementation (Knowledge.SuggestionDecide), Reject>rejected (Knowledge.SuggestionDecide), Return>expert-review (Knowledge.SuggestionDecide); implementation [Knowledge.SuggestionSecretary]: Approve>reward; reward [Knowledge.Hr]: Approve>completed (Knowledge.SuggestionDecide)" },
        { "maintenance.strategy-approval", "strategyreview [SystemAdmin|EngineeringSupervisor|EngineeringManager]: Approve>completed, Reject>rejected" },
        { "permits.permit-approval", "hse-review [SystemAdmin|QAManager]: Approve>maintenance-approval, Reject>rejected; maintenance-approval [SystemAdmin|MaintenanceEngineer]: Approve>operations-approval, Reject>rejected; operations-approval [SystemAdmin|EngineeringManager]: Approve>completed, Reject>rejected" },
        { "supply.annual-plan", "draft [Supply.Manager]: Approve>approval, Reject>rejected; approval [Supply.ProcessOwner]: Approve>completed, Reject>rejected" },
        { "supply.award", "proposed [Supply.Committee]: Approve>approval, Reject>rejected; approval [Supply.Manager]: Approve>notification, Reject>rejected; notification [Supply.Buyer]: Approve>completed, Reject>rejected" },
        { "supply.blocked-supplier", "proposed [Supply.ProcessOwner]: Approve>active, Reject>rejected; active [Supply.ProcessOwner]: Approve>completed, Reject>rejected" },
        { "supply.contract-finalization", "discipline-review [votes all]: Approve>final-approval, Reject>rejected; final-approval [ContractManager|EngineeringManager]: Approve>completed, Reject>rejected" },
        { "supply.opening-minutes", "opened [Supply.Committee]: Approve>completed, Reject>rejected" },
        { "supply.pre-procurement", "buyerreview [PRC.Buyer|PRC.Manager]: Cancel>cancelled, Complete>completed" },
        { "supply.purchase-order-approval", "approval [votes all]: Approve>completed, Reject>rejected" },
        { "supply.purchase-route", "review [Supply.Manager]: Approve>completed, Reject>rejected" },
        { "supply.supplier-evaluation", "submitted [Supply.Manager]: Approve>completed, Reject>rejected" },
        { "warehouse.irn-hold-resolution", "holdresolution [WH.Manager]: Cancel>cancelled, Complete>completed" },
        { "warehouse.warehouse-intake", "warehouseintake [WH.Manager|WH.Storekeeper]: Cancel>cancelled, Complete>completed" },
        { "work.work-order-review", "discipline-review [votes all]: Approve>completed, Reject>rejected" },
    };

    private static string Line(ModelFlow flow) => string.Join("; ", flow.Statuses.Where(s => !s.Final).Select(s =>
    {
        var steps = flow.Transitions.Where(t => t.From.Contains(s.Slug) && !t.ByRoute).ToList();
        var who = s.Vote is { } vote ? "votes " + vote.Strategy : string.Join("|", steps[0].Roles);
        return $"{s.Slug} [{who}]: " + string.Join(", ", steps.Select(t => $"{t.Action}>{t.To}{(t.Permission is { } p ? $" ({p})" : "")}{(t.ForbidInitiator ? " (not the initiator)" : "")}").Order(StringComparer.Ordinal));
    }));

    [Theory]
    [MemberData(nameof(Before))]
    public void The_flow_has_the_stages_the_people_and_the_steps_of_the_old_workflow(string key, string before)
    {
        var flow = ModelFlow.Parse(key, ShippedFlows.Head(key).PayloadJson)!;
        Assert.Equal(before, Line(flow));
        Assert.All(flow.Statuses.Where(s => !s.Final), s => Assert.Single(flow.Leaving(s.Slug).Where(t => !t.ByRoute).Select(t => string.Join("|", t.Roles)).Distinct()));   // one group of people for each stage
    }

    /// <summary>SCRUM-1417: an approval right decides: the steps ask it, and it is granted to the roles of those steps, no other (the system administrator holds every right).</summary>
    [Theory]
    [InlineData("Knowledge.Approve", 5)]
    [InlineData("Knowledge.SuggestionDecide", 6)]
    [InlineData("CorpStrategy.Approve", 16)]
    public void The_approval_right_is_asked_by_steps_and_granted_to_exactly_their_roles(string right, int count)
    {
        var steps = Before.Select(row => (string)row[0]).Select(key => ModelFlow.Parse(key, ShippedFlows.Head(key).PayloadJson)!).SelectMany(f => f.Transitions).Where(t => t.Permission == right).ToList();
        var granted = ShippedDefinitions.All("permission-set").SelectMany(d => ((JsonObject)d.Envelope["payload"]!)["grants"] as JsonArray ?? []).Where(g => (string?)g!["permission"] == right)
            .SelectMany(g => g!["roles"]!.AsArray().Select(r => (string)r!)).Where(r => r != "SystemAdmin").Distinct().Order(StringComparer.Ordinal);
        Assert.Equal(count, steps.Count);
        Assert.Equal(steps.SelectMany(t => t.Roles).Distinct().Order(StringComparer.Ordinal), granted);
    }

    /// <summary>Every flow whose approvals ran on the old engine: it is valid, all its texts are in both languages, and its <c>legacy</c> block says where a running approval goes on.</summary>
    [Fact]
    public void Every_flow_with_running_approvals_of_the_old_engine_is_valid_and_can_take_them_over()
    {
        var taken = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(ShippedDefinitions.Folder, DefinitionSections.Flow, "core"), "*.json"))
        {
            var head = ShippedFlows.Head(Path.GetFileNameWithoutExtension(file));
            var root = (JsonObject)JsonNode.Parse(head.PayloadJson)!;
            if (CutoverLegacy.Of(root) is not { } legacy) continue;
            taken++;
            Assert.True(new WorkflowDefinitionKind().Validate(head.PayloadJson, new DefinitionLimits()) is { Count: 0 }, head.Key);
            Assert.True(ModelFlowCutover.Problems(root, ModelFlow.Parse(head.Key, head.PayloadJson)!) is { Count: 0 }, head.Key);
            Assert.True(legacy.Workflow is not null, $"{head.Key}: legacy names the module and context of the old workflow");
            foreach (var named in root["statuses"]!.AsArray().Concat(root["transitions"]!.AsArray()))
                Assert.True(named!["title"]?["fa"] is not null && named["title"]?["en"] is not null, $"{head.Key}: {named["slug"]} has its title in fa and en");
        }
        Assert.True(taken >= Before.Count, $"{taken} flows");
    }

    /// <summary>No flow in the old shape (stages by key, a module and a context) is delivered any more.</summary>
    [Fact]
    public void No_flow_of_the_old_shape_is_left()
    {
        var kind = new WorkflowDefinitionKind();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(ShippedDefinitions.Folder, DefinitionSections.Flow, "core"), "*.json"))
        {
            var head = ShippedFlows.Head(Path.GetFileNameWithoutExtension(file));
            Assert.True(kind.Runs(head.Key, head.PayloadJson), head.Key);
        }
    }
}
