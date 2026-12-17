using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;
using PEMS.Tests.TestSupport;
using PEMS.WorkflowPlatform.Entities;
using PEMS.WorkflowPlatform.Interfaces;
using PEMS.WorkflowPlatform.Services;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-517: a shipped workflow document is created once, never overwrites what the customer runs, and a changed document is stored as a reviewable draft with a diff.</summary>
public sealed class ShippedWorkflowsTests
{
    private const string V1 = """
        { "module": "Maintenance", "context": "Request", "name": "Request Approval", "description": "Two steps.",
          "stages": [ { "key": "sub", "name": "Submitted", "order": 10, "responsibleRole": "Planner" }, { "key": "rev", "name": "Review", "order": 20, "responsibleRole": "Planner" } ],
          "transitions": [ { "from": null, "to": "sub", "action": "Start" }, { "from": "sub", "to": "rev", "action": "Approve" }, { "from": "rev", "to": null, "action": "Complete" } ] }
        """;

    private static string V2 => V1.Replace("\"order\": 20, \"responsibleRole\": \"Planner\" }", "\"order\": 20, \"responsibleRole\": \"Manager\" }, { \"key\": \"qa\", \"name\": \"QA\", \"order\": 30 }");

    private sealed class AlwaysValid : IWorkflowVersionValidator
    {
        public Task<WorkflowValidationResult> ValidateAsync(int workflowVersionId, CancellationToken ct = default) => Task.FromResult(new WorkflowValidationResult());
    }

    private sealed class AlwaysRefuses : IWorkflowVersionValidator
    {
        public Task<WorkflowValidationResult> ValidateAsync(int workflowVersionId, CancellationToken ct = default)
        {
            var result = new WorkflowValidationResult();
            result.Issues.Add(new WorkflowValidationIssue("APPROVAL_STRATEGY_INVALID", WorkflowValidationSeverity.Error, "test"));
            return Task.FromResult(result);
        }
    }

    private static (WorkflowShipper Shipper, PEMSDbContext Db) Setup()
    {
        var db = PemsDbContextFactory.CreateInMemory("ship-" + Guid.NewGuid());
        return (new WorkflowShipper(db, new WorkflowDefinitionService(db, new AlwaysValid())), db);
    }

    private static ShippedWorkflow Doc(string json)
    {
        var (w, problems) = ShippedWorkflow.Parse(json);
        Assert.Empty(problems);
        return w!;
    }

    [Theory]
    [InlineData("{ \"module\": \"M\", \"context\": \"C\", \"name\": \"N\", \"stages\": [] }", "at least one stage")]
    [InlineData("{ \"module\": \"M\", \"context\": \"C\", \"name\": \"N\", \"stages\": [ { \"key\": \"a\", \"name\": \"A\" }, { \"key\": \"a\", \"name\": \"B\" } ] }", "used twice")]
    [InlineData("{ \"module\": \"M\", \"context\": \"C\", \"name\": \"N\", \"stages\": [ { \"key\": \"a\", \"name\": \"A\" } ], \"transitions\": [ { \"from\": \"x\", \"action\": \"Go\" } ] }", "unknown stage")]
    public void A_bad_document_is_refused_with_the_reason(string json, string expected)
        => Assert.Contains(ShippedWorkflow.Parse(json).Problems, p => p.Contains(expected));

    [Fact]
    public void The_hash_is_stable_for_the_same_content_and_changes_with_it()
    {
        Assert.Equal(Doc(V1).Hash(), Doc(V1).Hash());
        Assert.NotEqual(Doc(V1).Hash(), Doc(V2).Hash());
    }

    [Fact]
    public async Task A_new_workflow_is_created_published_and_shipping_it_again_changes_nothing()
    {
        var (shipper, db) = Setup();
        var first = await shipper.ShipAsync(Doc(V1), new WorkflowActor(null, "test"));
        var again = await shipper.ShipAsync(Doc(V1), new WorkflowActor(null, "test"));
        Assert.Equal((ShipOutcome.Created, ShipOutcome.Unchanged), (first.Outcome, again.Outcome));
        Assert.Equal(("Published", 2, 3), ((await db.WorkflowVersions.SingleAsync()).Status, await db.WorkflowStages.CountAsync(), await db.WorkflowTransitions.CountAsync()));
    }

    /// <summary>A database that met a faulty shipped document keeps an unpublished draft of it; the corrected document of the next start is installed and published, and an edited draft stays.</summary>
    [Theory]
    [InlineData(false, ShipOutcome.Created)]
    [InlineData(true, ShipOutcome.DraftOpen)]
    public async Task SCRUM_767_a_refused_first_install_is_repaired_by_the_next_start(bool edited, ShipOutcome expected)
    {
        var (_, db) = Setup();
        var actor = new WorkflowActor(null, "test");
        var refusing = new WorkflowShipper(db, new WorkflowDefinitionService(db, new AlwaysRefuses()));
        var faulty = V1.Replace("\"key\": \"sub\",", "\"key\": \"sub\", \"approvalStrategy\": \"AnyApproval\",");
        await Assert.ThrowsAsync<InvalidOperationException>(() => refusing.ShipAsync(Doc(faulty), actor));
        if (edited) { (await db.WorkflowStages.FirstAsync(s => s.Name == "Review")).ResponsibleRole = "Manager"; await db.SaveChangesAsync(); }

        var shipper = new WorkflowShipper(db, new WorkflowDefinitionService(db, new AlwaysValid()));
        Assert.Equal(expected, (await shipper.ShipAsync(Doc(V1), actor)).Outcome);

        Assert.Equal(1, await db.WorkflowDefinitions.CountAsync());
        Assert.Equal(edited ? ["Draft"] : ["Discarded", "Published"], await db.WorkflowVersions.OrderBy(v => v.VersionNumber).Select(v => v.Status).ToListAsync());
        if (!edited) Assert.Equal(ShipOutcome.Unchanged, (await shipper.ShipAsync(Doc(V1), actor)).Outcome);
    }

    [Fact]
    public async Task A_changed_document_is_stored_as_a_draft_with_a_diff_and_the_active_version_stays()
    {
        var (shipper, db) = Setup();
        var actor = new WorkflowActor(null, "test");
        await shipper.ShipAsync(Doc(V1), actor);

        var update = await shipper.ShipAsync(Doc(V2), actor);
        Assert.Equal(ShipOutcome.UpstreamStored, update.Outcome);
        Assert.Contains("stage added: QA", update.Changes);
        Assert.Contains("stage Review: responsible Planner -> Manager", update.Changes);

        var versions = await db.WorkflowVersions.OrderBy(v => v.VersionNumber).ToListAsync();
        Assert.Equal(["Published", "Draft"], versions.Select(v => v.Status));
        Assert.EndsWith(WorkflowShipper.UpstreamNote, versions[1].ChangeSummary);

        Assert.Equal(ShipOutcome.Unchanged, (await shipper.ShipAsync(Doc(V2), actor)).Outcome);
        var renamed = Doc(V1);
        renamed.Stages[0].Name = "Renamed";
        Assert.Equal(ShipOutcome.DraftOpen, (await shipper.ShipAsync(renamed, actor)).Outcome);
    }

    // SCRUM-1250 (X3): every stored property is compared
    [Theory]
    [InlineData("\"key\": \"rev\",", "\"key\": \"rev\", \"timeoutHours\": 48,", "stage Review: timeout hours (none) -> 48")]
    [InlineData("\"key\": \"rev\",", "\"key\": \"rev\", \"approvalStrategy\": \"FirstResponse\",", "stage Review: approval strategy AllApprovalsRequired -> FirstResponse")]
    [InlineData("\"key\": \"rev\",", "\"key\": \"rev\", \"minimumApprovalCount\": 2,", "stage Review: minimum approvals (none) -> 2")]
    [InlineData("\"key\": \"rev\",", "\"key\": \"rev\", \"nameFa\": \"R\",", "stage Review: name (fa) (none) -> R")]
    [InlineData("\"key\": \"rev\",", "\"key\": \"rev\", \"isDelegatable\": false,", "stage Review: delegatable true -> false")]
    [InlineData("\"key\": \"rev\",", "\"key\": \"rev\", \"businessStatus\": \"in-review\",", "stage Review: business status (none) -> in-review")]
    [InlineData("\"action\": \"Complete\"", "\"action\": \"Complete\", \"condition\": \"Priority == 'High'\"", "transition Review -> (end) [Complete]: condition (none) -> Priority == 'High'")]
    [InlineData("\"action\": \"Complete\"", "\"action\": \"Complete\", \"permission\": \"Desk.Approve\"", "transition Review -> (end) [Complete]: permission (none) -> Desk.Approve")]
    [InlineData("\"action\": \"Complete\"", "\"action\": \"Complete\", \"forbidInitiator\": true", "transition Review -> (end) [Complete]: forbid initiator false -> true")]
    [InlineData("\"action\": \"Complete\"", "\"action\": \"Complete\", \"label\": \"Finish\"", "transition Review -> (end) [Complete]: label (none) -> Finish")]
    public async Task SCRUM_1250_a_change_of_any_stored_property_is_seen_once(string from, string to, string expected)
    {
        var (shipper, db) = Setup();
        var actor = new WorkflowActor(null, "test");
        await shipper.ShipAsync(Doc(V1), actor);
        var changed = V1.Replace(from, to);
        var update = await shipper.ShipAsync(Doc(changed), actor);
        Assert.Equal(ShipOutcome.UpstreamStored, update.Outcome);
        Assert.Equal([expected], update.Changes);
        Assert.Equal(ShipOutcome.Unchanged, (await shipper.ShipAsync(Doc(changed), actor)).Outcome);   // the second start
        Assert.Equal(2, await db.WorkflowVersions.CountAsync());
    }

    [Theory]   // another way to write the same content: the hash moves, nothing is stored
    [InlineData("\"key\": \"rev\",", "\"key\": \"rev\", \"nameFa\": \"\", \"minimumApprovalCount\": 0, \"description\": \" \",")]
    [InlineData("\"key\": \"rev\",", "\"key\": \"rev\", \"businessStatus\": \"rev\",")]
    [InlineData("\"responsibleRole\": \"Planner\"", "\"responsibleRole\": \" Planner \"")]
    [InlineData("\"action\": \"Complete\"", "\"action\": \"Complete\", \"label\": \"\", \"condition\": \" \", \"permission\": \"\"")]
    public async Task SCRUM_1250_the_same_content_written_otherwise_stores_nothing(string from, string to)
    {
        var (shipper, db) = Setup();
        var actor = new WorkflowActor(null, "test");
        await shipper.ShipAsync(Doc(V1), actor);
        var same = Doc(V1.Replace(from, to));
        Assert.NotEqual(Doc(V1).Hash(), same.Hash());
        Assert.Equal(ShipOutcome.Unchanged, (await shipper.ShipAsync(same, actor)).Outcome);
        Assert.Equal(1, await db.WorkflowVersions.CountAsync());
    }

    [Fact]
    public async Task SCRUM_1250_the_order_of_roles_and_the_spaces_of_a_condition_are_no_change()
    {
        var (shipper, _) = Setup();
        var actor = new WorkflowActor(null, "test");
        static string With(string roles, string condition) => V1.Replace("\"order\": 20, \"responsibleRole\": \"Planner\"", $"\"order\": 20, \"responsibleRole\": \"{roles}\"")
            .Replace("\"action\": \"Complete\"", $"\"action\": \"Complete\", \"condition\": \"{condition}\"");
        await shipper.ShipAsync(Doc(With("Planner,Manager", "Priority == 'Very  high'")), actor);
        Assert.Equal(ShipOutcome.Unchanged, (await shipper.ShipAsync(Doc(With("Manager, Planner", " Priority  ==  'Very  high' ")), actor)).Outcome);
        Assert.Equal(ShipOutcome.UpstreamStored, (await shipper.ShipAsync(Doc(With("Planner,Manager", "Priority == 'Very high'")), actor)).Outcome);   // inside the quotes a space counts
    }

    [Fact]
    public async Task SCRUM_1250_a_customer_edit_is_no_change_of_the_product()
    {
        var (shipper, db) = Setup();
        var actor = new WorkflowActor(null, "test");
        await shipper.ShipAsync(Doc(V1), actor);
        var defs = new WorkflowDefinitionService(db, new AlwaysValid());
        var admin = new WorkflowActor(null, "admin");
        var own = await defs.CloneVersionAsync((await db.WorkflowVersions.SingleAsync()).WorkflowVersionId, admin);
        (await db.WorkflowStages.SingleAsync(s => s.WorkflowVersionId == own.WorkflowVersionId && s.Name == "Review")).TimeoutHours = 24;
        await db.SaveChangesAsync();
        await defs.ValidateVersionAsync(own.WorkflowVersionId, admin);
        await defs.PublishVersionAsync(own.WorkflowVersionId, admin);

        // the product's document only hashes otherwise: its content is the version it stored before
        Assert.Equal(ShipOutcome.Unchanged, (await shipper.ShipAsync(Doc(V1.Replace("\"key\": \"rev\",", "\"key\": \"rev\", \"description\": \"\",")), actor)).Outcome);
        Assert.Equal(2, await db.WorkflowVersions.CountAsync());
    }

    // SCRUM-1250 (N8): what an administrator publishes
    private static (IServiceProvider Services, PEMSDbContext Db) App(PEMSDbContext? db, string payload, IWorkflowVersionValidator? validator = null)
    {
        db ??= PemsDbContextFactory.CreateInMemory("ship-" + Guid.NewGuid());
        var services = new ServiceCollection().AddSingleton(db).AddSingleton(validator ?? new AlwaysValid())
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("workflow", "request-approval", "core", 1, payload, "hash")));
        return (services.BuildServiceProvider(), db);
    }

    private static Task<List<string>> Versions(PEMSDbContext db) => db.WorkflowVersions.OrderBy(v => v.VersionNumber).Select(v => v.Status).ToListAsync();

    private static Task<IReadOnlyList<string>> Publish(IServiceProvider services) => WorkflowDefinitionApplier.PublishAsync(services, ["request-approval"], "admin");

    private static readonly string Timeout = V1.Replace("\"key\": \"rev\",", "\"key\": \"rev\", \"timeoutHours\": 48,");

    [Fact]
    public async Task SCRUM_1250_a_published_definition_and_its_undo_take_effect_and_running_instances_stay()
    {
        var (services, db) = App(null, V1);
        Assert.Empty(await WorkflowDefinitionApplier.ApplyAsync(services));
        var first = await db.WorkflowVersions.SingleAsync();
        db.WorkflowInstances.Add(new WorkflowInstance { WorkflowVersionId = first.WorkflowVersionId, Module = "Maintenance", BusinessObjectType = "request", BusinessObjectId = 1 });
        await db.SaveChangesAsync();

        Assert.Empty(await WorkflowDefinitionApplier.PublishAsync(App(db, Timeout).Services, ["another"], "admin"));   // only what was published
        Assert.Equal(["Published"], await Versions(db));

        Assert.Empty(await Publish(App(db, Timeout).Services));
        Assert.Empty(await Publish(App(db, Timeout).Services));                              // told twice: nothing more
        Assert.Equal(["Published", "Published"], await Versions(db));
        var second = await db.WorkflowVersions.SingleAsync(v => v.VersionNumber == 2);
        Assert.Equal(48, (await db.WorkflowStages.SingleAsync(s => s.WorkflowVersionId == second.WorkflowVersionId && s.Name == "Review")).TimeoutHours);
        Assert.Contains(await db.WorkflowConfigAudits.ToListAsync(), a => a.Action == WorkflowConfigAuditActions.Published && a.ActorName == "admin");

        Assert.Empty(await Publish(App(db, V1).Services));                                   // the undo: the old content is the newest version
        Assert.Empty(await WorkflowDefinitionApplier.ApplyAsync(App(db, V1).Services));      // the next start
        Assert.Equal(["Published", "Published", "Published"], await Versions(db));
        var third = await db.WorkflowVersions.SingleAsync(v => v.VersionNumber == 3);
        Assert.Null((await db.WorkflowStages.SingleAsync(s => s.WorkflowVersionId == third.WorkflowVersionId && s.Name == "Review")).TimeoutHours);
        Assert.Equal(first.WorkflowVersionId, (await db.WorkflowInstances.SingleAsync()).WorkflowVersionId);
    }

    [Fact]
    public async Task SCRUM_1250_a_draft_the_shipper_left_is_superseded_and_an_edited_one_stops_the_publish()
    {
        var (services, db) = App(null, V1);
        await WorkflowDefinitionApplier.ApplyAsync(services);
        await WorkflowDefinitionApplier.ApplyAsync(App(db, V1.Replace("\"order\": 20", "\"order\": 30")).Services);
        Assert.Equal(["Published", "Draft"], await Versions(db));

        Assert.Empty(await Publish(App(db, Timeout).Services));
        Assert.Equal(["Published", "Discarded", "Published"], await Versions(db));

        var defs = new WorkflowDefinitionService(db, new AlwaysValid());
        var own = await defs.CreateDraftVersionAsync((await db.WorkflowDefinitions.SingleAsync()).WorkflowDefinitionId, new WorkflowActor(null, "admin"));
        Assert.Contains("a draft is open", Assert.Single(await Publish(App(db, V1).Services)));
        Assert.Equal("Draft", (await db.WorkflowVersions.SingleAsync(v => v.WorkflowVersionId == own.WorkflowVersionId)).Status);
    }

    [Fact]
    public async Task SCRUM_1250_a_definition_the_check_refuses_stays_a_draft_and_the_corrected_one_is_published()
    {
        var (services, db) = App(null, V1);
        await WorkflowDefinitionApplier.ApplyAsync(services);
        Assert.Contains("is not valid", Assert.Single(await Publish(App(db, Timeout, new AlwaysRefuses()).Services)));
        Assert.Equal(["Published", "Draft"], await Versions(db));
        Assert.Empty(await Publish(App(db, Timeout.Replace("48", "24")).Services));
        Assert.Equal(["Published", "Discarded", "Published"], await Versions(db));
    }

    [Fact]
    public async Task SCRUM_1250_a_changed_name_is_seen_and_a_name_of_the_customer_is_kept()
    {
        var renamed = V1.Replace("\"name\": \"Request Approval\"", "\"name\": \"Request review\"");
        var (services, db) = App(null, V1);
        await WorkflowDefinitionApplier.ApplyAsync(services);
        await WorkflowDefinitionApplier.ApplyAsync(App(db, renamed).Services);   // the product changed it: a draft, the name stays
        await WorkflowDefinitionApplier.ApplyAsync(App(db, renamed).Services);
        Assert.Equal(["Published", "Draft"], await Versions(db));
        Assert.Equal("Request Approval", (await db.WorkflowDefinitions.SingleAsync()).Name);

        Assert.Empty(await Publish(App(db, renamed).Services));                  // an administrator published it
        Assert.Equal("Request review", (await db.WorkflowDefinitions.SingleAsync()).Name);

        var defs = new WorkflowDefinitionService(db, new AlwaysValid());
        await defs.UpdateDefinitionAsync((await db.WorkflowDefinitions.SingleAsync()).WorkflowDefinitionId, "Our review", null, null, new WorkflowActor(null, "admin"));
        var before = await db.WorkflowVersions.CountAsync();
        await WorkflowDefinitionApplier.ApplyAsync(App(db, Timeout).Services);
        Assert.Contains("left as it is", Assert.Single(await Publish(App(db, Timeout).Services)));
        Assert.Equal(("Our review", before), ((await db.WorkflowDefinitions.SingleAsync()).Name, await db.WorkflowVersions.CountAsync()));
    }
}
